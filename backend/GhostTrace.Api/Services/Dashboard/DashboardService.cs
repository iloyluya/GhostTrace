using GhostTrace.Api.Data;
using GhostTrace.Api.Dtos;
using GhostTrace.Api.Models;
using GhostTrace.Api.Services.Cases;
using GhostTrace.Api.Services.Evidence;
using GhostTrace.Api.Services.Jobs;
using Microsoft.EntityFrameworkCore;

namespace GhostTrace.Api.Services.Dashboard;

public sealed record DashboardTotals(
    int TotalCases, int ActiveCases, int ArchivedCases, int DemoCases,
    int EvidenceCount, int AnalyzedFiles, int VerifiedEvidence, int TamperedEvidence, int PendingAnalyses,
    int Anomalies, int LogEntries, int LogFiles, int Reports, long BytesAnalyzed);

public sealed record DashboardDto(
    DashboardTotals Totals,
    IReadOnlyList<CaseSummaryDto> RecentCases,
    IReadOnlyList<ActivityDto> Activity,
    IReadOnlyList<CountItem> AnomaliesByType,
    IReadOnlyList<CountItem> EvidenceByCategory,
    IReadOnlyList<CountItem> CasesByStatus,
    IReadOnlyList<DayBucket> EventsByDay,
    IReadOnlyList<CountItem> SeverityBreakdown,
    int RunningJobs);

public sealed class DashboardService(GhostTraceDbContext db, CaseService cases, AnalysisQueue queue, JobRegistry jobs)
{
    public async Task<DashboardDto> GetAsync(CancellationToken ct)
    {
        var caseRows = await db.Cases.AsNoTracking().Select(c => new { c.Status, c.IsDemo }).ToListAsync(ct);
        var ev = await db.Evidence.AsNoTracking()
            .Select(e => new { e.Status, e.Integrity, e.DetectedCategory, e.SizeBytes, e.ExtensionMismatch }).ToListAsync(ct);
        var logRows = await db.LogEntries.AsNoTracking().Select(l => new { l.Timestamp, l.Flags, l.Severity }).ToListAsync(ct);
        var flaggedLogs = logRows.Where(l => l.Flags != "").ToList();

        var anomaliesByType = flaggedLogs
            .SelectMany(l => l.Flags.Split(',', StringSplitOptions.RemoveEmptyEntries))
            .GroupBy(f => f).Select(g => new CountItem(g.Key, g.Count()))
            .ToList();
        var mismatches = ev.Count(e => e.ExtensionMismatch);
        var tampered = ev.Count(e => e.Integrity == IntegrityStatus.Tampered);
        if (mismatches > 0) anomaliesByType.Add(new CountItem("EXT_MISMATCH", mismatches));
        if (tampered > 0) anomaliesByType.Add(new CountItem("TAMPERED", tampered));
        anomaliesByType = anomaliesByType.OrderByDescending(c => c.Count).ToList();

        var totals = new DashboardTotals(
            caseRows.Count,
            caseRows.Count(c => c.Status is CaseStatus.Open or CaseStatus.InProgress),
            caseRows.Count(c => c.Status == CaseStatus.Archived),
            caseRows.Count(c => c.IsDemo),
            ev.Count,
            ev.Count(e => e.Status == AnalysisStatus.Completed),
            ev.Count(e => e.Integrity == IntegrityStatus.Verified),
            ev.Count(e => e.Integrity is IntegrityStatus.Tampered or IntegrityStatus.Missing),
            ev.Count(e => e.Status is AnalysisStatus.Pending or AnalysisStatus.Analyzing),
            flaggedLogs.Count + ev.Count(e => e.ExtensionMismatch || e.Integrity == IntegrityStatus.Tampered),
            logRows.Count,
            await db.LogFiles.CountAsync(ct),
            await db.Reports.CountAsync(ct),
            ev.Where(e => e.Status == AnalysisStatus.Completed).Sum(e => e.SizeBytes));

        var recent = (await cases.ListAsync(null, null, includeArchived: false, ct)).Take(6).ToList();
        var activity = await db.Activity.AsNoTracking().OrderByDescending(a => a.Id).Take(25)
            .Select(a => new ActivityDto(a.Id, a.Timestamp, a.Level, a.Category, a.Message, a.CaseId)).ToListAsync(ct);

        var byDay = logRows.GroupBy(l => l.Timestamp.Date).OrderBy(g => g.Key).TakeLast(21)
            .Select(g => new DayBucket(g.Key.ToString("yyyy-MM-dd"), g.Count(), g.Count(x => x.Flags != ""))).ToList();

        return new DashboardDto(
            totals,
            recent,
            activity,
            anomaliesByType,
            ev.GroupBy(e => e.DetectedCategory ?? "Unknown").Select(g => new CountItem(g.Key, g.Count())).OrderByDescending(c => c.Count).ToList(),
            caseRows.GroupBy(c => c.Status.ToString()).Select(g => new CountItem(g.Key, g.Count())).ToList(),
            byDay,
            flaggedLogs.GroupBy(l => l.Severity).Select(g => new CountItem(g.Key, g.Count())).ToList(),
            jobs.List().Count(j => j.State == JobState.Running) + queue.Pending);
    }
}
