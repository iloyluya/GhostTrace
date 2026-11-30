using System.Diagnostics;
using GhostTrace.Api.Data;
using GhostTrace.Api.Dtos;
using GhostTrace.Api.Infrastructure;
using GhostTrace.Api.Models;
using GhostTrace.Api.Options;
using GhostTrace.Api.Services.Binary;
using GhostTrace.Api.Services.Challenges;
using GhostTrace.Api.Services.Dashboard;
using GhostTrace.Api.Services.Jobs;
using GhostTrace.Api.Services.Reports;
using GhostTrace.Api.Services.Storage;
using GhostTrace.Api.Services.Timeline;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace GhostTrace.Api.Controllers;

[ApiController]
[Route("api/dashboard")]
public sealed class DashboardController(DashboardService dashboard) : ControllerBase
{
    [HttpGet]
    public Task<DashboardDto> Get(CancellationToken ct) => dashboard.GetAsync(ct);
}

[ApiController]
[Route("api/cases/{caseId:int}/timeline")]
public sealed class TimelineController(TimelineService timeline) : ControllerBase
{
    [HttpGet]
    public Task<TimelineResult> Get(int caseId, [FromQuery] TimelineQuery query, CancellationToken ct) =>
        timeline.BuildAsync(caseId, query, ct);

    [HttpGet("related")]
    public Task<IReadOnlyList<RelatedEvent>> Related(int caseId, [FromQuery] string eventId, [FromQuery] int windowMinutes = 30,
        CancellationToken ct = default) =>
        timeline.RelatedAsync(caseId, eventId, windowMinutes, ct);
}

[ApiController]
[Route("api")]
public sealed class ReportsController(ReportService reports) : ControllerBase
{
    [HttpPost("cases/{caseId:int}/reports")]
    public Task<ReportDto> Generate(int caseId, [FromBody] ReportRequest? req, CancellationToken ct) =>
        reports.GenerateAsync(caseId, req ?? new ReportRequest(), ct);

    [HttpGet("reports")]
    public Task<List<ReportDto>> List([FromQuery] int? caseId, CancellationToken ct) => reports.ListAsync(caseId, ct);

    [HttpGet("reports/{id:int}/download")]
    public async Task<IActionResult> Download(int id, [FromQuery] bool inline = false, CancellationToken ct = default)
    {
        var (path, name) = await reports.GetFileAsync(id, ct);
        if (inline)
        {
            Response.Headers.ContentDisposition = $"inline; filename=\"{name}\"";
            return PhysicalFile(path, "application/pdf");
        }
        return PhysicalFile(path, "application/pdf", name);
    }

    [HttpDelete("reports/{id:int}")]
    public async Task<IActionResult> Delete(int id, CancellationToken ct)
    {
        await reports.DeleteAsync(id, ct);
        return NoContent();
    }
}

[ApiController]
[Route("api/challenges")]
public sealed class ChallengesController(ChallengeService challenges) : ControllerBase
{
    public sealed record AnswerRequest(string Answer);

    [HttpGet]
    public Task<ChallengeOverviewDto> List(CancellationToken ct) => challenges.OverviewAsync(ct);

    [HttpGet("{id}")]
    public Task<ChallengeDetailDto> Get(string id, CancellationToken ct) => challenges.GetAsync(id, ct);

    [HttpPost("{id}/tasks/{taskId}/answer")]
    public Task<SubmitResultDto> Answer(string id, string taskId, [FromBody] AnswerRequest req, CancellationToken ct) =>
        challenges.SubmitAsync(id, taskId, req.Answer, ct);

    [HttpPost("{id}/tasks/{taskId}/hint")]
    public async Task<object> Hint(string id, string taskId, CancellationToken ct) =>
        new { hint = await challenges.UseHintAsync(id, taskId, ct) };

    [HttpPost("{id}/load")]
    public Task<CaseSummaryDto> Load(string id, CancellationToken ct) =>
        challenges.LoadIntoCaseAsync(id, CaseStatus.InProgress, ct);

    [HttpPost("{id}/reset")]
    public async Task<IActionResult> Reset(string id, CancellationToken ct)
    {
        await challenges.ResetAsync(id, ct);
        return NoContent();
    }

    [HttpGet("{id}/files/{fileName}")]
    public async Task<IActionResult> Download(string id, string fileName, CancellationToken ct)
    {
        var path = await challenges.GetSampleFilePathAsync(id, fileName, ct);
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return PhysicalFile(path, "application/octet-stream", fileName);
    }
}

[ApiController]
[Route("api")]
public sealed class SystemController(
    GhostTraceDbContext db,
    JobRegistry jobs,
    WorkspacePaths paths,
    IOptions<GhostTraceOptions> options) : ControllerBase
{
    private static readonly DateTime StartedAt = DateTime.UtcNow;

    [HttpGet("activity")]
    public async Task<List<ActivityDto>> Activity([FromQuery] int take = 200, [FromQuery] string? category = null,
        [FromQuery] string? level = null, [FromQuery] int? caseId = null, CancellationToken ct = default)
    {
        var q = db.Activity.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(category)) q = q.Where(a => a.Category == category);
        if (!string.IsNullOrWhiteSpace(level)) q = q.Where(a => a.Level == level.ToUpper());
        if (caseId.HasValue) q = q.Where(a => a.CaseId == caseId);
        return await q.OrderByDescending(a => a.Id).Take(Math.Clamp(take, 1, 1000))
            .Select(a => new ActivityDto(a.Id, a.Timestamp, a.Level, a.Category, a.Message, a.CaseId)).ToListAsync(ct);
    }

    [HttpGet("jobs")]
    public IReadOnlyList<JobSnapshot> Jobs() => jobs.List();

    [HttpDelete("jobs/{id}")]
    public IActionResult CancelJob(string id)
    {
        if (!jobs.TryCancel(id)) throw new NotFoundException($"Çalışan iş bulunamadı: {id}");
        return Accepted(new { id, message = "İptal isteği gönderildi (CancellationToken tetiklendi)." });
    }

    [HttpGet("system/info")]
    public object Info()
    {
        var o = options.Value;
        var proc = Process.GetCurrentProcess();
        long workspaceBytes = 0;
        try
        {
            workspaceBytes = Directory.EnumerateFiles(paths.Root, "*", SearchOption.AllDirectories)
                .Sum(f => new FileInfo(f).Length);
        }
        catch (IOException) { }

        return new
        {
            version = typeof(SystemController).Assembly.GetName().Version?.ToString(),
            runtime = System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription,
            os = System.Runtime.InteropServices.RuntimeInformation.OSDescription,
            processors = Environment.ProcessorCount,
            startedAt = StartedAt,
            workingSetMb = Math.Round(proc.WorkingSet64 / 1024.0 / 1024.0, 1),
            threads = proc.Threads.Count,
            workspace = new { root = paths.Root, sizeBytes = workspaceBytes },
            limits = new
            {
                o.MaxUploadBytes, o.MaxParallelAnalyses, o.HexPageMaxBytes,
                o.OffHoursStart, o.OffHoursEnd, o.BruteForceThreshold, o.BruteForceWindowMinutes, o.RepeatedEventThreshold
            },
            signatures = FileSignatureDetector.Signatures.Select(s => new { s.Name, s.Category, magic = Convert.ToHexString(s.Magic), s.Offset, s.Extensions })
        };
    }
}
