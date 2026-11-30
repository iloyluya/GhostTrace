using GhostTrace.Api.Models;
using GhostTrace.Api.Services.Binary;

namespace GhostTrace.Api.Dtos;

// ------------------------------------------------------------------ Cases
public sealed record CaseSummaryDto(
    int Id, string CaseNumber, string Title, string Description, CaseStatus Status, CasePriority Priority,
    string Investigator, string[] Tags, DateTime CreatedAt, DateTime UpdatedAt, DateTime? ArchivedAt, bool IsDemo,
    int EvidenceCount, int LogFileCount, int NoteCount, int AnomalyCount);

public sealed record CaseNoteDto(int Id, string Author, string Content, DateTime CreatedAt);

public sealed record CaseDetailDto(
    CaseSummaryDto Case,
    IReadOnlyList<CaseNoteDto> Notes,
    IReadOnlyList<EvidenceDto> Evidence,
    IReadOnlyList<LogFileDto> LogFiles,
    IReadOnlyList<ReportDto> Reports);

public sealed class CaseUpsertRequest
{
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public CaseStatus? Status { get; set; }
    public CasePriority? Priority { get; set; }
    public string Investigator { get; set; } = "";
    public string[]? Tags { get; set; }
}

public sealed class NoteRequest
{
    public string Author { get; set; } = "";
    public string Content { get; set; } = "";
}

// ------------------------------------------------------------------ Evidence
public sealed record EvidenceDto(
    int Id, int CaseId, string OriginalFileName, string ClaimedExtension, long SizeBytes,
    string AcquisitionSha256, string AcquisitionMd5, string? VerificationSha256,
    string? DetectedType, string? DetectedMime, string? DetectedCategory, bool SignatureRecognized,
    bool ExtensionMismatch, bool PotentiallyDangerous, string? MagicBytesHex,
    double? Entropy, int? PrintableStringCount,
    DateTime AcquiredAt, DateTime? ClientLastModified, DateTime? FsCreatedUtc, DateTime? FsModifiedUtc,
    DateTime? FsAccessedUtc, DateTime? EmbeddedTimestamp, string? EmbeddedTimestampSource,
    AnalysisStatus Status, string? AnalysisError, double? AnalysisDurationMs, DateTime? AnalyzedAt,
    IntegrityStatus Integrity, DateTime? LastVerifiedAt)
{
    public static EvidenceDto From(EvidenceItem e) => new(
        e.Id, e.CaseId, e.OriginalFileName, e.ClaimedExtension, e.SizeBytes,
        e.AcquisitionSha256, e.AcquisitionMd5, e.VerificationSha256,
        e.DetectedType, e.DetectedMime, e.DetectedCategory, e.SignatureRecognized,
        e.ExtensionMismatch, e.PotentiallyDangerous, e.MagicBytesHex,
        e.Entropy, e.PrintableStringCount,
        e.AcquiredAt, e.ClientLastModified, e.FsCreatedUtc, e.FsModifiedUtc, e.FsAccessedUtc,
        e.EmbeddedTimestamp, e.EmbeddedTimestampSource,
        e.Status, e.AnalysisError, e.AnalysisDurationMs, e.AnalyzedAt, e.Integrity, e.LastVerifiedAt);
}

public sealed record IntegrityCheckDto(int Id, DateTime CheckedAt, string ExpectedSha256, string? ActualSha256,
    bool Match, double DurationMs, string Trigger);

public sealed record EvidenceDetailDto(
    EvidenceDto Evidence, string CaseNumber, FileStructure? Structure,
    IReadOnlyList<IntegrityCheckDto> IntegrityChecks, string SignatureExplanation);

public sealed record VerifyResultDto(int EvidenceId, IntegrityStatus Integrity, string ExpectedSha256,
    string? ActualSha256, bool Match, double DurationMs);

// ------------------------------------------------------------------ Logs
public sealed record LogFileDto(int Id, int CaseId, string FileName, string Format, long SizeBytes, string Sha256,
    int TotalLines, int ParsedLines, int FlaggedCount, DateTime ImportedAt, double ParseDurationMs);

public sealed record LogEntryDto(long Id, int LogFileId, int LineNumber, DateTime Timestamp, string EventType,
    string? EventCode, string? Host, string? Process, string? SourceIp, string? UserName, string Message,
    string Severity, string[] Flags);

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount);

public sealed class LogQuery
{
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }
    public string? EventType { get; set; }
    public string? Ip { get; set; }
    public string? User { get; set; }
    public string? Flag { get; set; }
    public string? Severity { get; set; }
    public string? Search { get; set; }
    public bool FlaggedOnly { get; set; }
    public int? LogFileId { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 100;
}

public sealed record CountItem(string Key, int Count);

public sealed record HourBucket(int Hour, int Count, int Flagged, bool OffHours);

public sealed record DayBucket(string Day, int Count, int Flagged);

public sealed record LogStatsDto(int Total, int Flagged, int FailedLogins, int UniqueIps, int UniqueUsers,
    DateTime? FirstEvent, DateTime? LastEvent,
    IReadOnlyList<CountItem> ByType, IReadOnlyList<CountItem> ByFlag, IReadOnlyList<CountItem> BySeverity,
    IReadOnlyList<HourBucket> ByHour, IReadOnlyList<DayBucket> ByDay,
    IReadOnlyList<CountItem> TopIps, IReadOnlyList<CountItem> TopUsers);

// ------------------------------------------------------------------ Reports
public sealed record ReportDto(int Id, int CaseId, string FileName, string Sha256, long SizeBytes, int PageCount, DateTime CreatedAt);

public sealed class ReportRequest
{
    public bool IncludeTimeline { get; set; } = true;
    public bool IncludeLogs { get; set; } = true;
    public bool IncludeNotes { get; set; } = true;
    public bool IncludeIntegrity { get; set; } = true;
    public string? PreparedBy { get; set; }
}

// ------------------------------------------------------------------ Findings
public sealed record FindingDto(string Severity, string Category, string Title, string Detail,
    string? RelatedIp = null, string? RelatedUser = null, int? EvidenceId = null);

// ------------------------------------------------------------------ Activity
public sealed record ActivityDto(long Id, DateTime Timestamp, string Level, string Category, string Message, int? CaseId);
