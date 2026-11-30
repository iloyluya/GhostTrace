using System.Text.Json;
using GhostTrace.Api.Data;
using GhostTrace.Api.Infrastructure;
using GhostTrace.Api.Services.Binary;
using GhostTrace.Api.Services.Evidence;
using GhostTrace.Api.Services.Logs;
using Microsoft.EntityFrameworkCore;

namespace GhostTrace.Api.Services.Timeline;

public sealed record TimelineEvent(
    string Id,
    DateTime Timestamp,
    string Source,      // evidence | log | note | integrity | archive
    string Type,
    string Title,
    string Detail,
    string Severity,
    string? Ip,
    string? User,
    int? EvidenceId,
    long? LogEntryId,
    string[] Tags,
    string[] Keywords);

public sealed record TimelineResult(IReadOnlyList<TimelineEvent> Events, int TotalBeforeLimit, DateTime? Start, DateTime? End,
    IReadOnlyList<TimelineBucket> Histogram);

public sealed record TimelineBucket(DateTime Start, int Count, int Critical);

public sealed record RelatedEvent(TimelineEvent Event, string[] Reasons, double Score);

public sealed class TimelineQuery
{
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }
    public string? Sources { get; set; }
    public string? MinSeverity { get; set; }
    public string? Search { get; set; }
    public string? Ip { get; set; }
    public string? User { get; set; }
    /// <summary>"significant" (varsayılan): işaretli/önemli log olayları; "all": tüm log satırları.</summary>
    public string Scope { get; set; } = "significant";
    public int Limit { get; set; } = 1500;
}

/// <summary>
/// Dosya metadata'sı, gömülü zaman damgaları, arşiv girdileri, bütünlük kontrolleri,
/// log kayıtları ve notları tek bir kronolojik zaman çizelgesinde birleştirir.
/// </summary>
public sealed class TimelineService(GhostTraceDbContext db)
{
    private static readonly HashSet<string> SignificantTypes =
    [
        EventTypes.AuthSuccess, EventTypes.AccountCreated, EventTypes.AccountChange, EventTypes.LogCleared,
        EventTypes.PrivilegeUse, EventTypes.ServiceInstalled, EventTypes.ObjectAccess, EventTypes.ProcessCreated
    ];

