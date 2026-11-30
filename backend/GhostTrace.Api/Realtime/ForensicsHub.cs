using Microsoft.AspNetCore.SignalR;

namespace GhostTrace.Api.Realtime;

/// <summary>
/// Gerçek zamanlı olay kanalı. Sunucu → istemci yayın yapılır:
///   activity, analysisProgress, evidenceUpdated, jobProgress, statsChanged
/// </summary>
public sealed class ForensicsHub : Hub
{
    public override async Task OnConnectedAsync()
    {
        await Clients.Caller.SendAsync("welcome", new { connectionId = Context.ConnectionId, serverTime = DateTime.UtcNow });
        await base.OnConnectedAsync();
    }
}

public interface IRealtimeNotifier
{
    Task ActivityAsync(object activity);
    Task AnalysisProgressAsync(int evidenceId, int caseId, string stage, double percent);
    Task EvidenceUpdatedAsync(int evidenceId, int caseId, string status, string integrity);
    Task JobProgressAsync(object job);
    Task StatsChangedAsync();
}

public sealed class RealtimeNotifier(IHubContext<ForensicsHub> hub, ILogger<RealtimeNotifier> logger) : IRealtimeNotifier
{
    public Task ActivityAsync(object activity) => Send("activity", activity);

    public Task AnalysisProgressAsync(int evidenceId, int caseId, string stage, double percent) =>
        Send("analysisProgress", new { evidenceId, caseId, stage, percent = Math.Round(percent, 1) });

    public Task EvidenceUpdatedAsync(int evidenceId, int caseId, string status, string integrity) =>
        Send("evidenceUpdated", new { evidenceId, caseId, status, integrity });

    public Task JobProgressAsync(object job) => Send("jobProgress", job);

    public Task StatsChangedAsync() => Send("statsChanged", new { at = DateTime.UtcNow });

    private async Task Send(string method, object payload)
    {
        try
        {
            await hub.Clients.All.SendAsync(method, payload);
        }
        catch (Exception ex)
        {
            // Gerçek zamanlı yayın hatası analiz akışını durdurmamalı
            logger.LogDebug(ex, "SignalR yayını başarısız: {Method}", method);
        }
    }
}
