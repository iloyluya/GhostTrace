using System.Security.Cryptography;
using GhostTrace.Api.Data;
using GhostTrace.Api.Dtos;
using GhostTrace.Api.Infrastructure;
using GhostTrace.Api.Models;
using GhostTrace.Api.Realtime;
using GhostTrace.Api.Services.Audit;
using GhostTrace.Api.Services.Findings;
using GhostTrace.Api.Services.Logs;
using GhostTrace.Api.Services.Storage;
using GhostTrace.Api.Services.Timeline;
using Microsoft.EntityFrameworkCore;

namespace GhostTrace.Api.Services.Reports;

/// <summary>
/// Vaka raporu (PDF) üretir: özet, bulgular, delil/hash tablosu, bütünlük kontrolleri,
/// log istatistikleri (grafikli), zaman çizelgesi ve notlar. Rapor çalışma klasörüne
/// yazılır ve raporun kendi SHA-256 değeri de kaydedilir.
/// </summary>
public sealed class ReportService(
    GhostTraceDbContext db,
    FindingsService findings,
    TimelineService timeline,
    LogService logs,
    WorkspacePaths paths,
    IRealtimeNotifier notifier,
    IAuditService audit)
{
    private static readonly PdfColor Navy = PdfColor.Hex("0B1324");
    private static readonly PdfColor Teal = PdfColor.Hex("14B8A6");
    private static readonly PdfColor Red = PdfColor.Hex("E11D48");
    private static readonly PdfColor Amber = PdfColor.Hex("D97706");
    private static readonly PdfColor Ink = PdfColor.Hex("111827");
    private static readonly PdfColor Muted = PdfColor.Hex("6B7280");
    private static readonly PdfColor Line = PdfColor.Hex("D1D5DB");
    private static readonly PdfColor Zebra = PdfColor.Hex("F3F6FA");
    private static readonly PdfColor White = new(1, 1, 1);

    public async Task<ReportDto> GenerateAsync(int caseId, ReportRequest req, CancellationToken ct)
    {
        var c = await db.Cases.AsNoTracking()
                    .Include(x => x.Evidence).ThenInclude(e => e.IntegrityChecks)
                    .Include(x => x.Notes).Include(x => x.LogFiles)
                    .FirstOrDefaultAsync(x => x.Id == caseId, ct)
                ?? throw new NotFoundException($"Vaka #{caseId} bulunamadı.");

        var found = await findings.GetAsync(caseId, ct);
        var stats = await logs.StatsAsync(caseId, null, ct);
        var tl = req.IncludeTimeline
            ? await timeline.BuildAsync(caseId, new TimelineQuery { Scope = "significant", Limit = 5000 }, ct)
            : null;

        var pdf = new PdfDocumentWriter { Title = $"GhostTrace Raporu - {c.CaseNumber}", Author = req.PreparedBy ?? c.Investigator };
        var flow = new Flow(pdf, c.CaseNumber);
        flow.NewPage(first: true);

        // ------------------------------------------------------------ Kapak bloğu
        pdf.Text(40, flow.Y + 4, "DİJİTAL ADLİ BİLİŞİM İNCELEME RAPORU", PdfFont.Bold, 9, Teal);
        flow.Y += 24;
        foreach (var line in PdfDocumentWriter.Wrap(c.Title, PdfFont.Bold, 18, 515))
        {
            pdf.Text(40, flow.Y, line, PdfFont.Bold, 18, Ink);
            flow.Y += 22;
        }
        if (c.IsDemo)
        {
            pdf.Rect(40, flow.Y - 6, 515, 18, PdfColor.Hex("FEF3C7"));
            pdf.Text(46, flow.Y + 6, "ÖRNEK VERİ — Bu vaka eğitim amaçlı kurgusal (demo) verilerle oluşturulmuştur.", PdfFont.Bold, 8.5, Amber);
            flow.Y += 22;
        }
        flow.Y += 6;

        flow.KeyValueGrid([
            ("Vaka No", c.CaseNumber), ("Durum", StatusTr(c.Status)),
            ("Öncelik", PriorityTr(c.Priority)), ("Soruşturmacı", string.IsNullOrWhiteSpace(c.Investigator) ? "—" : c.Investigator),
            ("Oluşturulma", $"{c.CreatedAt:yyyy-MM-dd HH:mm} UTC"), ("Rapor tarihi", $"{DateTime.UtcNow:yyyy-MM-dd HH:mm} UTC"),
            ("Delil sayısı", c.Evidence.Count.ToString()), ("Log kaydı", stats.Total.ToString("N0")),
        ]);

        flow.Section("1. Vaka Özeti");
        flow.Paragraph(string.IsNullOrWhiteSpace(c.Description) ? "Açıklama girilmemiş." : c.Description);

        // Özet metrik kutuları
        flow.Ensure(56);
        var boxes = new (string label, string value, PdfColor color)[]
        {
            ("Bulgu", found.Count.ToString(), Teal),
            ("Kritik", found.Count(f => f.Severity == "Critical").ToString(), Red),
            ("İşaretli olay", stats.Flagged.ToString("N0"), Amber),
            ("Doğrulanan delil", c.Evidence.Count(e => e.Integrity == IntegrityStatus.Verified) + "/" + c.Evidence.Count, Teal),
        };
        for (var i = 0; i < boxes.Length; i++)
        {
            var x = 40 + i * 131;
            pdf.Rect(x, flow.Y, 123, 46, Zebra);
            pdf.Rect(x, flow.Y, 3, 46, boxes[i].color);
            pdf.Text(x + 12, flow.Y + 20, boxes[i].value, PdfFont.Bold, 16, Ink);
            pdf.Text(x + 12, flow.Y + 36, boxes[i].label, PdfFont.Regular, 8, Muted);
        }
        flow.Y += 60;

        // ------------------------------------------------------------ Bulgular
        flow.Section("2. Önemli Bulgular");
        if (found.Count == 0) flow.Paragraph("Otomatik analiz herhangi bir anormallik tespit etmedi.", Muted);
        foreach (var f in found.Take(40))
        {
            var detailLines = PdfDocumentWriter.Wrap(f.Detail, PdfFont.Regular, 8.5, 440);
            flow.Ensure(18 + detailLines.Count * 11);
            var col = SevColor(f.Severity);
            pdf.Rect(40, flow.Y - 9, 62, 13, col);
            pdf.Text(44, flow.Y, SevTr(f.Severity).ToUpperInvariant(), PdfFont.Bold, 7, White);
            pdf.Text(110, flow.Y, PdfDocumentWriter.Ellipsize(f.Title, PdfFont.Bold, 9.5, 440), PdfFont.Bold, 9.5, Ink);
            pdf.TextRight(555, flow.Y, f.Category, PdfFont.Regular, 7.5, Muted);
            flow.Y += 12;
            foreach (var l in detailLines) { pdf.Text(110, flow.Y, l, PdfFont.Regular, 8.5, Muted); flow.Y += 11; }
            flow.Y += 6;
        }

        // ------------------------------------------------------------ Deliller ve hash değerleri
        flow.Section("3. Deliller ve Hash Değerleri");
        if (c.Evidence.Count == 0) flow.Paragraph("Bu vakaya delil eklenmemiş.", Muted);
        foreach (var e in c.Evidence.OrderBy(x => x.AcquiredAt))
        {
            flow.Ensure(92);
            pdf.Rect(40, flow.Y - 2, 515, 84, Zebra);
            pdf.Rect(40, flow.Y - 2, 3, 84, e.Integrity == IntegrityStatus.Verified ? Teal : e.Integrity == IntegrityStatus.Unverified ? Muted : Red);
            pdf.Text(50, flow.Y + 11, PdfDocumentWriter.Ellipsize($"#{e.Id}  {e.OriginalFileName}", PdfFont.Bold, 10, 380), PdfFont.Bold, 10, Ink);
            pdf.TextRight(548, flow.Y + 11, IntegrityTr(e.Integrity), PdfFont.Bold, 8.5,
                e.Integrity == IntegrityStatus.Verified ? Teal : e.Integrity == IntegrityStatus.Unverified ? Muted : Red);
            var meta = $"{e.DetectedType ?? "?"} · {FormatSize(e.SizeBytes)} · Entropi {(e.Entropy is null ? "—" : e.Entropy.Value.ToString("F2"))}" +
                       (e.ExtensionMismatch ? " · UZANTI/İMZA UYUŞMAZLIĞI" : "") + (e.PotentiallyDangerous ? " · ÇALIŞTIRILABİLİR" : "");
            pdf.Text(50, flow.Y + 24, PdfDocumentWriter.Ellipsize(meta, PdfFont.Regular, 8, 495), PdfFont.Regular, 8, e.ExtensionMismatch ? Red : Muted);
            pdf.Text(50, flow.Y + 38, "SHA-256", PdfFont.Bold, 7.5, Muted);
            pdf.Text(100, flow.Y + 38, e.AcquisitionSha256, PdfFont.Mono, 7.5, Ink);
            pdf.Text(50, flow.Y + 50, "MD5", PdfFont.Bold, 7.5, Muted);
            pdf.Text(100, flow.Y + 50, e.AcquisitionMd5, PdfFont.Mono, 7.5, Ink);
            pdf.Text(50, flow.Y + 62, "Doğrulama", PdfFont.Bold, 7.5, Muted);
            pdf.Text(100, flow.Y + 62, e.VerificationSha256 ?? "henüz doğrulanmadı", PdfFont.Mono, 7.5,
                e.VerificationSha256 is null || e.VerificationSha256 == e.AcquisitionSha256 ? Ink : Red);
            pdf.Text(50, flow.Y + 74, $"Edinim: {e.AcquiredAt:yyyy-MM-dd HH:mm:ss} UTC" +
                                      (e.ClientLastModified is null ? "" : $"   Son değişiklik: {e.ClientLastModified:yyyy-MM-dd HH:mm:ss} UTC") +
                                      (e.EmbeddedTimestamp is null ? "" : $"   Gömülü: {e.EmbeddedTimestamp:yyyy-MM-dd HH:mm:ss}"),
                PdfFont.Regular, 7.5, Muted);
            flow.Y += 92;
        }

        // ------------------------------------------------------------ Bütünlük
        if (req.IncludeIntegrity)
        {
            var checks = c.Evidence.SelectMany(e => e.IntegrityChecks.Select(ic => (e, ic))).OrderByDescending(x => x.ic.CheckedAt).Take(40).ToList();
            flow.Section("4. Bütünlük Kontrolleri (Delil Zinciri)");
            if (checks.Count == 0) flow.Paragraph("Henüz bütünlük kontrolü yapılmadı.", Muted);
            else
            {
                flow.TableHeader([("Zaman (UTC)", 40), ("Delil", 140), ("Hesaplanan SHA-256 (ilk 32)", 300), ("Sonuç", 505)]);
                foreach (var (e, ic) in checks)
                {
                    flow.TableRow([
                        ($"{ic.CheckedAt:yyyy-MM-dd HH:mm:ss}", 40, PdfFont.Regular, Ink),
                        (PdfDocumentWriter.Ellipsize(e.OriginalFileName, PdfFont.Regular, 8, 150), 140, PdfFont.Regular, Ink),
                        ((ic.ActualSha256 ?? "—")[..Math.Min(32, (ic.ActualSha256 ?? "—").Length)], 300, PdfFont.Mono, Ink),
                        (ic.Match ? "EŞLEŞTİ" : "UYUŞMAZ", 505, PdfFont.Bold, ic.Match ? Teal : Red)
                    ]);
                }
            }
        }

        // ------------------------------------------------------------ Log analizi
        if (req.IncludeLogs)
        {
            flow.Section("5. Log Analizi");
            if (stats.Total == 0) flow.Paragraph("Bu vakaya log dosyası yüklenmemiş.", Muted);
            else
            {
                foreach (var lf in c.LogFiles)
                    flow.Paragraph($"• {lf.FileName} — {lf.Format}, {lf.ParsedLines:N0}/{lf.TotalLines:N0} satır, {lf.FlaggedCount:N0} işaretli, SHA-256 {lf.Sha256[..16]}…");
                flow.Paragraph($"Toplam {stats.Total:N0} olay, {stats.Flagged:N0} işaretli, {stats.FailedLogins:N0} başarısız oturum açma, " +
                               $"{stats.UniqueIps} benzersiz IP, {stats.UniqueUsers} benzersiz kullanıcı. " +
                               $"Aralık: {stats.FirstEvent:yyyy-MM-dd HH:mm} – {stats.LastEvent:yyyy-MM-dd HH:mm} UTC.");

                // Saatlik dağılım grafiği (çubuklar)
                flow.Ensure(150);
                pdf.Text(40, flow.Y + 4, "Saatlik olay dağılımı (kırmızı: işaretli, gri bant: olağan dışı saatler)", PdfFont.Bold, 8.5, Ink);
                var chartTop = flow.Y + 14;
                const double chartH = 100, chartLeft = 50, barW = 19.5;
                var max = Math.Max(1, stats.ByHour.Max(h => h.Count));
                foreach (var h in stats.ByHour)
                {
                    var x = chartLeft + h.Hour * (barW + 1.8);
                    if (h.OffHours) pdf.Rect(x - 0.9, chartTop, barW + 1.8, chartH, PdfColor.Hex("EEF0F4"));
                    var barH = chartH * h.Count / max;
                    var flaggedH = chartH * h.Flagged / max;
                    if (barH > 0) pdf.Rect(x, chartTop + chartH - barH, barW, barH, PdfColor.Hex("5EEAD4"));
                    if (flaggedH > 0) pdf.Rect(x, chartTop + chartH - flaggedH, barW, flaggedH, Red);
                    pdf.Text(x + 4, chartTop + chartH + 10, h.Hour.ToString("00"), PdfFont.Regular, 6.5, Muted);
                }
                pdf.Line(chartLeft - 2, chartTop + chartH, chartLeft + 24 * (barW + 1.8), chartTop + chartH, Line);
                pdf.Text(40, chartTop + 6, max.ToString(), PdfFont.Regular, 6.5, Muted);
                flow.Y = chartTop + chartH + 24;

                // En çok görülen IP'ler & bayraklar
                flow.Ensure(30);
                var colY = flow.Y;
                pdf.Text(40, colY, "En aktif kaynak IP'ler", PdfFont.Bold, 9, Ink);
                pdf.Text(300, colY, "Anormallik bayrakları", PdfFont.Bold, 9, Ink);
                var rows = Math.Max(stats.TopIps.Count, stats.ByFlag.Count);
                flow.Y += 13;
                for (var i = 0; i < Math.Min(rows, 10); i++)
                {
                    flow.Ensure(12);
                    if (i < stats.TopIps.Count)
                    {
                        pdf.Text(40, flow.Y, stats.TopIps[i].Key, PdfFont.Mono, 8, Ink);
                        pdf.TextRight(250, flow.Y, stats.TopIps[i].Count.ToString("N0"), PdfFont.Regular, 8, Muted);
                    }
                    if (i < stats.ByFlag.Count)
                    {
                        pdf.Text(300, flow.Y, stats.ByFlag[i].Key, PdfFont.Mono, 8, SevColor(LogFlags.SeverityOf(stats.ByFlag[i].Key)));
                        pdf.TextRight(555, flow.Y, stats.ByFlag[i].Count.ToString("N0"), PdfFont.Regular, 8, Muted);
                    }
                    flow.Y += 12;
                }
                flow.Y += 6;
            }
        }

        // ------------------------------------------------------------ Zaman çizelgesi
        if (tl is not null)
        {
            flow.Section("6. Zaman Çizelgesi (önemli olaylar)");
            var important = tl.Events.Where(e => LogFlags.Rank(e.Severity) >= 2 || e.Source != "log").ToList();
            var shown = important.Count > 120 ? important.Where(e => LogFlags.Rank(e.Severity) >= 3 || e.Source != "log").Take(120).ToList() : important;
            if (shown.Count == 0) flow.Paragraph("Zaman çizelgesinde olay yok.", Muted);
            else
            {
                if (important.Count > shown.Count)
                    flow.Paragraph($"{important.Count} önemli olaydan en kritik {shown.Count} tanesi gösteriliyor.", Muted);
                flow.TableHeader([("Zaman (UTC)", 40), ("Kaynak", 135), ("Olay", 190), ("Önem", 505)]);
                foreach (var e in shown)
                {
                    flow.TableRow([
                        ($"{e.Timestamp:yyyy-MM-dd HH:mm:ss}", 40, PdfFont.Mono, Ink),
                        (e.Source, 135, PdfFont.Regular, Muted),
                        (PdfDocumentWriter.Ellipsize(e.Title, PdfFont.Regular, 8, 305), 190, PdfFont.Regular, Ink),
                        (SevTr(e.Severity), 505, PdfFont.Bold, SevColor(e.Severity))
                    ]);
                }
            }
        }

        // ------------------------------------------------------------ Notlar
        if (req.IncludeNotes)
        {
            flow.Section("7. Soruşturma Notları");
            if (c.Notes.Count == 0) flow.Paragraph("Not yok.", Muted);
            foreach (var n in c.Notes.OrderBy(n => n.CreatedAt))
            {
                flow.Ensure(26);
                pdf.Text(40, flow.Y, $"{n.CreatedAt:yyyy-MM-dd HH:mm} UTC — {n.Author}", PdfFont.Bold, 8.5, Teal);
                flow.Y += 12;
                flow.Paragraph(n.Content);
            }
        }

        // ------------------------------------------------------------ Beyan
        flow.Section("Beyan");
        flow.Paragraph("Bu rapor GhostTrace tarafından otomatik olarak üretilmiştir. Hash değerleri SHA-256 ile, delil dosyaları " +
                       "izole çalışma klasöründe salt-okunur olarak saklanırken hesaplanmıştır. Yüklenen hiçbir içerik çalıştırılmamıştır. " +
                       "Zaman damgaları UTC'dir; saat dilimi içermeyen log kayıtları UTC kabul edilmiştir.", Muted);

        // Altbilgi: sayfa numaraları (toplam sayfa sayısı artık biliniyor)
        var total = pdf.PageCount;
        for (var i = 0; i < total; i++)
        {
            var page = i;
            pdf.OnPage(i, () =>
            {
                pdf.Line(40, 812, 555, 812, Line);
                pdf.Text(40, 824, $"GhostTrace · {c.CaseNumber} · Gizli — yalnızca yetkili soruşturma personeli", PdfFont.Regular, 7, Muted);
                pdf.TextRight(555, 824, $"Sayfa {page + 1} / {total}", PdfFont.Regular, 7, Muted);
            });
        }

        var bytes = pdf.Build();
        var sha = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        var fileName = $"{c.CaseNumber}_rapor_{DateTime.UtcNow:yyyyMMdd_HHmmss}.pdf";
        var storedName = $"{Guid.NewGuid():N}.pdf";
        var path = paths.Resolve(StorageArea.Reports, storedName);
        await File.WriteAllBytesAsync(path, bytes, ct);
        File.SetAttributes(path, FileAttributes.ReadOnly);

        var report = new GeneratedReport
        {
            CaseId = caseId, FileName = fileName, StoredFileName = storedName, Sha256 = sha,
            SizeBytes = bytes.Length, PageCount = total, CreatedAt = DateTime.UtcNow
        };
        db.Reports.Add(report);
        await db.SaveChangesAsync(ct);
        audit.Info("report", $"PDF rapor üretildi: {fileName} ({total} sayfa, {bytes.Length:N0} B, SHA-256 {sha[..16]}…)", caseId);
        await notifier.StatsChangedAsync();
        return ToDto(report);
    }

    public async Task<List<ReportDto>> ListAsync(int? caseId, CancellationToken ct)
    {
        var q = db.Reports.AsNoTracking();
        if (caseId.HasValue) q = q.Where(r => r.CaseId == caseId);
        return (await q.OrderByDescending(r => r.CreatedAt).ToListAsync(ct)).Select(ToDto).ToList();
    }

    public async Task<(string path, string fileName)> GetFileAsync(int id, CancellationToken ct)
    {
        var r = await db.Reports.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException($"Rapor #{id} bulunamadı.");
        var path = paths.Resolve(StorageArea.Reports, r.StoredFileName);
        if (!File.Exists(path)) throw new NotFoundException("Rapor dosyası diskte bulunamadı.");
        return (path, r.FileName);
    }

    public async Task DeleteAsync(int id, CancellationToken ct)
    {
        var r = await db.Reports.FindAsync([id], ct) ?? throw new NotFoundException($"Rapor #{id} bulunamadı.");
        db.Reports.Remove(r);
        await db.SaveChangesAsync(ct);
        SecureFileStore.TryDeleteFile(paths.Resolve(StorageArea.Reports, r.StoredFileName));
        audit.Warn("report", $"Rapor silindi: {r.FileName}", r.CaseId);
    }

    public static ReportDto ToDto(GeneratedReport r) => new(r.Id, r.CaseId, r.FileName, r.Sha256, r.SizeBytes, r.PageCount, r.CreatedAt);

    // ------------------------------------------------------------ Yardımcılar
    private static PdfColor SevColor(string s) => s switch
    {
        "Critical" => Red, "High" => PdfColor.Hex("EA580C"), "Medium" => Amber, "Low" => Teal, _ => Muted
    };

    private static string SevTr(string s) => s switch
    {
        "Critical" => "Kritik", "High" => "Yüksek", "Medium" => "Orta", "Low" => "Düşük", _ => "Bilgi"
    };

    private static string StatusTr(CaseStatus s) => s switch
    {
        CaseStatus.Open => "Açık", CaseStatus.InProgress => "İnceleniyor", CaseStatus.Closed => "Kapandı", _ => "Arşivlendi"
    };

    private static string PriorityTr(CasePriority p) => p switch
    {
        CasePriority.Low => "Düşük", CasePriority.Medium => "Orta", CasePriority.High => "Yüksek", _ => "Kritik"
    };

    private static string IntegrityTr(IntegrityStatus s) => s switch
    {
        IntegrityStatus.Verified => "DOĞRULANDI", IntegrityStatus.Tampered => "DEĞİŞTİRİLMİŞ",
        IntegrityStatus.Missing => "KAYIP", _ => "DOĞRULANMADI"
    };

    internal static string FormatSize(long b) => b switch
    {
        < 1024 => $"{b} B",
        < 1024 * 1024 => $"{b / 1024.0:F1} KB",
        _ => $"{b / 1024.0 / 1024.0:F2} MB"
    };

    /// <summary>Dikey akış düzeni: imleç, sayfa sonu ve üstbilgi yönetimi.</summary>
    private sealed class Flow(PdfDocumentWriter pdf, string caseNumber)
    {
        public double Y;
        private const double Bottom = 790;

        public void NewPage(bool first = false)
        {
            pdf.AddPage();
            pdf.Rect(0, 0, PdfDocumentWriter.PageWidth, first ? 64 : 34, Navy);
            pdf.Rect(0, first ? 64 : 34, PdfDocumentWriter.PageWidth, 2, Teal);
            if (first)
            {
                pdf.Text(40, 30, "GHOSTTRACE", PdfFont.Bold, 16, White);
                pdf.Text(40, 46, "Digital Forensics & Incident Investigation Platform", PdfFont.Regular, 8.5, PdfColor.Hex("99F6E4"));
                pdf.TextRight(555, 30, caseNumber, PdfFont.Mono, 10, White);
                pdf.TextRight(555, 46, $"{DateTime.UtcNow:yyyy-MM-dd HH:mm} UTC", PdfFont.Regular, 8, PdfColor.Hex("99F6E4"));
                Y = 92;
            }
            else
            {
                pdf.Text(40, 22, "GHOSTTRACE", PdfFont.Bold, 10, White);
                pdf.TextRight(555, 22, caseNumber, PdfFont.Mono, 9, White);
                Y = 60;
            }
        }

        public void Ensure(double height)
        {
            if (Y + height > Bottom) NewPage();
        }

        public void Section(string title)
        {
            Ensure(40);
            Y += 10;
            pdf.Text(40, Y, title, PdfFont.Bold, 12.5, Ink);
            Y += 6;
            pdf.Line(40, Y, 555, Y, Teal, 1);
            Y += 14;
        }

        public void Paragraph(string text, PdfColor? color = null)
        {
            foreach (var line in PdfDocumentWriter.Wrap(text, PdfFont.Regular, 9, 515))
            {
                Ensure(13);
                pdf.Text(40, Y, line, PdfFont.Regular, 9, color ?? Ink);
                Y += 12.5;
            }
            Y += 4;
        }

        public void KeyValueGrid((string key, string value)[] items)
        {
            for (var i = 0; i < items.Length; i += 2)
            {
                Ensure(16);
                for (var j = 0; j < 2 && i + j < items.Length; j++)
                {
                    var x = 40 + j * 262;
                    pdf.Text(x, Y, items[i + j].key, PdfFont.Regular, 8, Muted);
                    pdf.Text(x + 80, Y, PdfDocumentWriter.Ellipsize(items[i + j].value, PdfFont.Bold, 9, 175), PdfFont.Bold, 9, Ink);
                }
                Y += 15;
            }
        }

        private (string text, double x)[]? _header;

        public void TableHeader((string text, double x)[] cols)
        {
            _header = cols;
            Ensure(30);
            DrawHeader();
        }

        private void DrawHeader()
        {
            pdf.Rect(36, Y - 10, 523, 15, Navy);
            foreach (var (text, x) in _header!) pdf.Text(x, Y, text, PdfFont.Bold, 7.5, White);
            Y += 14;
        }

        private int _row;

        public void TableRow((string text, double x, PdfFont font, PdfColor color)[] cells)
        {
            if (Y + 12 > Bottom) { NewPage(); if (_header is not null) DrawHeader(); }
            if (_row++ % 2 == 0) pdf.Rect(36, Y - 9, 523, 12, Zebra);
            foreach (var (text, x, font, color) in cells) pdf.Text(x, Y, text, font, 7.8, color);
            Y += 12;
        }
    }
}
