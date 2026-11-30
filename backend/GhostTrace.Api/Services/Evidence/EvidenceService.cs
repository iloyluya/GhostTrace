using System.Diagnostics;
using System.Text;
using System.Text.Json;
using GhostTrace.Api.Data;
using GhostTrace.Api.Dtos;
using GhostTrace.Api.Infrastructure;
using GhostTrace.Api.Models;
using GhostTrace.Api.Options;
using GhostTrace.Api.Realtime;
using GhostTrace.Api.Services.Audit;
using GhostTrace.Api.Services.Binary;
using GhostTrace.Api.Services.Hashing;
using GhostTrace.Api.Services.Jobs;
using GhostTrace.Api.Services.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace GhostTrace.Api.Services.Evidence;

public sealed class EvidenceService(
    GhostTraceDbContext db,
    ISecureFileStore store,
    AnalysisQueue queue,
    JobRegistry jobs,
    IServiceScopeFactory scopes,
    IRealtimeNotifier notifier,
    IAuditService audit,
    IOptions<GhostTraceOptions> options)
{
    private readonly GhostTraceOptions _opt = options.Value;
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    // ============================================================ Edinim (yükleme)
    public async Task<EvidenceDto> UploadAsync(int caseId, Stream content, string fileName,
        DateTime? clientLastModified, CancellationToken ct)
    {
        var @case = await db.Cases.FindAsync([caseId], ct) ?? throw new NotFoundException($"Vaka #{caseId} bulunamadı.");
        if (@case.Status == CaseStatus.Archived)
            throw new ConflictException("Arşivlenmiş bir vakaya delil eklenemez. Önce vakayı geri yükleyin.");

        var safeName = PathGuard.SanitizeFileName(fileName);
        var ext = PathGuard.GetExtension(safeName);

        // 1) Stream → izole klasör (hash yazma sırasında hesaplanır, boyut sınırı uygulanır)
        var stored = await store.SaveAsync(content, StorageArea.Evidence, caseId.ToString(), _opt.MaxUploadBytes, null, ct);

        // 2) Hızlı ön imza tespiti (başlık byte'ları zaten bellekte)
        var sig = FileSignatureDetector.Detect(stored.Header, ext);
        var fi = new FileInfo(stored.FullPath);

        var item = new EvidenceItem
        {
            CaseId = caseId,
            OriginalFileName = safeName,
            StoredFileName = stored.StoredName,
            ClaimedExtension = ext,
            SizeBytes = stored.Size,
            AcquisitionSha256 = stored.Sha256,
            AcquisitionMd5 = stored.Md5,
            DetectedType = sig.TypeName,
            DetectedMime = sig.Mime,
            DetectedCategory = sig.Category,
            SignatureRecognized = sig.Recognized,
            ExtensionMismatch = sig.ExtensionMismatch,
            PotentiallyDangerous = sig.PotentiallyDangerous,
            MagicBytesHex = sig.MagicHex,
            AcquiredAt = DateTime.UtcNow,
            ClientLastModified = clientLastModified,
            FsCreatedUtc = fi.CreationTimeUtc,
            FsModifiedUtc = fi.LastWriteTimeUtc,
            FsAccessedUtc = fi.LastAccessTimeUtc,
            Status = AnalysisStatus.Pending,
            Integrity = IntegrityStatus.Unverified
        };
        db.Evidence.Add(item);
        @case.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);

        audit.Info("evidence",
            $"Delil edinildi: {safeName} ({stored.Size:N0} B) SHA-256={stored.Sha256[..16]}… [{stored.ElapsedMs:F0} ms]", caseId);
        if (sig.PotentiallyDangerous)
            audit.Warn("evidence", $"{safeName}: potansiyel çalıştırılabilir içerik. Dosya salt-okunur .bin olarak saklandı, çalıştırılmayacak.", caseId);

        // 3) Derin analiz kuyruğa (arka plan işçisi paralel işler)
        await queue.EnqueueAsync(item.Id, ct);
        await notifier.EvidenceUpdatedAsync(item.Id, caseId, item.Status.ToString(), item.Integrity.ToString());
        await notifier.StatsChangedAsync();
        return EvidenceDto.From(item);
    }

    /// <summary>Sunucu tarafında üretilmiş (örnek/challenge) dosyayı aynı güvenli boru hattından geçirir.</summary>
    public async Task<EvidenceDto> ImportBytesAsync(int caseId, byte[] data, string fileName, DateTime? lastModified, CancellationToken ct)
    {
        await using var ms = new MemoryStream(data, writable: false);
        return await UploadAsync(caseId, ms, fileName, lastModified, ct);
    }

    // ============================================================ Derin analiz
    /// <summary>Arka plan işçisi tarafından çağrılır. Hata/iptal durumunu kayda yazar, istisna fırlatmaz.</summary>
    public async Task<bool> RunAnalysisAsync(int evidenceId, CancellationToken ct)
    {
        var item = await db.Evidence.FirstOrDefaultAsync(e => e.Id == evidenceId, CancellationToken.None);
        if (item is null) return false;

        var sw = Stopwatch.StartNew();
        item.Status = AnalysisStatus.Analyzing;
        item.AnalysisError = null;
        await db.SaveChangesAsync(CancellationToken.None);
        await notifier.EvidenceUpdatedAsync(item.Id, item.CaseId, item.Status.ToString(), item.Integrity.ToString());

        try
        {
            var path = store.GetPath(StorageArea.Evidence, item.CaseId.ToString(), item.StoredFileName);
            if (!File.Exists(path)) throw new FileNotFoundException("Delil dosyası çalışma klasöründe bulunamadı.");

            // Tek geçiş tarama: hash + histogram + entropi + string sayımı
            var progress = new Progress<double>(p =>
                _ = notifier.AnalysisProgressAsync(item.Id, item.CaseId, "scan", p));
            var scan = await BinaryInspector.ScanAsync(path, 4, progress, ct);

            // Başlık → imza → yapı ayrıştırma
            var header = await BinaryInspector.ReadHeaderAsync(path, SecureFileStore.HeaderCaptureSize, ct);
            var sig = FileSignatureDetector.Detect(header, item.ClaimedExtension);
            await notifier.AnalysisProgressAsync(item.Id, item.CaseId, "structure", 100);
            var structure = await StructureParser.ParseAsync(path, sig.TypeName, ct);
            ct.ThrowIfCancellationRequested();

            item.DetectedType = structure?.RefinedType ?? sig.TypeName;
            item.DetectedMime = sig.Mime;
            item.DetectedCategory = sig.Category;
            item.SignatureRecognized = sig.Recognized;
            item.ExtensionMismatch = sig.ExtensionMismatch;
            item.PotentiallyDangerous = sig.PotentiallyDangerous;
            item.MagicBytesHex = sig.MagicHex;
            item.Entropy = scan.Entropy;
            item.PrintableStringCount = scan.PrintableStringCount;
            item.StructureJson = structure is null ? null : JsonSerializer.Serialize(structure, Json);
            item.EmbeddedTimestamp = structure?.EmbeddedTimestamp;
            item.EmbeddedTimestampSource = structure?.EmbeddedTimestampSource;

            var fi = new FileInfo(path);
            item.FsModifiedUtc = fi.LastWriteTimeUtc;
            item.FsAccessedUtc = fi.LastAccessTimeUtc;

            // Bütünlük: edinim hash'i ile analiz anındaki hash karşılaştırılır
            var match = HashService.HashEquals(item.AcquisitionSha256, scan.Sha256);
            item.VerificationSha256 = scan.Sha256;
            item.Integrity = match ? IntegrityStatus.Verified : IntegrityStatus.Tampered;
            item.LastVerifiedAt = DateTime.UtcNow;
            db.IntegrityChecks.Add(new IntegrityCheck
            {
                EvidenceId = item.Id, CheckedAt = DateTime.UtcNow, ExpectedSha256 = item.AcquisitionSha256,
                ActualSha256 = scan.Sha256, Match = match, DurationMs = scan.ElapsedMs, Trigger = "analysis"
            });

            item.Status = AnalysisStatus.Completed;
            item.AnalysisDurationMs = sw.Elapsed.TotalMilliseconds;
            item.AnalyzedAt = DateTime.UtcNow;
            await db.SaveChangesAsync(CancellationToken.None);

            audit.Info("analysis",
                $"#{item.Id} {item.OriginalFileName}: {item.DetectedType}, entropi={scan.Entropy:F2}, " +
                $"{scan.PrintableStringCount} string, bütünlük={(match ? "DOĞRULANDI" : "UYUŞMAZLIK")} [{sw.ElapsedMilliseconds} ms]",
                item.CaseId);
            if (item.ExtensionMismatch)
                audit.Warn("analysis", $"#{item.Id} {item.OriginalFileName}: uzantı/imza uyuşmazlığı → gerçek format {item.DetectedType}", item.CaseId);
            if (!match)
                audit.Error("integrity", $"#{item.Id} {item.OriginalFileName}: HASH UYUŞMAZLIĞI! Delil değiştirilmiş olabilir.", item.CaseId);
            return true;
        }
        catch (OperationCanceledException)
        {
            item.Status = AnalysisStatus.Cancelled;
            item.AnalysisError = "Analiz iptal edildi.";
            await db.SaveChangesAsync(CancellationToken.None);
            audit.Warn("analysis", $"#{item.Id} analizi iptal edildi.", item.CaseId);
            return false;
        }
        catch (Exception ex)
        {
            item.Status = AnalysisStatus.Failed;
            item.AnalysisError = ex.Message;
            if (ex is FileNotFoundException) item.Integrity = IntegrityStatus.Missing;
            await db.SaveChangesAsync(CancellationToken.None);
            audit.Error("analysis", $"#{item.Id} analizi başarısız: {ex.Message}", item.CaseId);
            return false;
        }
        finally
        {
            await notifier.EvidenceUpdatedAsync(item.Id, item.CaseId, item.Status.ToString(), item.Integrity.ToString());
            await notifier.AnalysisProgressAsync(item.Id, item.CaseId, "done", 100);
            await notifier.StatsChangedAsync();
        }
    }

    public async Task<EvidenceDto> ReanalyzeAsync(int evidenceId, CancellationToken ct)
    {
        var item = await db.Evidence.FindAsync([evidenceId], ct) ?? throw new NotFoundException($"Delil #{evidenceId} bulunamadı.");
        if (item.Status == AnalysisStatus.Analyzing) throw new ConflictException("Delil zaten analiz ediliyor.");
        item.Status = AnalysisStatus.Pending;
        await db.SaveChangesAsync(ct);
        await queue.EnqueueAsync(item.Id, ct);
        audit.Info("analysis", $"#{item.Id} yeniden analiz kuyruğuna alındı.", item.CaseId);
        return EvidenceDto.From(item);
    }

    // ============================================================ Bütünlük doğrulama
    public async Task<VerifyResultDto> VerifyAsync(int evidenceId, string trigger, CancellationToken ct)
    {
        var item = await db.Evidence.FindAsync([evidenceId], ct) ?? throw new NotFoundException($"Delil #{evidenceId} bulunamadı.");
        var path = store.GetPath(StorageArea.Evidence, item.CaseId.ToString(), item.StoredFileName);
        var sw = Stopwatch.StartNew();
        string? actual = null;

        if (!File.Exists(path))
        {
            item.Integrity = IntegrityStatus.Missing;
        }
        else
        {
            var progress = new Progress<long>(bytes =>
            {
                if (item.SizeBytes > 0) _ = notifier.AnalysisProgressAsync(item.Id, item.CaseId, "verify", bytes * 100.0 / item.SizeBytes);
            });
            actual = (await HashService.ComputeFileAsync(path, item.SizeBytes > 4 * 1024 * 1024 ? progress : null, ct)).Sha256;
            item.Integrity = HashService.HashEquals(item.AcquisitionSha256, actual) ? IntegrityStatus.Verified : IntegrityStatus.Tampered;
            item.VerificationSha256 = actual;
        }

        item.LastVerifiedAt = DateTime.UtcNow;
        var match = item.Integrity == IntegrityStatus.Verified;
        db.IntegrityChecks.Add(new IntegrityCheck
        {
            EvidenceId = item.Id, CheckedAt = DateTime.UtcNow, ExpectedSha256 = item.AcquisitionSha256,
            ActualSha256 = actual, Match = match, DurationMs = sw.Elapsed.TotalMilliseconds, Trigger = trigger
        });
        await db.SaveChangesAsync(CancellationToken.None);

        if (match) audit.Info("integrity", $"#{item.Id} {item.OriginalFileName}: bütünlük doğrulandı ({sw.ElapsedMilliseconds} ms).", item.CaseId);
        else audit.Error("integrity", $"#{item.Id} {item.OriginalFileName}: bütünlük BOZUK ({item.Integrity}).", item.CaseId);

        await notifier.EvidenceUpdatedAsync(item.Id, item.CaseId, item.Status.ToString(), item.Integrity.ToString());
        return new VerifyResultDto(item.Id, item.Integrity, item.AcquisitionSha256, actual, match, sw.Elapsed.TotalMilliseconds);
    }

    /// <summary>
    /// Bir vakadaki tüm delilleri PARALEL olarak yeniden doğrular. Arka planda iş olarak çalışır,
    /// JobRegistry üzerinden iptal edilebilir; her paralel kol kendi DbContext scope'unu kullanır.
    /// </summary>
    public async Task<JobSnapshot> StartCaseVerificationAsync(int caseId, CancellationToken ct)
    {
        if (!await db.Cases.AnyAsync(c => c.Id == caseId, ct)) throw new NotFoundException($"Vaka #{caseId} bulunamadı.");
        var ids = await db.Evidence.Where(e => e.CaseId == caseId).Select(e => e.Id).ToListAsync(ct);
        if (ids.Count == 0) throw new ValidationException("Bu vakada doğrulanacak delil yok.");

        var job = jobs.Register("verify", $"Vaka #{caseId} toplu bütünlük doğrulaması", caseId);
        job.SetTotal(ids.Count);
        audit.Info("integrity", $"Toplu doğrulama başladı: {ids.Count} delil, paralellik={_opt.MaxParallelAnalyses} (iş: {job.Id})", caseId);

        _ = Task.Run(async () =>
        {
            var failures = 0;
            try
            {
                await Parallel.ForEachAsync(ids,
                    new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, _opt.MaxParallelAnalyses), CancellationToken = job.Token },
                    async (id, token) =>
                    {
                        await using var scope = scopes.CreateAsyncScope();
                        var svc = scope.ServiceProvider.GetRequiredService<EvidenceService>();
                        var r = await svc.VerifyAsync(id, "bulk", token);
                        if (!r.Match) Interlocked.Increment(ref failures);
                        job.Increment($"#{id} → {r.Integrity}");
                    });
                job.Complete(failures == 0
                    ? $"{ids.Count} delilin tamamı doğrulandı."
                    : $"{failures}/{ids.Count} delilde bütünlük sorunu!");
                audit.Info("integrity", $"Toplu doğrulama bitti: {ids.Count - failures}/{ids.Count} başarılı.", caseId);
            }
            catch (OperationCanceledException)
            {
                job.MarkCancelled();
                audit.Warn("integrity", $"Toplu doğrulama iptal edildi ({job.Processed}/{ids.Count} tamamlanmıştı).", caseId);
            }
            catch (Exception ex)
            {
                job.Fail(ex.Message);
                audit.Error("integrity", $"Toplu doğrulama başarısız: {ex.Message}", caseId);
            }
            finally
            {
                job.Dispose();
                await notifier.StatsChangedAsync();
            }
        }, CancellationToken.None);

        return job.Snapshot();
    }

    // ============================================================ Sorgular
    public async Task<List<EvidenceDto>> ListAsync(int? caseId, CancellationToken ct)
    {
        var q = db.Evidence.AsNoTracking();
        if (caseId.HasValue) q = q.Where(e => e.CaseId == caseId);
        var items = await q.OrderByDescending(e => e.AcquiredAt).ToListAsync(ct);
        return items.Select(EvidenceDto.From).ToList();
    }

    public async Task<EvidenceDetailDto> GetDetailAsync(int id, CancellationToken ct)
    {
        var e = await db.Evidence.AsNoTracking().Include(x => x.IntegrityChecks).Include(x => x.Case)
                    .FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException($"Delil #{id} bulunamadı.");
        FileStructure? structure = null;
        if (!string.IsNullOrEmpty(e.StructureJson))
            structure = JsonSerializer.Deserialize<FileStructure>(e.StructureJson, Json);
        var explanation = FileSignatureDetector.Detect(
            e.MagicBytesHex is { Length: > 0 } ? Convert.FromHexString(e.MagicBytesHex) : [], e.ClaimedExtension).Explanation;
        return new EvidenceDetailDto(EvidenceDto.From(e), e.Case?.CaseNumber ?? "", structure,
            e.IntegrityChecks.OrderByDescending(c => c.CheckedAt)
                .Select(c => new IntegrityCheckDto(c.Id, c.CheckedAt, c.ExpectedSha256, c.ActualSha256, c.Match, c.DurationMs, c.Trigger))
                .ToList(),
            explanation);
    }

    public async Task<string> GetPhysicalPathAsync(int id, CancellationToken ct)
    {
        var e = await db.Evidence.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new NotFoundException($"Delil #{id} bulunamadı.");
        var path = store.GetPath(StorageArea.Evidence, e.CaseId.ToString(), e.StoredFileName);
        if (!File.Exists(path)) throw new NotFoundException("Delil dosyası diskte bulunamadı (silinmiş olabilir).");
        return path;
    }

    public async Task<HexPage> ReadHexAsync(int id, long offset, int length, CancellationToken ct)
    {
        var path = await GetPhysicalPathAsync(id, ct);
        return await BinaryInspector.ReadHexPageAsync(path, offset, length, _opt.HexPageMaxBytes, BinaryInspector.DefaultBytesPerRow, ct);
    }

    public async Task<List<ExtractedString>> StringsAsync(int id, int minLength, int max, CancellationToken ct)
    {
        var path = await GetPhysicalPathAsync(id, ct);
        return await BinaryInspector.ExtractStringsAsync(path, minLength, Math.Clamp(max, 1, 2000), ct);
    }

    public async Task<List<SearchHit>> SearchAsync(int id, string query, string mode, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(query)) throw new ValidationException("Arama ifadesi boş olamaz.");
        var pattern = mode.Equals("hex", StringComparison.OrdinalIgnoreCase)
            ? BinaryInspector.ParseHexPattern(query)
            : Encoding.UTF8.GetBytes(query);
        var path = await GetPhysicalPathAsync(id, ct);
        return await BinaryInspector.SearchAsync(path, pattern, 200, ct);
    }

    public async Task<object> HistogramAsync(int id, CancellationToken ct)
    {
        var path = await GetPhysicalPathAsync(id, ct);
        var scan = await BinaryInspector.ScanAsync(path, 4, null, ct);
        return new { entropy = scan.Entropy, length = scan.Length, histogram = scan.Histogram };
    }

    // ============================================================ Silme
    public async Task DeleteAsync(int id, CancellationToken ct)
    {
        var e = await db.Evidence.FindAsync([id], ct) ?? throw new NotFoundException($"Delil #{id} bulunamadı.");
        jobs.CancelWhere(j => j.Kind == "analysis" && j.Description == $"evidence:{id}");
        db.Evidence.Remove(e);
        await db.SaveChangesAsync(ct);
        store.Delete(StorageArea.Evidence, e.CaseId.ToString(), e.StoredFileName);
        audit.Warn("evidence", $"Delil silindi: #{id} {e.OriginalFileName} (SHA-256 {e.AcquisitionSha256[..16]}…)", e.CaseId);
        await notifier.StatsChangedAsync();
    }
}
