using GhostTrace.Api.Dtos;
using GhostTrace.Api.Infrastructure;
using GhostTrace.Api.Services.Logs;
using Microsoft.AspNetCore.Mvc;

namespace GhostTrace.Api.Controllers;

[ApiController]
[Route("api")]
public sealed class LogsController(LogService logs) : ControllerBase
{
    /// <summary>Log yükleme. format: auto | linux | windows | apache | generic. year: yıl içermeyen syslog için referans yıl.</summary>
    [HttpPost("cases/{caseId:int}/logs")]
    [DisableRequestSizeLimit]
    [DisableFormValueModelBinding]
    public async Task<ActionResult<LogFileDto>> Upload(int caseId, [FromQuery] string? format, [FromQuery] int? year, CancellationToken ct)
    {
        if (year is < 1990 or > 2100) throw new ValidationException("Referans yıl 1990-2100 arasında olmalı.");
        var dto = await MultipartStreaming.ReadSingleFileAsync(Request,
            (stream, name) => logs.ImportAsync(caseId, stream, name, format, year, ct), ct);
        return Ok(dto);
    }

    [HttpGet("cases/{caseId:int}/logs")]
    public Task<List<LogFileDto>> Files(int caseId, CancellationToken ct) => logs.ListFilesAsync(caseId, ct);

    [HttpGet("cases/{caseId:int}/logs/entries")]
    public Task<PagedResult<LogEntryDto>> Entries(int caseId, [FromQuery] LogQuery query, CancellationToken ct) =>
        logs.QueryAsync(caseId, query, ct);

    [HttpGet("cases/{caseId:int}/logs/stats")]
    public Task<LogStatsDto> Stats(int caseId, [FromQuery] int? logFileId, CancellationToken ct) =>
        logs.StatsAsync(caseId, logFileId, ct);

    [HttpDelete("logs/{logFileId:int}")]
    public async Task<IActionResult> Delete(int logFileId, CancellationToken ct)
    {
        await logs.DeleteFileAsync(logFileId, ct);
        return NoContent();
    }

    [HttpGet("logs/meta")]
    public object Meta() => new
    {
        formats = new[] { "auto", "linux", "windows", "apache", "generic" },
        eventTypes = typeof(EventTypes).GetFields().Where(f => f.IsLiteral).Select(f => (string)f.GetRawConstantValue()!).ToArray(),
        flags = LogFlags.All,
        settings = logs.Settings
    };
}
