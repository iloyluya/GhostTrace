using GhostTrace.Api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace GhostTrace.Api.Data;

public class GhostTraceDbContext(DbContextOptions<GhostTraceDbContext> options) : DbContext(options)
{
    public DbSet<InvestigationCase> Cases => Set<InvestigationCase>();
    public DbSet<CaseNote> Notes => Set<CaseNote>();
    public DbSet<EvidenceItem> Evidence => Set<EvidenceItem>();
    public DbSet<IntegrityCheck> IntegrityChecks => Set<IntegrityCheck>();
    public DbSet<LogFile> LogFiles => Set<LogFile>();
    public DbSet<LogEntry> LogEntries => Set<LogEntry>();
    public DbSet<ActivityLog> Activity => Set<ActivityLog>();
    public DbSet<ChallengeAttempt> ChallengeAttempts => Set<ChallengeAttempt>();
    public DbSet<ChallengeHintUse> ChallengeHints => Set<ChallengeHintUse>();
    public DbSet<GeneratedReport> Reports => Set<GeneratedReport>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<InvestigationCase>(e =>
        {
            e.HasIndex(x => x.CaseNumber).IsUnique();
            e.Property(x => x.Status).HasConversion<string>();
            e.Property(x => x.StatusBeforeArchive).HasConversion<string>();
            e.Property(x => x.Priority).HasConversion<string>();
            e.HasMany(x => x.Evidence).WithOne(x => x.Case).HasForeignKey(x => x.CaseId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Notes).WithOne(x => x.Case).HasForeignKey(x => x.CaseId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.LogFiles).WithOne(x => x.Case).HasForeignKey(x => x.CaseId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Reports).WithOne(x => x.Case).HasForeignKey(x => x.CaseId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<EvidenceItem>(e =>
        {
            e.Property(x => x.Status).HasConversion<string>();
            e.Property(x => x.Integrity).HasConversion<string>();
            e.HasMany(x => x.IntegrityChecks).WithOne(x => x.Evidence).HasForeignKey(x => x.EvidenceId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => x.AcquisitionSha256);
        });

        b.Entity<LogFile>(e =>
        {
            e.HasMany(x => x.Entries).WithOne(x => x.LogFile).HasForeignKey(x => x.LogFileId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<LogEntry>(e =>
        {
            e.HasIndex(x => new { x.CaseId, x.Timestamp });
            e.HasIndex(x => x.SourceIp);
            e.HasIndex(x => x.UserName);
            e.HasIndex(x => x.EventType);
        });

        b.Entity<ActivityLog>(e => e.HasIndex(x => x.Timestamp));
        b.Entity<ChallengeAttempt>(e => e.HasIndex(x => new { x.ChallengeId, x.TaskId }));
        b.Entity<ChallengeHintUse>(e => e.HasIndex(x => new { x.ChallengeId, x.TaskId }).IsUnique());

        // SQLite DateTime'ı Kind=Unspecified olarak döndürür; tüm zamanlar UTC saklandığı için
        // okurken Kind=Utc işaretlenir. Böylece JSON çıktısında "Z" eki bulunur.
        var utc = new ValueConverter<DateTime, DateTime>(
            v => v.Kind == DateTimeKind.Utc ? v : DateTime.SpecifyKind(v, DateTimeKind.Utc),
            v => DateTime.SpecifyKind(v, DateTimeKind.Utc));
        var utcNullable = new ValueConverter<DateTime?, DateTime?>(
            v => v.HasValue ? (v.Value.Kind == DateTimeKind.Utc ? v : DateTime.SpecifyKind(v.Value, DateTimeKind.Utc)) : v,
            v => v.HasValue ? DateTime.SpecifyKind(v.Value, DateTimeKind.Utc) : v);

        foreach (var entity in b.Model.GetEntityTypes())
        {
            foreach (var prop in entity.GetProperties())
            {
                if (prop.ClrType == typeof(DateTime)) prop.SetValueConverter(utc);
                else if (prop.ClrType == typeof(DateTime?)) prop.SetValueConverter(utcNullable);
            }
        }
    }
}
