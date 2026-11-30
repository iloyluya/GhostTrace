using System.Text;
using System.Threading.Channels;
using GhostTrace.Api.Data;
using GhostTrace.Api.Models;
using GhostTrace.Api.Realtime;
using GhostTrace.Api.Services.Storage;

namespace GhostTrace.Api.Services.Audit;

public sealed record AuditEntry(DateTime Timestamp, string Level, string Category, string Message, int? CaseId);

public interface IAuditService
{
    void Info(string category, string message, int? caseId = null);
    void Warn(string category, string message, int? caseId = null);
    void Error(string category, string message, int? caseId = null);
}

/// <summary>
/// İşlem günlüğü üreticisi. Çağıran thread asla I/O beklemez: kayıt sınırsız olmayan
/// bir Channel'a yazılır, <see cref="AuditWriterService"/> tüketir (producer/consumer).
/// </summary>
public sealed class AuditService(ILogger<AuditService> logger) : IAuditService
{
    private readonly Channel<AuditEntry> _channel = Channel.CreateBounded<AuditEntry>(new BoundedChannelOptions(10_000)
    {
        FullMode = BoundedChannelFullMode.DropOldest,
        SingleReader = true,
        SingleWriter = false
    });

    public ChannelReader<AuditEntry> Reader => _channel.Reader;

    public void Info(string category, string message, int? caseId = null) => Write("INFO", category, message, caseId);
    public void Warn(string category, string message, int? caseId = null) => Write("WARN", category, message, caseId);
    public void Error(string category, string message, int? caseId = null) => Write("ERROR", category, message, caseId);

    private void Write(string level, string category, string message, int? caseId)
    {
        var entry = new AuditEntry(DateTime.UtcNow, level, category, message, caseId);
        logger.Log(level switch { "ERROR" => LogLevel.Error, "WARN" => LogLevel.Warning, _ => LogLevel.Information },
            "[{Category}] {Message}", category, message);
        _channel.Writer.TryWrite(entry);
    }
}

/// <summary>
/// Tek tüketici arka plan servisi: günlükleri gruplar halinde
///  1) oplogs/operations-YYYYMMDD.log dosyasına asenkron ekler (append),
///  2) SQLite ActivityLog tablosuna yazar,
///  3) SignalR ile canlı terminale yayınlar.
/// </summary>
public sealed class AuditWriterService(
    AuditService audit,
    IServiceScopeFactory scopes,
    WorkspacePaths paths,
    IRealtimeNotifier notifier,
    ILogger<AuditWriterService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var batch = new List<AuditEntry>(64);
        try
        {
            while (await audit.Reader.WaitToReadAsync(stoppingToken))
            {
                batch.Clear();
                while (batch.Count < 64 && audit.Reader.TryRead(out var e)) batch.Add(e);
                await FlushAsync(batch, stoppingToken);
            }
        }
        catch (OperationCanceledException) { }

        // Kapanışta kuyrukta kalanları boşalt
        batch.Clear();
        while (audit.Reader.TryRead(out var rest)) batch.Add(rest);
        if (batch.Count > 0) await FlushAsync(batch, CancellationToken.None);
    }

    private async Task FlushAsync(List<AuditEntry> batch, CancellationToken ct)
    {
        try
        {
            // 1) Dosyaya ekle
            var file = paths.Resolve(StorageArea.OperationLogs, $"operations-{DateTime.UtcNow:yyyyMMdd}.log");
            var sb = new StringBuilder();
            foreach (var e in batch)
                sb.Append(e.Timestamp.ToString("yyyy-MM-ddTHH:mm:ss.fffZ")).Append(" [").Append(e.Level.PadRight(5))
                  .Append("] [").Append(e.Category).Append("] ")
                  .Append(e.CaseId is null ? "" : $"(case:{e.CaseId}) ")
                  .AppendLine(e.Message.ReplaceLineEndings(" "));
            await using (var fs = new FileStream(file, FileMode.Append, FileAccess.Write, FileShare.Read, 4096, FileOptions.Asynchronous))
            await using (var writer = new StreamWriter(fs, new UTF8Encoding(false)))
            {
                await writer.WriteAsync(sb.ToString().AsMemory(), ct);
            }

            // 2) Veritabanına yaz
            await using (var scope = scopes.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<GhostTraceDbContext>();
                var rows = batch.Select(e => new ActivityLog
                {
                    Timestamp = e.Timestamp, Level = e.Level, Category = e.Category, Message = e.Message, CaseId = e.CaseId
                }).ToList();
                db.Activity.AddRange(rows);
                await db.SaveChangesAsync(ct);

                // 3) Canlı yayın
                foreach (var r in rows)
                    await notifier.ActivityAsync(new { r.Id, r.Timestamp, r.Level, r.Category, r.Message, r.CaseId });
            }
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            logger.LogError(ex, "İşlem günlüğü yazılamadı ({Count} kayıt)", batch.Count);
        }
    }
}
