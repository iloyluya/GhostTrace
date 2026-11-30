using System.Collections.Concurrent;
using GhostTrace.Api.Realtime;

namespace GhostTrace.Api.Services.Jobs;

public enum JobState { Running, Completed, Failed, Cancelled }

public sealed record JobSnapshot(
    string Id, string Kind, string Description, int? CaseId, JobState State,
    int Processed, int Total, double Percent, string? Message, DateTime StartedAt, DateTime? FinishedAt);

/// <summary>
/// Uzun süren bir işin tutamacı. Her iş kendi <see cref="CancellationTokenSource"/>'una sahiptir;
/// bu kaynak uygulama kapanış token'ına bağlıdır (linked token).
/// </summary>
public sealed class JobHandle : IDisposable
{
    private readonly JobRegistry _registry;
    private readonly CancellationTokenSource _cts;
    private long _lastPush;

    internal JobHandle(JobRegistry registry, string id, string kind, string description, int? caseId,
        CancellationToken linked, CancellationToken appStopping)
    {
        _registry = registry;
        _cts = CancellationTokenSource.CreateLinkedTokenSource(linked, appStopping);
        Id = id; Kind = kind; Description = description; CaseId = caseId;
        StartedAt = DateTime.UtcNow;
    }

    public string Id { get; }
    public string Kind { get; }
    public string Description { get; }
    public int? CaseId { get; }
    public DateTime StartedAt { get; }
    public DateTime? FinishedAt { get; private set; }
    public JobState State { get; private set; } = JobState.Running;
    public CancellationToken Token => _cts.Token;

    private int _processed;
    private int _total;
    public int Processed => Volatile.Read(ref _processed);
    public int Total => Volatile.Read(ref _total);
    public string? Message { get; private set; }

    public void SetTotal(int total) { Volatile.Write(ref _total, total); Push(force: true); }

    /// <summary>Thread-safe ilerleme artırımı (paralel işçilerden çağrılır).</summary>
    public void Increment(string? message = null)
    {
        Interlocked.Increment(ref _processed);
        if (message is not null) Message = message;
        Push(force: false);
    }

    public void Cancel() { if (!_cts.IsCancellationRequested) _cts.Cancel(); }

    public void Complete(string? message = null) => Finish(JobState.Completed, message);
    public void Fail(string message) => Finish(JobState.Failed, message);
    public void MarkCancelled() => Finish(JobState.Cancelled, "İş kullanıcı tarafından iptal edildi.");

    private void Finish(JobState state, string? message)
    {
        if (State != JobState.Running) return;
        State = state;
        Message = message ?? Message;
        FinishedAt = DateTime.UtcNow;
        Push(force: true);
    }

    private void Push(bool force)
    {
        // SignalR mesajlarını ~150 ms ile sınırla
        var now = Environment.TickCount64;
        var last = Interlocked.Read(ref _lastPush);
        if (!force && now - last < 150 && Processed < Total) return;
        Interlocked.Exchange(ref _lastPush, now);
        _ = _registry.Notifier.JobProgressAsync(Snapshot());
    }

    public JobSnapshot Snapshot()
    {
        var total = Total;
        var processed = Processed;
        var pct = total == 0 ? (State == JobState.Completed ? 100 : 0) : Math.Round(processed * 100.0 / total, 1);
        return new JobSnapshot(Id, Kind, Description, CaseId, State, processed, total, pct, Message, StartedAt, FinishedAt);
    }

    public void Dispose()
    {
        _cts.Dispose();
        _registry.Retire(this);
    }
}

/// <summary>Çalışan işlerin merkezi kaydı (iptal + durum sorgulama).</summary>
public sealed class JobRegistry(IRealtimeNotifier notifier, IHostApplicationLifetime lifetime)
{
    private readonly ConcurrentDictionary<string, JobHandle> _running = new();
    private readonly ConcurrentQueue<JobSnapshot> _history = new();

    internal IRealtimeNotifier Notifier => notifier;

    public JobHandle Register(string kind, string description, int? caseId = null, CancellationToken linked = default)
    {
        var id = $"{kind}-{Guid.NewGuid().ToString("N")[..8]}";
        var handle = new JobHandle(this, id, kind, description, caseId, linked, lifetime.ApplicationStopping);
        _running[id] = handle;
        return handle;
    }

    public bool TryCancel(string id)
    {
        if (!_running.TryGetValue(id, out var h)) return false;
        h.Cancel();
        return true;
    }

    /// <summary>Belirli bir türdeki ve açıklamadaki işleri iptal eder (ör. silinen delilin analizi).</summary>
    public void CancelWhere(Func<JobHandle, bool> predicate)
    {
        foreach (var h in _running.Values.Where(predicate)) h.Cancel();
    }

    public IReadOnlyList<JobSnapshot> List() =>
        _running.Values.Select(h => h.Snapshot())
            .Concat(_history.Reverse())
            .OrderByDescending(s => s.StartedAt)
            .Take(50)
            .ToList();

    internal void Retire(JobHandle h)
    {
        _running.TryRemove(h.Id, out _);
        _history.Enqueue(h.Snapshot());
        while (_history.Count > 40 && _history.TryDequeue(out _)) { }
    }
}
