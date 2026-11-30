namespace GhostTrace.Api.Models;

public enum CaseStatus { Open, InProgress, Closed, Archived }

public enum CasePriority { Low, Medium, High, Critical }

public enum AnalysisStatus { Pending, Analyzing, Completed, Failed, Cancelled }

public enum IntegrityStatus { Unverified, Verified, Tampered, Missing }

/// <summary>Soruşturma dosyası (vaka).</summary>
public class InvestigationCase
{
    public int Id { get; set; }
    public string CaseNumber { get; set; } = "";
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public CaseStatus Status { get; set; } = CaseStatus.Open;
    public CasePriority Priority { get; set; } = CasePriority.Medium;
    public string Investigator { get; set; } = "";
    public string Tags { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public DateTime? ArchivedAt { get; set; }
    /// <summary>Örnek (demo) veriyle oluşturulmuş vakaları açıkça işaretler.</summary>
    public bool IsDemo { get; set; }
    /// <summary>Arşivlenmeden önceki durum (geri yüklemede kullanılır).</summary>
    public CaseStatus? StatusBeforeArchive { get; set; }

    public List<EvidenceItem> Evidence { get; set; } = [];
    public List<CaseNote> Notes { get; set; } = [];
    public List<LogFile> LogFiles { get; set; } = [];
    public List<GeneratedReport> Reports { get; set; } = [];
}

public class CaseNote
{
    public int Id { get; set; }
    public int CaseId { get; set; }
    public InvestigationCase? Case { get; set; }
    public string Author { get; set; } = "";
    public string Content { get; set; } = "";
    public DateTime CreatedAt { get; set; }
}

/// <summary>Dijital delil. Fiziksel dosya izole çalışma klasöründe salt-okunur olarak saklanır.</summary>
public class EvidenceItem
{
    public int Id { get; set; }
    public int CaseId { get; set; }
    public InvestigationCase? Case { get; set; }

    public string OriginalFileName { get; set; } = "";
    /// <summary>Diskteki rastgele isim (GUID.bin). Orijinal uzantı asla kullanılmaz.</summary>
    public string StoredFileName { get; set; } = "";
    public string ClaimedExtension { get; set; } = "";
    public long SizeBytes { get; set; }

    // Hash değerleri
    public string AcquisitionSha256 { get; set; } = "";
    public string AcquisitionMd5 { get; set; } = "";
    public string? VerificationSha256 { get; set; }

    // İmza analizi
    public string? DetectedType { get; set; }
    public string? DetectedMime { get; set; }
    public string? DetectedCategory { get; set; }
    public bool SignatureRecognized { get; set; }
    public bool ExtensionMismatch { get; set; }
    public bool PotentiallyDangerous { get; set; }
    public string? MagicBytesHex { get; set; }

    // İçerik analizi
    public double? Entropy { get; set; }
    public int? PrintableStringCount { get; set; }
    public string? StructureJson { get; set; }

    // Zaman damgaları
    public DateTime AcquiredAt { get; set; }
    public DateTime? ClientLastModified { get; set; }
    public DateTime? FsCreatedUtc { get; set; }
    public DateTime? FsModifiedUtc { get; set; }
    public DateTime? FsAccessedUtc { get; set; }
    public DateTime? EmbeddedTimestamp { get; set; }
    public string? EmbeddedTimestampSource { get; set; }

    public AnalysisStatus Status { get; set; } = AnalysisStatus.Pending;
    public string? AnalysisError { get; set; }
    public double? AnalysisDurationMs { get; set; }
    public DateTime? AnalyzedAt { get; set; }

    public IntegrityStatus Integrity { get; set; } = IntegrityStatus.Unverified;
    public DateTime? LastVerifiedAt { get; set; }

    public List<IntegrityCheck> IntegrityChecks { get; set; } = [];
}

public class IntegrityCheck
{
    public int Id { get; set; }
    public int EvidenceId { get; set; }
    public EvidenceItem? Evidence { get; set; }
    public DateTime CheckedAt { get; set; }
    public string ExpectedSha256 { get; set; } = "";
    public string? ActualSha256 { get; set; }
    public bool Match { get; set; }
    public double DurationMs { get; set; }
    public string Trigger { get; set; } = "manual";
}

public class LogFile
{
    public int Id { get; set; }
    public int CaseId { get; set; }
    public InvestigationCase? Case { get; set; }
    public string FileName { get; set; } = "";
    public string StoredFileName { get; set; } = "";
    public string Format { get; set; } = "";
    public long SizeBytes { get; set; }
    public string Sha256 { get; set; } = "";
    public int TotalLines { get; set; }
    public int ParsedLines { get; set; }
    public int FlaggedCount { get; set; }
    public DateTime ImportedAt { get; set; }
    public double ParseDurationMs { get; set; }
    public List<LogEntry> Entries { get; set; } = [];
}

public class LogEntry
{
    public long Id { get; set; }
    public int LogFileId { get; set; }
    public LogFile? LogFile { get; set; }
    /// <summary>Sorgu performansı için denormalize vaka kimliği.</summary>
    public int CaseId { get; set; }
    public int LineNumber { get; set; }
    public DateTime Timestamp { get; set; }
    public string EventType { get; set; } = "";
    public string? EventCode { get; set; }
    public string? Host { get; set; }
    public string? Process { get; set; }
    public string? SourceIp { get; set; }
    public string? UserName { get; set; }
    public string Message { get; set; } = "";
    public string Severity { get; set; } = "Info";
    /// <summary>",FAILED_LOGIN,BRUTE_FORCE," biçiminde; tam eşleşmeli LIKE sorgusu için virgülle çevrili.</summary>
    public string Flags { get; set; } = "";
}

public class ActivityLog
{
    public long Id { get; set; }
    public DateTime Timestamp { get; set; }
    public string Level { get; set; } = "INFO";
    public string Category { get; set; } = "";
    public string Message { get; set; } = "";
    public int? CaseId { get; set; }
}

public class ChallengeAttempt
{
    public int Id { get; set; }
    public string ChallengeId { get; set; } = "";
    public string TaskId { get; set; } = "";
    public string Answer { get; set; } = "";
    public bool IsCorrect { get; set; }
    public int PointsAwarded { get; set; }
    public DateTime SubmittedAt { get; set; }
}

public class ChallengeHintUse
{
    public int Id { get; set; }
    public string ChallengeId { get; set; } = "";
    public string TaskId { get; set; } = "";
    public DateTime UsedAt { get; set; }
}

public class GeneratedReport
{
    public int Id { get; set; }
    public int CaseId { get; set; }
    public InvestigationCase? Case { get; set; }
    public string FileName { get; set; } = "";
    public string StoredFileName { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public long SizeBytes { get; set; }
    public int PageCount { get; set; }
    public DateTime CreatedAt { get; set; }
}
