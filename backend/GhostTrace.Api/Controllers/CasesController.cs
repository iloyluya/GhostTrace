using GhostTrace.Api.Dtos;
using GhostTrace.Api.Services.Cases;
using GhostTrace.Api.Services.Findings;
using Microsoft.AspNetCore.Mvc;

namespace GhostTrace.Api.Controllers;

[ApiController]
[Route("api/cases")]
public sealed class CasesController(CaseService cases, FindingsService findings) : ControllerBase
{
    [HttpGet]
    public Task<List<CaseSummaryDto>> List([FromQuery] string? status, [FromQuery] string? search,
        [FromQuery] bool includeArchived = false, CancellationToken ct = default) =>
        cases.ListAsync(status, search, includeArchived, ct);

    [HttpGet("{id:int}")]
    public Task<CaseDetailDto> Get(int id, CancellationToken ct) => cases.GetDetailAsync(id, ct);

    [HttpPost]
    public async Task<ActionResult<CaseSummaryDto>> Create([FromBody] CaseUpsertRequest req, CancellationToken ct)
    {
        var created = await cases.CreateAsync(req, isDemo: false, ct);
        return CreatedAtAction(nameof(Get), new { id = created.Id }, created);
    }

    [HttpPut("{id:int}")]
    public Task<CaseSummaryDto> Update(int id, [FromBody] CaseUpsertRequest req, CancellationToken ct) =>
        cases.UpdateAsync(id, req, ct);

    [HttpPost("{id:int}/archive")]
    public Task<CaseSummaryDto> Archive(int id, CancellationToken ct) => cases.ArchiveAsync(id, ct);

    [HttpPost("{id:int}/restore")]
    public Task<CaseSummaryDto> Restore(int id, CancellationToken ct) => cases.RestoreAsync(id, ct);

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id, CancellationToken ct)
    {
        await cases.DeleteAsync(id, ct);
        return NoContent();
    }

    [HttpPost("{id:int}/notes")]
    public Task<CaseNoteDto> AddNote(int id, [FromBody] NoteRequest req, CancellationToken ct) => cases.AddNoteAsync(id, req, ct);

    [HttpDelete("{id:int}/notes/{noteId:int}")]
    public async Task<IActionResult> DeleteNote(int id, int noteId, CancellationToken ct)
    {
        await cases.DeleteNoteAsync(id, noteId, ct);
        return NoContent();
    }

    [HttpGet("{id:int}/findings")]
    public Task<List<FindingDto>> Findings(int id, CancellationToken ct) => findings.GetAsync(id, ct);
}
