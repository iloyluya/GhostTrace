using System.Diagnostics;
using System.Text;
using GhostTrace.Api.Data;
using GhostTrace.Api.Dtos;
using GhostTrace.Api.Infrastructure;
using GhostTrace.Api.Models;
using GhostTrace.Api.Options;
using GhostTrace.Api.Realtime;
using GhostTrace.Api.Services.Audit;
using GhostTrace.Api.Services.Binary;
using GhostTrace.Api.Services.Hashing;
using GhostTrace.Api.Services.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace GhostTrace.Api.Services.Logs;

public sealed class LogService(
    GhostTraceDbContext db,
    ISecureFileStore store,
    IRealtimeNotifier notifier,
    IAuditService audit,
    IOptions<GhostTraceOptions> options)
{
    private readonly GhostTraceOptions _opt = options.Value;
    private const int MaxLineLength = 64 * 1024;
    private const int InsertBatchSize = 2000;

    public AnomalySettings Settings => new(_opt.OffHoursStart, _opt.OffHoursEnd, _opt.BruteForceThreshold,
        _opt.BruteForceWindowMinutes, _opt.RepeatedEventThreshold);

    // ============================================================ İçe aktarma
    public async Task<LogFileDto> ImportAsync(int caseId, Stream content, string fileName, string? formatHint,
        int? referenceYear, CancellationToken ct)
    {
        var @case = await db.Cases.FindAsync([caseId], ct) ?? throw new NotFoundException($"Vaka #{caseId} bulunamadı.");
        if (@case.Status == CaseStatus.Archived) throw new ConflictException("Arşivlenmiş vakaya log eklenemez.");

        var safeName = PathGuard.SanitizeFileName(fileName);
        var stored = await store.SaveAsync(content, StorageArea.Logs, caseId.ToString(), _opt.MaxUploadBytes, null, ct);

        try
        {
            // Binary format kontrolü (EVTX vb. doğrudan desteklenmez)
            var sig = FileSignatureDetector.Detect(stored.Header, PathGuard.GetExtension(safeName));
            if (sig.Category != "Text")
            {
                var hint = sig.TypeName.Contains("EVTX")
                    ? " Event Viewer → 'Save All Events As… → CSV' ya da PowerShell 'Get-WinEvent | Export-Csv' ile dışa aktarın."
                    : "";
                throw new UnsupportedFormatException($"Log dosyası metin tabanlı olmalı; tespit edilen format: {sig.TypeName}.{hint}");
            }

            var sw = Stopwatch.StartNew();
            var (parser, entries, totalLines) = await ParseFileAsync(stored.FullPath, formatHint,
                referenceYear ?? DateTime.UtcNow.Year, ct);
            if (parser is null || entries.Count == 0)
                throw new UnsupportedFormatException(
                    "Tanınan bir log formatı bulunamadı. Desteklenen: Linux syslog/auth.log, Windows Event CSV, Apache/Nginx access log, ISO-8601 zaman damgalı loglar.");

            LogAnomalyDetector.Analyze(entries, Settings);

            var logFile = new LogFile
            {
                CaseId = caseId,
                FileName = safeName,
                StoredFileName = stored.StoredName,
                Format = parser.Format,
                SizeBytes = stored.Size,
                Sha256 = stored.Sha256,
                TotalLines = totalLines,
                ParsedLines = entries.Count,
                FlaggedCount = entries.Count(e => e.Flags.Count > 0),
                ImportedAt = DateTime.UtcNow
            };
            db.LogFiles.Add(logFile);
            await db.SaveChangesAsync(ct);

            // Toplu ekleme: değişiklik izleme kapatılarak gruplar halinde
            db.ChangeTracker.AutoDetectChangesEnabled = false;
            try
            {
                foreach (var chunk in entries.Chunk(InsertBatchSize))
                {
                    db.LogEntries.AddRange(chunk.Select(e => ToEntity(e, logFile.Id, caseId)));
                    await db.SaveChangesAsync(ct);
                    db.ChangeTracker.Clear();
                }
            }
            finally
            {
                db.ChangeTracker.AutoDetectChangesEnabled = true;
            }

            logFile.ParseDurationMs = sw.Elapsed.TotalMilliseconds;
            db.LogFiles.Attach(logFile);
            db.Entry(logFile).Property(x => x.ParseDurationMs).IsModified = true;
            await db.SaveChangesAsync(ct);

            audit.Info("logs",
                $"Log içe aktarıldı: {safeName} [{parser.Format}] {entries.Count}/{totalLines} satır ayrıştırıldı, " +
                $"{logFile.FlaggedCount} işaretli olay ({sw.ElapsedMilliseconds} ms)", caseId);
            await notifier.StatsChangedAsync();
            return ToDto(logFile);
        }
        catch
        {
            store.Delete(StorageArea.Logs, caseId.ToString(), stored.StoredName);
            throw;
        }
    }

    /// <summary>
    /// Dosyayı StreamReader ile satır satır, asenkron okur. İlk 50 satır format tespiti için
    /// tamponlanır; sonra kalan satırlar akış halinde ayrıştırılır.
    /// </summary>
    internal static async Task<(ILogLineParser? parser, List<ParsedLogEntry> entries, int totalLines)> ParseFileAsync(
        string path, string? formatHint, int referenceYear, CancellationToken ct)
    {
        await using var fs = HashService.OpenForRead(path);
        using var reader = new StreamReader(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: 65536);

        var sample = new List<string>(50);
        string? line;
        while (sample.Count < 50 && (line = await reader.ReadLineAsync(ct)) is not null) sample.Add(line);

        var parser = LogFormatDetector.Detect(sample, referenceYear, formatHint);
        var entries = new List<ParsedLogEntry>();
        if (parser is null) return (null, entries, sample.Count);

        var lineNumber = 0;
        var isCsv = parser is WindowsEventCsvParser;
        var pending = new StringBuilder();
        var pendingStart = 0;

        void Consume(string raw)
        {
            lineNumber++;
            if (raw.Length > MaxLineLength) raw = raw[..MaxLineLength];
            if (isCsv)
            {
                // Çok satırlı CSV kaydını birleştir
                if (pending.Length == 0) pendingStart = lineNumber;
                else pending.Append(' ');
                pending.Append(raw);
                if (WindowsEventCsvParser.HasUnbalancedQuotes(pending.ToString()) && pending.Length < MaxLineLength) return;
                var record = pending.ToString();
                pending.Clear();
                if (parser.TryParse(record, pendingStart, out var csvEntry)) entries.Add(csvEntry);
                return;
            }
            if (raw.Length > 0 && parser.TryParse(raw, lineNumber, out var entry)) entries.Add(entry);
        }

        foreach (var s in sample) Consume(s);
        while ((line = await reader.ReadLineAsync(ct)) is not null)
        {
            Consume(line);
            if (lineNumber % 5000 == 0) ct.ThrowIfCancellationRequested();
        }
        if (pending.Length > 0 && parser.TryParse(pending.ToString(), pendingStart, out var last)) entries.Add(last);

        return (parser, entries, lineNumber);
    }

    private static LogEntry ToEntity(ParsedLogEntry e, int logFileId, int caseId) => new()
    {
        LogFileId = logFileId,
        CaseId = caseId,
        LineNumber = e.LineNumber,
        Timestamp = e.Timestamp,
        EventType = e.EventType,
        EventCode = Trunc(e.EventCode, 32),
        Host = Trunc(e.Host, 128),
        Process = Trunc(e.Process, 128),
        SourceIp = Trunc(e.SourceIp, 64),
        UserName = Trunc(e.UserName, 128),
        Message = Trunc(e.Message, 2000) ?? "",
        Severity = e.Severity,
        Flags = e.Flags.Count == 0 ? "" : "," + string.Join(',', e.Flags.OrderBy(f => f)) + ","
    };

    private static string? Trunc(string? s, int max) => s is null ? null : s.Length <= max ? s : s[..max];

    // ============================================================ Sorgular
    public async Task<List<LogFileDto>> ListFilesAsync(int caseId, CancellationToken ct) =>
        (await db.LogFiles.AsNoTracking().Where(f => f.CaseId == caseId).OrderByDescending(f => f.ImportedAt).ToListAsync(ct))
        .Select(ToDto).ToList();

    public async Task<PagedResult<LogEntryDto>> QueryAsync(int caseId, LogQuery q, CancellationToken ct)
    {
        var query = Filter(db.LogEntries.AsNoTracking().Where(e => e.CaseId == caseId), q);
        var total = await query.CountAsync(ct);
        var pageSize = Math.Clamp(q.PageSize, 10, 500);
        var page = Math.Max(1, q.Page);
        var items = await query.OrderBy(e => e.Timestamp).ThenBy(e => e.Id)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        return new PagedResult<LogEntryDto>(items.Select(ToDto).ToList(), page, pageSize, total);
    }

    internal static IQueryable<LogEntry> Filter(IQueryable<LogEntry> query, LogQuery q)
    {
        if (q.LogFileId.HasValue) query = query.Where(e => e.LogFileId == q.LogFileId);
        if (q.From.HasValue) query = query.Where(e => e.Timestamp >= q.From.Value.ToUniversalTime());
        if (q.To.HasValue) query = query.Where(e => e.Timestamp <= q.To.Value.ToUniversalTime());
        if (!string.IsNullOrWhiteSpace(q.EventType)) query = query.Where(e => e.EventType == q.EventType);
        if (!string.IsNullOrWhiteSpace(q.Ip)) query = query.Where(e => e.SourceIp != null && e.SourceIp.Contains(q.Ip.Trim()));
        if (!string.IsNullOrWhiteSpace(q.User)) query = query.Where(e => e.UserName != null && e.UserName.Contains(q.User.Trim()));
        if (!string.IsNullOrWhiteSpace(q.Severity)) query = query.Where(e => e.Severity == q.Severity);
        if (!string.IsNullOrWhiteSpace(q.Flag))
        {
            var token = "," + q.Flag.Trim().ToUpperInvariant() + ",";
            query = query.Where(e => e.Flags.Contains(token));
        }
        if (q.FlaggedOnly) query = query.Where(e => e.Flags != "");
        if (!string.IsNullOrWhiteSpace(q.Search))
        {
            var term = q.Search.Trim();
            query = query.Where(e => e.Message.Contains(term) || (e.Host != null && e.Host.Contains(term)) || (e.EventCode != null && e.EventCode == term));
        }
        return query;
    }

    public async Task<LogStatsDto> StatsAsync(int caseId, int? logFileId, CancellationToken ct)
    {
        var q = db.LogEntries.AsNoTracking().Where(e => e.CaseId == caseId);
        if (logFileId.HasValue) q = q.Where(e => e.LogFileId == logFileId);

        // Yalnızca gereken sütunlar projeksiyonla çekilir
        var rows = await q.Select(e => new { e.Timestamp, e.EventType, e.SourceIp, e.UserName, e.Severity, e.Flags }).ToListAsync(ct);
        var flagged = rows.Where(r => r.Flags != "").ToList();

        var byFlag = flagged.SelectMany(r => r.Flags.Split(',', StringSplitOptions.RemoveEmptyEntries))
            .GroupBy(f => f).Select(g => new CountItem(g.Key, g.Count())).OrderByDescending(c => c.Count).ToList();

        var byHour = Enumerable.Range(0, 24).Select(h => new HourBucket(h,
            rows.Count(r => r.Timestamp.Hour == h),
            flagged.Count(r => r.Timestamp.Hour == h),
            LogAnomalyDetector.IsOffHours(new DateTime(2000, 1, 1, h, 0, 0), _opt.OffHoursStart, _opt.OffHoursEnd))).ToList();

        var byDay = rows.GroupBy(r => r.Timestamp.Date).OrderBy(g => g.Key)
            .Select(g => new DayBucket(g.Key.ToString("yyyy-MM-dd"), g.Count(), g.Count(x => x.Flags != ""))).ToList();

        return new LogStatsDto(
            rows.Count,
            flagged.Count,
            rows.Count(r => r.EventType == EventTypes.AuthFailure),
            rows.Where(r => r.SourceIp != null).Select(r => r.SourceIp).Distinct().Count(),
            rows.Where(r => r.UserName != null).Select(r => r.UserName).Distinct().Count(),
            rows.Count > 0 ? rows.Min(r => r.Timestamp) : null,
            rows.Count > 0 ? rows.Max(r => r.Timestamp) : null,
            rows.GroupBy(r => r.EventType).Select(g => new CountItem(g.Key, g.Count())).OrderByDescending(c => c.Count).ToList(),
            byFlag,
            rows.GroupBy(r => r.Severity).Select(g => new CountItem(g.Key, g.Count())).OrderByDescending(c => LogFlags.Rank(c.Key)).ToList(),
            byHour,
            byDay,
            rows.Where(r => r.SourceIp != null).GroupBy(r => r.SourceIp!).Select(g => new CountItem(g.Key, g.Count()))
                .OrderByDescending(c => c.Count).Take(10).ToList(),
            rows.Where(r => r.UserName != null).GroupBy(r => r.UserName!).Select(g => new CountItem(g.Key, g.Count()))
                .OrderByDescending(c => c.Count).Take(10).ToList());
    }

    public async Task DeleteFileAsync(int logFileId, CancellationToken ct)
    {
        var f = await db.LogFiles.FindAsync([logFileId], ct) ?? throw new NotFoundException($"Log dosyası #{logFileId} bulunamadı.");
        await db.LogEntries.Where(e => e.LogFileId == logFileId).ExecuteDeleteAsync(ct);
        db.LogFiles.Remove(f);
        await db.SaveChangesAsync(ct);
        store.Delete(StorageArea.Logs, f.CaseId.ToString(), f.StoredFileName);
        audit.Warn("logs", $"Log dosyası silindi: {f.FileName}", f.CaseId);
        await notifier.StatsChangedAsync();
    }

    public static LogFileDto ToDto(LogFile f) => new(f.Id, f.CaseId, f.FileName, f.Format, f.SizeBytes, f.Sha256,
        f.TotalLines, f.ParsedLines, f.FlaggedCount, f.ImportedAt, f.ParseDurationMs);

    public static LogEntryDto ToDto(LogEntry e) => new(e.Id, e.LogFileId, e.LineNumber, e.Timestamp, e.EventType,
        e.EventCode, e.Host, e.Process, e.SourceIp, e.UserName, e.Message, e.Severity,
        e.Flags.Split(',', StringSplitOptions.RemoveEmptyEntries));
}