    public async Task<TimelineResult> BuildAsync(int caseId, TimelineQuery q, CancellationToken ct)
    {
        if (!await db.Cases.AnyAsync(c => c.Id == caseId, ct)) throw new NotFoundException($"Vaka #{caseId} bulunamadı.");
        var all = await CollectAsync(caseId, q.Scope == "all", ct);

        var sources = string.IsNullOrWhiteSpace(q.Sources)
            ? null
            : q.Sources.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var minRank = string.IsNullOrWhiteSpace(q.MinSeverity) ? 0 : LogFlags.Rank(q.MinSeverity);

        IEnumerable<TimelineEvent> filtered = all;
        if (sources is not null) filtered = filtered.Where(e => sources.Contains(e.Source));
        if (minRank > 0) filtered = filtered.Where(e => LogFlags.Rank(e.Severity) >= minRank);
        if (q.From.HasValue) filtered = filtered.Where(e => e.Timestamp >= q.From.Value.ToUniversalTime());
        if (q.To.HasValue) filtered = filtered.Where(e => e.Timestamp <= q.To.Value.ToUniversalTime());
        if (!string.IsNullOrWhiteSpace(q.Ip)) filtered = filtered.Where(e => e.Ip != null && e.Ip.Contains(q.Ip.Trim()));
        if (!string.IsNullOrWhiteSpace(q.User)) filtered = filtered.Where(e => e.User != null && e.User.Contains(q.User.Trim(), StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(q.Search))
        {
            var t = q.Search.Trim();
            filtered = filtered.Where(e => e.Title.Contains(t, StringComparison.OrdinalIgnoreCase) || e.Detail.Contains(t, StringComparison.OrdinalIgnoreCase));
        }

        var list = filtered.OrderBy(e => e.Timestamp).ToList();
        var limited = list.Take(Math.Clamp(q.Limit, 10, 5000)).ToList();
        return new TimelineResult(limited, list.Count,
            list.Count > 0 ? list[0].Timestamp : null,
            list.Count > 0 ? list[^1].Timestamp : null,
            BuildHistogram(list));
    }

    /// <summary>
    /// Seçilen olayla ilişkili olayları bulur: aynı IP, aynı kullanıcı, aynı dosya adı
    /// veya zaman penceresi içinde gerçekleşme. Her neden puana katkı yapar.
    /// </summary>
    public async Task<IReadOnlyList<RelatedEvent>> RelatedAsync(int caseId, string eventId, int windowMinutes, CancellationToken ct)
    {
        var all = await CollectAsync(caseId, includeAllLogs: true, ct);
        var target = all.FirstOrDefault(e => e.Id == eventId) ?? throw new NotFoundException($"Olay '{eventId}' bulunamadı.");
        var window = TimeSpan.FromMinutes(Math.Clamp(windowMinutes, 1, 24 * 60));

        var related = new List<RelatedEvent>();
        foreach (var e in all)
        {
            if (e.Id == target.Id) continue;
            var reasons = new List<string>();
            double score = 0;
            if (target.Ip is not null && e.Ip == target.Ip) { reasons.Add($"Aynı IP ({e.Ip})"); score += 3; }
            if (target.User is not null && e.User is not null && string.Equals(e.User, target.User, StringComparison.OrdinalIgnoreCase))
            { reasons.Add($"Aynı kullanıcı ({e.User})"); score += 3; }
            var sharedKeyword = target.Keywords.Intersect(e.Keywords, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
            if (sharedKeyword is not null) { reasons.Add($"Ortak dosya adı ({sharedKeyword})"); score += 4; }
            var delta = (e.Timestamp - target.Timestamp).Duration();
            if (delta <= window)
            {
                reasons.Add($"Zaman yakınlığı (±{(delta.TotalMinutes < 1 ? $"{delta.TotalSeconds:F0} sn" : $"{delta.TotalMinutes:F0} dk")})");
                score += 2 * (1 - delta.TotalMinutes / window.TotalMinutes) + 0.5;
            }
            if (reasons.Count == 0) continue;
            // Yalnızca zaman yakınlığı olan düşük önemli olayları ele
            if (reasons.Count == 1 && score < 3 && e.Severity == "Info" && e.Source == "log") continue;
            related.Add(new RelatedEvent(e, reasons.ToArray(), Math.Round(score + LogFlags.Rank(e.Severity) * 0.25, 2)));
        }
        return related.OrderByDescending(r => r.Score).ThenBy(r => r.Event.Timestamp).Take(60).ToList();
    }

    internal async Task<List<TimelineEvent>> CollectAsync(int caseId, bool includeAllLogs, CancellationToken ct)
    {
        var events = new List<TimelineEvent>();

        // ---------------- Deliller
        var evidence = await db.Evidence.AsNoTracking().Where(e => e.CaseId == caseId).Include(e => e.IntegrityChecks).ToListAsync(ct);
        foreach (var e in evidence)
        {
            var kw = new[] { e.OriginalFileName };
            var sev = e.Integrity == Models.IntegrityStatus.Tampered ? "Critical" : e.ExtensionMismatch ? "High" : e.PotentiallyDangerous ? "Medium" : "Info";
            var tags = new List<string>();
            if (e.ExtensionMismatch) tags.Add("EXT_MISMATCH");
            if (e.PotentiallyDangerous) tags.Add("EXECUTABLE");
            events.Add(new($"ev:{e.Id}:acq", e.AcquiredAt, "evidence", "EVIDENCE_ACQUIRED",
                $"Delil edinildi: {e.OriginalFileName}",
                $"{e.DetectedType ?? "?"} · {e.SizeBytes:N0} B · SHA-256 {e.AcquisitionSha256[..16]}…", sev, null, null, e.Id, null, tags.ToArray(), kw));

            if (e.ClientLastModified is { } lm)
                events.Add(new($"ev:{e.Id}:mod", lm, "evidence", "FILE_MODIFIED",
                    $"Dosya son değişiklik: {e.OriginalFileName}", "Kaynak sistemdeki son değiştirilme zamanı (istemci metadata'sı).",
                    "Info", null, null, e.Id, null, [], kw));

            if (e.EmbeddedTimestamp is { } emb)
                events.Add(new($"ev:{e.Id}:emb", emb, "evidence", "EMBEDDED_TIMESTAMP",
                    $"{e.EmbeddedTimestampSource ?? "Gömülü zaman damgası"}: {e.OriginalFileName}",
                    "Dosya içeriğinden ayrıştırılan zaman damgası.", e.PotentiallyDangerous ? "Medium" : "Info", null, null, e.Id, null, [], kw));

            if (!string.IsNullOrEmpty(e.StructureJson))
            {
                var structure = JsonSerializer.Deserialize<FileStructure>(e.StructureJson, EvidenceService.Json);
                var i = 0;
                foreach (var entry in structure?.ArchiveEntries.Where(a => a.LastWriteUtc.HasValue).Take(50) ?? [])
                {
                    var name = Path.GetFileName(entry.Name);
                    events.Add(new($"ev:{e.Id}:zip:{i++}", entry.LastWriteUtc!.Value, "archive", "ARCHIVE_ENTRY",
                        $"Arşiv girdisi: {entry.Name}", $"{e.OriginalFileName} içinde · {entry.Size:N0} B",
                        e.ExtensionMismatch ? "Medium" : "Info", null, null, e.Id, null, [], [name, e.OriginalFileName]));
                }
            }

            foreach (var c in e.IntegrityChecks)
                events.Add(new($"ic:{c.Id}", c.CheckedAt, "integrity", c.Match ? "INTEGRITY_OK" : "INTEGRITY_FAIL",
                    c.Match ? $"Bütünlük doğrulandı: {e.OriginalFileName}" : $"BÜTÜNLÜK BOZUK: {e.OriginalFileName}",
                    $"Beklenen {c.ExpectedSha256[..16]}… / Hesaplanan {(c.ActualSha256 ?? "—")[..Math.Min(16, (c.ActualSha256 ?? "—").Length)]}… ({c.Trigger})",
                    c.Match ? "Info" : "Critical", null, null, e.Id, null, [], kw));
        }
        var fileNames = evidence.Select(e => e.OriginalFileName)
            .Concat(evidence.SelectMany(e => ArchiveNames(e.StructureJson)))
            .Where(n => n.Length >= 5).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        // ---------------- Log kayıtları
        var logQuery = db.LogEntries.AsNoTracking().Where(l => l.CaseId == caseId);
        if (!includeAllLogs)
            logQuery = logQuery.Where(l => l.Flags != "" || SignificantTypes.Contains(l.EventType));
        var logs = await logQuery.OrderBy(l => l.Timestamp).Take(20000).ToListAsync(ct);
        foreach (var l in logs)
        {
            var flags = l.Flags.Split(',', StringSplitOptions.RemoveEmptyEntries);
            var kws = fileNames.Where(n => l.Message.Contains(n, StringComparison.OrdinalIgnoreCase)).ToArray();
            events.Add(new($"log:{l.Id}", l.Timestamp, "log", l.EventType,
                Describe(l.EventType, l.UserName, l.SourceIp, l.EventCode),
                l.Message, l.Severity, l.SourceIp, l.UserName, null, l.Id, flags, kws));
        }

        // ---------------- Notlar
        var notes = await db.Notes.AsNoTracking().Where(n => n.CaseId == caseId).ToListAsync(ct);
        events.AddRange(notes.Select(n => new TimelineEvent($"note:{n.Id}", n.CreatedAt, "note", "NOTE",
            $"Soruşturma notu ({n.Author})", n.Content, "Info", null, null, null, null, [],
            fileNames.Where(f => n.Content.Contains(f, StringComparison.OrdinalIgnoreCase)).ToArray())));

        return events;
    }

    private static IEnumerable<string> ArchiveNames(string? json)
    {
        if (string.IsNullOrEmpty(json)) return [];
        var s = JsonSerializer.Deserialize<FileStructure>(json, EvidenceService.Json);
        return s?.ArchiveEntries.Select(a => Path.GetFileName(a.Name)).Where(n => n.Length > 0) ?? [];
    }

    private static string Describe(string type, string? user, string? ip, string? code)
    {
        var who = user is null ? "" : $" · {user}";
        var from = ip is null ? "" : $" ← {ip}";
        var c = code is null ? "" : $" [{code}]";
        return type switch
        {
            EventTypes.AuthFailure => $"Başarısız oturum açma{who}{from}",
            EventTypes.AuthSuccess => $"Başarılı oturum açma{who}{from}",
            EventTypes.PrivilegeUse => $"Yetki kullanımı{who}{c}",
            EventTypes.AccountCreated => $"Hesap oluşturuldu{who}{c}",
            EventTypes.AccountChange => $"Hesap değişikliği{who}{c}",
            EventTypes.LogCleared => $"Denetim günlüğü temizlendi{who}{c}",
            EventTypes.ObjectAccess => $"Nesne/dosya erişimi{who}{c}",
            EventTypes.ProcessCreated => $"Süreç oluşturuldu{who}{c}",
            EventTypes.ServiceInstalled => $"Servis kuruldu{who}{c}",
            EventTypes.SessionOpen => $"Oturum açıldı{who}",
            EventTypes.SessionClose => $"Oturum kapandı{who}",
            EventTypes.HttpRequest => $"HTTP isteği{from}{c}",
            EventTypes.HttpError => $"HTTP hata yanıtı{from}{c}",
            _ => $"Sistem olayı{c}"
        };
    }

    private static List<TimelineBucket> BuildHistogram(List<TimelineEvent> events)
    {
        if (events.Count == 0) return [];
        var start = events[0].Timestamp;
        var end = events[^1].Timestamp;
        var span = end - start;
        // Aralığa göre kova genişliği: ≤2 gün → 1 saat, ≤30 gün → 1 gün, daha fazlası → 1 hafta
        var bucket = span <= TimeSpan.FromHours(6) ? TimeSpan.FromMinutes(10)
            : span <= TimeSpan.FromDays(2) ? TimeSpan.FromHours(1)
            : span <= TimeSpan.FromDays(60) ? TimeSpan.FromDays(1)
            : TimeSpan.FromDays(7);
        var origin = new DateTime(start.Ticks - start.Ticks % bucket.Ticks, DateTimeKind.Utc);
        return events.GroupBy(e => (e.Timestamp.Ticks - origin.Ticks) / bucket.Ticks)
            .OrderBy(g => g.Key)
            .Select(g => new TimelineBucket(origin.AddTicks(g.Key * bucket.Ticks), g.Count(), g.Count(e => LogFlags.Rank(e.Severity) >= 3)))
            .ToList();
    }
}
