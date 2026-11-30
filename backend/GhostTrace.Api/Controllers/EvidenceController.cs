using GhostTrace.Api.Dtos;
using GhostTrace.Api.Infrastructure;
using GhostTrace.Api.Services.Binary;
using GhostTrace.Api.Services.Evidence;
using GhostTrace.Api.Services.Jobs;
using Microsoft.AspNetCore.Mvc;

namespace GhostTrace.Api.Controllers;

[ApiController]
[Route("api")]
public sealed class EvidenceController(EvidenceService evidence) : ControllerBase
{
    /// <summary>Delil yükleme (multipart, stream tabanlı). lastModified: istemci dosyasının son değişiklik zamanı (ms, Unix).</summary>
    [HttpPost("cases/{caseId:int}/evidence")]
    [DisableRequestSizeLimit] // sınır SecureFileStore'da byte byte uygulanır
    [DisableFormValueModelBinding]
    public async Task<ActionResult<EvidenceDto>> Upload(int caseId, [FromQuery] long? lastModified, CancellationToken ct)
    {
        DateTime? lm = lastModified is > 0 and < 253402300799999
            ? DateTimeOffset.FromUnixTimeMilliseconds(lastModified.Value).UtcDateTime
            : null;
        var dto = await MultipartStreaming.ReadSingleFileAsync(Request,
            (stream, fileName) => evidence.UploadAsync(caseId, stream, fileName, lm, ct), ct);
        return CreatedAtAction(nameof(Get), new { id = dto.Id }, dto);
    }

    [HttpGet("evidence")]
    public Task<List<EvidenceDto>> List([FromQuery] int? caseId, CancellationToken ct) => evidence.ListAsync(caseId, ct);

    [HttpGet("evidence/{id:int}")]
    public Task<EvidenceDetailDto> Get(int id, CancellationToken ct) => evidence.GetDetailAsync(id, ct);

    [HttpPost("evidence/{id:int}/verify")]
    public Task<VerifyResultDto> Verify(int id, CancellationToken ct) => evidence.VerifyAsync(id, "manual", ct);

    [HttpPost("evidence/{id:int}/reanalyze")]
    public Task<EvidenceDto> Reanalyze(int id, CancellationToken ct) => evidence.ReanalyzeAsync(id, ct);

    [HttpPost("cases/{caseId:int}/evidence/verify-all")]
    public Task<JobSnapshot> VerifyAll(int caseId, CancellationToken ct) => evidence.StartCaseVerificationAsync(caseId, ct);

    [HttpDelete("evidence/{id:int}")]
    public async Task<IActionResult> Delete(int id, CancellationToken ct)
    {
        await evidence.DeleteAsync(id, ct);
        return NoContent();
    }

    // ---------------------------------------------------------- Binary File Inspector
    [HttpGet("evidence/{id:int}/hex")]
    public Task<HexPage> Hex(int id, [FromQuery] long offset = 0, [FromQuery] int length = 512, CancellationToken ct = default) =>
        evidence.ReadHexAsync(id, offset, length, ct);

    [HttpGet("evidence/{id:int}/strings")]
    public Task<List<ExtractedString>> Strings(int id, [FromQuery] int minLength = 4, [FromQuery] int max = 500, CancellationToken ct = default) =>
        evidence.StringsAsync(id, minLength, max, ct);

    [HttpGet("evidence/{id:int}/search")]
    public Task<List<SearchHit>> Search(int id, [FromQuery] string q, [FromQuery] string mode = "ascii", CancellationToken ct = default) =>
        evidence.SearchAsync(id, q, mode, ct);

    [HttpGet("evidence/{id:int}/histogram")]
    public Task<object> Histogram(int id, CancellationToken ct) => evidence.HistogramAsync(id, ct);

    /// <summary>
    /// Delil dosyasının ham kopyasını indirir. Content-Type her zaman application/octet-stream
    /// ve Content-Disposition: attachment — tarayıcının içeriği yorumlaması/çalıştırması engellenir.
    /// </summary>
    [HttpGet("evidence/{id:int}/download")]
    public async Task<IActionResult> Download(int id, CancellationToken ct)
    {
        var path = await evidence.GetPhysicalPathAsync(id, ct);
        var detail = await evidence.GetDetailAsync(id, ct);
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return PhysicalFile(path, "application/octet-stream", detail.Evidence.OriginalFileName + ".evidence", enableRangeProcessing: true);
    }
}
