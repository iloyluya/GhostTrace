using GhostTrace.Api.Data;
using GhostTrace.Api.Dtos;
using GhostTrace.Api.Infrastructure;
using GhostTrace.Api.Models;
using GhostTrace.Api.Realtime;
using GhostTrace.Api.Services.Audit;
using GhostTrace.Api.Services.Jobs;
using GhostTrace.Api.Services.Logs;
using GhostTrace.Api.Services.Reports;
using GhostTrace.Api.Services.Storage;
using Microsoft.EntityFrameworkCore;

namespace GhostTrace.Api.Services.Cases;

public sealed class CaseService(
    GhostTraceDbContext db,
    ISecureFileStore store,
    WorkspacePaths paths,
    JobRegistry jobs,
    IRealtimeNotifier notifier,
    IAuditService audit)
{
    private static readonly SemaphoreSlim NumberLock = new(1, 1);

    public async Task<List<CaseSummaryDto>> ListAsync(string? status, string? search, bool includeArchived, CancellationToken ct)
    {
        var q = db.Cases.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(status) && Enum.TryParse<CaseStatus>(status, true, out var st)) q = q.Where(c => c.Status == st);
        else if (!includeArchived) q = q.Where(c => c.Status != CaseStatus.Archived);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim();
            q = q.Where(c => c.Title.Contains(s) || c.CaseNumber.Contains(s) || c.Description.Contains(s) || c.Investigator.Contains(s) || c.Tags.Contains(s));
        }
        var list = await q.OrderByDescending(c => c.UpdatedAt).ToListAsync(ct);
        return await ToSummariesAsync(list, ct);
    }

    public async Task<CaseSummaryDto> GetSummaryAsync(int id, CancellationToken ct)
    {
        var c = await db.Cases.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException($"Vaka #{id} bulunamadı.");
        return (await ToSummariesAsync([c], ct))[0];
    }

    public async Task<CaseDetailDto> GetDetailAsync(int id, CancellationToken ct)
    {
        var summary = await GetSummaryAsync(id, ct);
        var notes = await db.Notes.AsNoTracking().Where(n => n.CaseId == id).OrderByDescending(n => n.CreatedAt)
            .Select(n => new CaseNoteDto(n.Id, n.Author, n.Content, n.CreatedAt)).ToListAsync(ct);
        var evidence = (await db.Evidence.AsNoTracking().Where(e => e.CaseId == id).OrderBy(e => e.AcquiredAt).ToListAsync(ct))
            .Select(EvidenceDto.From).ToList();
        var logFiles = (await db.LogFiles.AsNoTracking().Where(f => f.CaseId == id).OrderBy(f => f.ImportedAt).ToListAsync(ct))
            .Select(LogService.ToDto).ToList();
        var reports = (await db.Reports.AsNoTracking().Where(r => r.CaseId == id).OrderByDescending(r => r.CreatedAt).ToListAsync(ct))
            .Select(ReportService.ToDto).ToList();
        return new CaseDetailDto(summary, notes, evidence, logFiles, reports);
    }

    public async Task<CaseSummaryDto> CreateAsync(CaseUpsertRequest req, bool isDemo, CancellationToken ct)
    {
        Validate(req);
        // Vaka numarası üretimi yarış durumuna karşı semafor ile korunur
        await NumberLock.WaitAsync(ct);
        try
        {
            var now = DateTime.UtcNow;
            var prefix = $"GT-{now.Year}-";
            var numbers = await db.Cases.Where(c => c.CaseNumber.StartsWith(prefix)).Select(c => c.CaseNumber).ToListAsync(ct);
            var next = numbers.Select(n => int.TryParse(n[prefix.Length..], out var v) ? v : 0).DefaultIfEmpty(0).Max() + 1;

            var c = new InvestigationCase
            {
                CaseNumber = $"{prefix}{next:D4}",
                Title = req.Title.Trim(),
                Description = req.Description.Trim(),
                Status = req.Status is null or CaseStatus.Archived ? CaseStatus.Open : req.Status.Value,
                Priority = req.Priority ?? CasePriority.Medium,
                Investigator = req.Investigator.Trim(),
                Tags = JoinTags(req.Tags),
                CreatedAt = now,
                UpdatedAt = now,
                IsDemo = isDemo
            };
            db.Cases.Add(c);
            await db.SaveChangesAsync(ct);
            audit.Info("case", $"Vaka oluşturuldu: {c.CaseNumber} \"{c.Title}\"{(isDemo ? " [ÖRNEK VERİ]" : "")}", c.Id);
            await notifier.StatsChangedAsync();
            return (await ToSummariesAsync([c], ct))[0];
        }
        finally
        {
            NumberLock.Release();
        }
    }

    public async Task<CaseSummaryDto> UpdateAsync(int id, CaseUpsertRequest req, CancellationToken ct)
    {
        Validate(req);
        var c = await db.Cases.FindAsync([id], ct) ?? throw new NotFoundException($"Vaka #{id} bulunamadı.");
        if (c.Status == CaseStatus.Archived && req.Status is not null && req.Status != CaseStatus.Archived)
            throw new ConflictException("Arşivlenmiş vaka düzenlenemez; önce geri yükleyin.");
        c.Title = req.Title.Trim();
        c.Description = req.Description.Trim();
        c.Investigator = req.Investigator.Trim();
        if (req.Priority is not null) c.Priority = req.Priority.Value;
        if (req.Status is not null && req.Status != CaseStatus.Archived && c.Status != CaseStatus.Archived) c.Status = req.Status.Value;
        if (req.Tags is not null)
        {
            // challenge:* bağlantı etiketleri korunur
            var system = SplitTags(c.Tags).Where(t => t.StartsWith("challenge:"));
            c.Tags = JoinTags(req.Tags.Concat(system).ToArray());
        }
        c.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        audit.Info("case", $"Vaka güncellendi: {c.CaseNumber}", c.Id);
        return (await ToSummariesAsync([c], ct))[0];
    }

    public async Task<CaseSummaryDto> ArchiveAsync(int id, CancellationToken ct)
    {
        var c = await db.Cases.FindAsync([id], ct) ?? throw new NotFoundException($"Vaka #{id} bulunamadı.");
        if (c.Status == CaseStatus.Archived) throw new ConflictException("Vaka zaten arşivlenmiş.");
        c.StatusBeforeArchive = c.Status;
        c.Status = CaseStatus.Archived;
        c.ArchivedAt = DateTime.UtcNow;
        c.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        audit.Info("case", $"Vaka arşivlendi: {c.CaseNumber}", c.Id);
        await notifier.StatsChangedAsync();
        return (await ToSummariesAsync([c], ct))[0];
    }

    public async Task<CaseSummaryDto> RestoreAsync(int id, CancellationToken ct)
    {
        var c = await db.Cases.FindAsync([id], ct) ?? throw new NotFoundException($"Vaka #{id} bulunamadı.");
        if (c.Status != CaseStatus.Archived) throw new ConflictException("Vaka arşivde değil.");
        c.Status = c.StatusBeforeArchive ?? CaseStatus.Open;
        c.StatusBeforeArchive = null;
        c.ArchivedAt = null;
        c.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        audit.Info("case", $"Vaka arşivden geri yüklendi: {c.CaseNumber}", c.Id);
        await notifier.StatsChangedAsync();
        return (await ToSummariesAsync([c], ct))[0];
    }

    /// <summary>Vakayı ve bağlı tüm fiziksel dosyaları (delil, log, rapor) kalıcı olarak siler.</summary>
    public async Task DeleteAsync(int id, CancellationToken ct)
    {
        var c = await db.Cases.Include(x => x.Reports).FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new NotFoundException($"Vaka #{id} bulunamadı.");
        var evidenceIds = await db.Evidence.Where(e => e.CaseId == id).Select(e => e.Id).ToListAsync(ct);
        foreach (var eid in evidenceIds)
            jobs.CancelWhere(j => j.Kind == "analysis" && j.Description == $"evidence:{eid}");
        jobs.CancelWhere(j => j.CaseId == id);

        // Büyük log tabloları için önce toplu silme
        await db.LogEntries.Where(e => e.CaseId == id).ExecuteDeleteAsync(ct);
        var reportFiles = c.Reports.Select(r => r.StoredFileName).ToList();
        db.Cases.Remove(c);
        await db.SaveChangesAsync(ct);

        store.DeleteDirectory(StorageArea.Evidence, id.ToString());
        store.DeleteDirectory(StorageArea.Logs, id.ToString());
        foreach (var r in reportFiles) SecureFileStore.TryDeleteFile(paths.Resolve(StorageArea.Reports, r));

        audit.Warn("case", $"Vaka kalıcı olarak silindi: {c.CaseNumber} ({evidenceIds.Count} delil, {reportFiles.Count} rapor)");
        await notifier.StatsChangedAsync();
    }

    // ------------------------------------------------------------ Notlar
    public async Task<CaseNoteDto> AddNoteAsync(int caseId, NoteRequest req, CancellationToken ct)
    {
        var c = await db.Cases.FindAsync([caseId], ct) ?? throw new NotFoundException($"Vaka #{caseId} bulunamadı.");
        if (string.IsNullOrWhiteSpace(req.Content)) throw new ValidationException("Not içeriği boş olamaz.");
        if (req.Content.Length > 8000) throw new ValidationException("Not en fazla 8000 karakter olabilir.");
        var note = new CaseNote
        {
            CaseId = caseId,
            Author = string.IsNullOrWhiteSpace(req.Author) ? "Analist" : req.Author.Trim()[..Math.Min(80, req.Author.Trim().Length)],
            Content = req.Content.Trim(),
            CreatedAt = DateTime.UtcNow
        };
        db.Notes.Add(note);
        c.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        audit.Info("case", $"Not eklendi ({note.Author}) → {c.CaseNumber}", caseId);
        return new CaseNoteDto(note.Id, note.Author, note.Content, note.CreatedAt);
    }

    public async Task DeleteNoteAsync(int caseId, int noteId, CancellationToken ct)
    {
        var n = await db.Notes.FirstOrDefaultAsync(x => x.Id == noteId && x.CaseId == caseId, ct)
                ?? throw new NotFoundException($"Not #{noteId} bulunamadı.");
        db.Notes.Remove(n);
        await db.SaveChangesAsync(ct);
        audit.Info("case", $"Not silindi #{noteId}", caseId);
    }

    // ------------------------------------------------------------ Yardımcılar
    private async Task<List<CaseSummaryDto>> ToSummariesAsync(List<InvestigationCase> list, CancellationToken ct)
    {
        var ids = list.Select(c => c.Id).ToList();
        var ev = await db.Evidence.AsNoTracking().Where(e => ids.Contains(e.CaseId))
            .GroupBy(e => e.CaseId)
            .Select(g => new { g.Key, Count = g.Count(), Bad = g.Count(e => e.ExtensionMismatch || e.Integrity == IntegrityStatus.Tampered || e.Integrity == IntegrityStatus.Missing) })
            .ToDictionaryAsync(x => x.Key, ct);
        var logsCount = await db.LogFiles.AsNoTracking().Where(f => ids.Contains(f.CaseId))
            .GroupBy(f => f.CaseId).Select(g => new { g.Key, Count = g.Count(), Flagged = g.Sum(f => f.FlaggedCount) })
            .ToDictionaryAsync(x => x.Key, ct);
        var notes = await db.Notes.AsNoTracking().Where(n => ids.Contains(n.CaseId))
            .GroupBy(n => n.CaseId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);

        return list.Select(c => new CaseSummaryDto(
            c.Id, c.CaseNumber, c.Title, c.Description, c.Status, c.Priority, c.Investigator, SplitTags(c.Tags),
            c.CreatedAt, c.UpdatedAt, c.ArchivedAt, c.IsDemo,
            ev.TryGetValue(c.Id, out var e) ? e.Count : 0,
            logsCount.TryGetValue(c.Id, out var l) ? l.Count : 0,
            notes.TryGetValue(c.Id, out var n) ? n : 0,
            (e?.Bad ?? 0) + (l?.Flagged ?? 0))).ToList();
    }

    private static void Validate(CaseUpsertRequest req)
    {
        if (string.IsNullOrWhiteSpace(req.Title)) throw new ValidationException("Vaka başlığı zorunludur.");
        if (req.Title.Length > 200) throw new ValidationException("Başlık en fazla 200 karakter olabilir.");
        if (req.Description.Length > 10_000) throw new ValidationException("Açıklama en fazla 10.000 karakter olabilir.");
        if (req.Investigator.Length > 120) throw new ValidationException("Soruşturmacı adı çok uzun.");
    }

    internal static string[] SplitTags(string tags) =>
        tags.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static string JoinTags(string[]? tags) =>
        tags is null ? "" : string.Join(',', tags.Select(t => t.Trim().Replace(",", " ")).Where(t => t.Length > 0).Distinct().Take(20));
}
