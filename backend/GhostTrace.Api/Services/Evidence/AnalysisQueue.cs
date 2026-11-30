using System.Threading.Channels;
using GhostTrace.Api.Options;
using GhostTrace.Api.Services.Audit;
using GhostTrace.Api.Services.Jobs;
using Microsoft.Extensions.Options;

namespace GhostTrace.Api.Services.Evidence;

/// <summary>
/// Analiz kuyruğu: sınırlı kapasiteli Channel. Kuyruk dolarsa üretici (yükleme isteği)
/// asenkron olarak bekler — geri basınç (back-pressure) sağlanır.
/// </summary>
public sealed class AnalysisQueue
{
    private readonly Channel<int> _channel = Channel.CreateBounded<int>(new BoundedChannelOptions(500)
    {
        FullMode = BoundedChannelFullMode.Wait,
        SingleReader = true
    });

    private int _pending;
    public int Pending => Volatile.Read(ref _pending);

    public async ValueTask EnqueueAsync(int evidenceId, CancellationToken ct = default)
    {
        await _channel.Writer.WriteAsync(evidenceId, ct);
        Interlocked.Increment(ref _pending);
    }

    public async IAsyncEnumerable<int> ReadAllAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        await foreach (var id in _channel.Reader.ReadAllAsync(ct))
        {
            Interlocked.Decrement(ref _pending);
            yield return id;
        }
    }
}

/// <summary>
/// Kuyruğu tüketen arka plan servisi. <see cref="Parallel.ForEachAsync{TSource}(IAsyncEnumerable{TSource}, ParallelOptions, Func{TSource, CancellationToken, ValueTask})"/>
/// ile en fazla <c>MaxParallelAnalyses</c> dosya aynı anda analiz edilir (kontrollü eşzamanlılık).
/// Her analiz kendi DI scope'unda (ayrı DbContext) çalışır ve JobRegistry üzerinden iptal edilebilir.
/// </summary>
public sealed class AnalysisWorker(
    AnalysisQueue queue,
    IServiceScopeFactory scopes,
    JobRegistry jobs,
    IAuditService audit,
    IOptions<GhostTraceOptions> options,
    ILogger<AnalysisWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var dop = Math.Clamp(options.Value.MaxParallelAnalyses, 1, Environment.ProcessorCount * 2);
        audit.Info("analysis", $"Analiz işçisi başlatıldı (paralellik derecesi: {dop}).");

        try
        {
            await Parallel.ForEachAsync(queue.ReadAllAsync(stoppingToken),
                new ParallelOptions { MaxDegreeOfParallelism = dop, CancellationToken = stoppingToken },
                async (evidenceId, ct) =>
                {
                    using var job = jobs.Register("analysis", $"evidence:{evidenceId}", linked: ct);
                    job.SetTotal(1);
                    try
                    {
                        await using var scope = scopes.CreateAsyncScope();
                        var service = scope.ServiceProvider.GetRequiredService<EvidenceService>();
                        var ok = await service.RunAnalysisAsync(evidenceId, job.Token);
                        job.Increment();
                        if (job.Token.IsCancellationRequested) job.MarkCancelled();
                        else if (ok) job.Complete($"Delil #{evidenceId} analizi tamamlandı.");
                        else job.Fail($"Delil #{evidenceId} analizi başarısız.");
                    }
                    catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                    {
                        // Yalnızca bu iş iptal edildi; diğer paralel analizler sürer
                        job.MarkCancelled();
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        // Tek bir dosyanın hatası tüm işçiyi düşürmemeli
                        logger.LogError(ex, "Analiz işi çöktü: {Id}", evidenceId);
                        job.Fail(ex.Message);
                    }
                });
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Uygulama kapanıyor
        }
    }
}
