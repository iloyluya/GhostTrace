using GhostTrace.Api.Data;
using GhostTrace.Api.Dtos;
using GhostTrace.Api.Infrastructure;
using GhostTrace.Api.Models;
using GhostTrace.Api.Services.Audit;
using GhostTrace.Api.Services.Cases;
using GhostTrace.Api.Services.Evidence;
using GhostTrace.Api.Services.Logs;
using GhostTrace.Api.Services.Storage;
using Microsoft.EntityFrameworkCore;

namespace GhostTrace.Api.Services.Challenges;

public sealed record ChallengeFileDto(string Name, long Size, string Sha256, string Kind, string Description);

public sealed record ChallengeTaskDto(string Id, string Question, int Points, string AnswerFormat, bool Solved,
    int WrongAttempts, bool HintUsed, string? Hint, int Earned, string? Explanation, string? SolvedAnswer);

public sealed record ChallengeSummaryDto(string Id, string Title, string Codename, string Difficulty, string Category,
    int EstimatedMinutes, string Summary, int TotalPoints, int Earned, int SolvedTasks, int TaskCount, string Status, int? LinkedCaseId);

public sealed record ChallengeDetailDto(ChallengeSummaryDto Summary, string Briefing, string[] Objectives, string[] RecommendedTools,
    IReadOnlyList<ChallengeFileDto> Files, IReadOnlyList<ChallengeTaskDto> Tasks);

public sealed record ChallengeOverviewDto(IReadOnlyList<ChallengeSummaryDto> Challenges, int TotalScore, int MaxScore, string Rank);

public sealed record SubmitResultDto(bool Correct, bool AlreadySolved, int PointsAwarded, int WrongAttempts, string Message, string? Explanation);

public sealed class ChallengeService(
    GhostTraceDbContext db,
    CaseService cases,
    EvidenceService evidence,
    LogService logs,
    WorkspacePaths paths,
    IAuditService audit)
{
    public static string CaseTag(string id) => $"challenge:{id}";

    public async Task<ChallengeOverviewDto> OverviewAsync(CancellationToken ct)
    {
        var attempts = await db.ChallengeAttempts.AsNoTracking().ToListAsync(ct);
        var hints = await db.ChallengeHints.AsNoTracking().ToListAsync(ct);
        var linked = await LinkedCasesAsync(ct);
        var list = ChallengeCatalog.All.Select(c => Summarize(c, attempts, hints, linked)).ToList();
        var total = list.Sum(c => c.Earned);
        var max = list.Sum(c => c.TotalPoints);
        var ratio = max == 0 ? 0 : total / (double)max;
        var rank = ratio switch
        {
            >= 0.9 => "Baş Adli Analist",
            >= 0.65 => "Kıdemli Analist",
            >= 0.35 => "Olay Müdahale Uzmanı",
            > 0 => "Stajyer Analist",
            _ => "Acemi"
        };
        return new ChallengeOverviewDto(list, total, max, rank);
    }

    public async Task<ChallengeDetailDto> GetAsync(string id, CancellationToken ct)
    {
        var def = ChallengeCatalog.Find(id) ?? throw new NotFoundException($"Senaryo '{id}' bulunamadı.");
        var attempts = await db.ChallengeAttempts.AsNoTracking().Where(a => a.ChallengeId == id).ToListAsync(ct);
        var hints = await db.ChallengeHints.AsNoTracking().Where(h => h.ChallengeId == id).ToListAsync(ct);
        var linked = await LinkedCasesAsync(ct);

        var tasks = def.Tasks.Select(t =>
        {
            var ta = attempts.Where(a => a.TaskId == t.Id).ToList();
            var solved = ta.FirstOrDefault(a => a.IsCorrect);
            var hintUsed = hints.Any(h => h.TaskId == t.Id);
            return new ChallengeTaskDto(t.Id, t.Question, t.Points, t.AnswerFormat, solved is not null,
                ta.Count(a => !a.IsCorrect), hintUsed, hintUsed ? t.Hint : null, solved?.PointsAwarded ?? 0,
                solved is not null ? t.Explanation : null, solved?.Answer);
        }).ToList();

        var files = ChallengeArtifacts.For(id)
            .Select(a => new ChallengeFileDto(a.FileName, a.Content.Length, a.Sha256, a.Kind == ArtifactKind.Log ? "log" : "evidence", a.Description))
            .ToList();

        return new ChallengeDetailDto(Summarize(def, attempts, hints, linked), def.Briefing, def.Objectives, def.RecommendedTools, files, tasks);
    }

    public async Task<SubmitResultDto> SubmitAsync(string id, string taskId, string? answer, CancellationToken ct)
    {
        var def = ChallengeCatalog.Find(id) ?? throw new NotFoundException($"Senaryo '{id}' bulunamadı.");
        var task = def.Tasks.FirstOrDefault(t => t.Id == taskId) ?? throw new NotFoundException($"Görev '{taskId}' bulunamadı.");
        if (string.IsNullOrWhiteSpace(answer)) throw new ValidationException("Cevap boş olamaz.");
        if (answer.Length > 200) throw new ValidationException("Cevap en fazla 200 karakter olabilir.");

        var previous = await db.ChallengeAttempts.Where(a => a.ChallengeId == id && a.TaskId == taskId).ToListAsync(ct);
        var wrong = previous.Count(a => !a.IsCorrect);
        if (previous.Any(a => a.IsCorrect))
            return new SubmitResultDto(true, true, 0, wrong, "Bu görev zaten çözüldü.", task.Explanation);

        var correct = ChallengeCatalog.IsCorrect(task, answer);
        var hintUsed = await db.ChallengeHints.AnyAsync(h => h.ChallengeId == id && h.TaskId == taskId, ct);
        var points = correct ? ChallengeCatalog.Score(task.Points, wrong, hintUsed) : 0;

        db.ChallengeAttempts.Add(new ChallengeAttempt
        {
            ChallengeId = id, TaskId = taskId, Answer = answer.Trim(), IsCorrect = correct,
            PointsAwarded = points, SubmittedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync(ct);

        if (correct)
        {
            audit.Info("challenge", $"[{def.Codename}] '{taskId}' çözüldü: +{points} puan");
            return new SubmitResultDto(true, false, points, wrong, $"Doğru! +{points} puan.", task.Explanation);
        }
        audit.Info("challenge", $"[{def.Codename}] '{taskId}' yanlış cevap (deneme {wrong + 1})");
        var next = ChallengeCatalog.Score(task.Points, wrong + 1, hintUsed);
        return new SubmitResultDto(false, false, 0, wrong + 1, $"Yanlış cevap. Bu görevden alabileceğin en yüksek puan artık {next}.", null);
    }

    public async Task<string> UseHintAsync(string id, string taskId, CancellationToken ct)
    {
        var def = ChallengeCatalog.Find(id) ?? throw new NotFoundException($"Senaryo '{id}' bulunamadı.");
        var task = def.Tasks.FirstOrDefault(t => t.Id == taskId) ?? throw new NotFoundException($"Görev '{taskId}' bulunamadı.");
        if (!await db.ChallengeHints.AnyAsync(h => h.ChallengeId == id && h.TaskId == taskId, ct))
        {
            db.ChallengeHints.Add(new ChallengeHintUse { ChallengeId = id, TaskId = taskId, UsedAt = DateTime.UtcNow });
            await db.SaveChangesAsync(ct);
            audit.Info("challenge", $"[{def.Codename}] '{taskId}' için ipucu kullanıldı (-%30)");
        }
        return task.Hint;
    }

    public async Task ResetAsync(string id, CancellationToken ct)
    {
        _ = ChallengeCatalog.Find(id) ?? throw new NotFoundException($"Senaryo '{id}' bulunamadı.");
        await db.ChallengeAttempts.Where(a => a.ChallengeId == id).ExecuteDeleteAsync(ct);
        await db.ChallengeHints.Where(h => h.ChallengeId == id).ExecuteDeleteAsync(ct);
        audit.Warn("challenge", $"Senaryo ilerlemesi sıfırlandı: {id}");
    }

    /// <summary>
    /// Senaryonun dosyalarını yeni bir (örnek veri işaretli) vakaya yükler. Dosyalar diğer tüm
    /// yüklemelerle aynı güvenli boru hattından geçer: hash, imza, paralel analiz, log ayrıştırma.
    /// </summary>
    public async Task<CaseSummaryDto> LoadIntoCaseAsync(string id, CaseStatus status, CancellationToken ct, string? titleOverride = null)
    {
        var def = ChallengeCatalog.Find(id) ?? throw new NotFoundException($"Senaryo '{id}' bulunamadı.");
        var existing = await db.Cases.AsNoTracking().Where(c => c.Tags.Contains(CaseTag(id))).Select(c => c.Id).FirstOrDefaultAsync(ct);
        if (existing != 0) return await cases.GetSummaryAsync(existing, ct);

        var created = await cases.CreateAsync(new CaseUpsertRequest
        {
            Title = titleOverride ?? $"{def.Codename} — {def.Title}",
            Description = $"[ÖRNEK VERİ] {def.Briefing}",
            Priority = def.Difficulty == "Zor" ? CasePriority.High : CasePriority.Medium,
            Status = status,
            Investigator = "Challenge Mode",
            Tags = ["örnek-veri", CaseTag(id), def.Category]
        }, isDemo: true, ct);

        foreach (var artifact in ChallengeArtifacts.For(id))
        {
            if (artifact.Kind == ArtifactKind.Log)
            {
                await using var ms = new MemoryStream(artifact.Content, writable: false);
                await logs.ImportAsync(created.Id, ms, artifact.FileName, "auto", 2026, ct);
            }
            else
            {
                await evidence.ImportBytesAsync(created.Id, artifact.Content, artifact.FileName, artifact.LastModified, ct);
            }
        }
        audit.Info("challenge", $"[{def.Codename}] senaryo dosyaları vaka {created.CaseNumber} içine yüklendi.", created.Id);
        return await cases.GetSummaryAsync(created.Id, ct);
    }

    /// <summary>Örnek dosyaları indirme için workspace/samples altına yazar (gerçek dosya I/O).</summary>
    public async Task<string> GetSampleFilePathAsync(string id, string fileName, CancellationToken ct)
    {
        var artifact = ChallengeArtifacts.For(id).FirstOrDefault(a => a.FileName == fileName)
                       ?? throw new NotFoundException($"'{fileName}' bu senaryoda yok.");
        var dir = paths.Resolve(StorageArea.Samples, id);
        Directory.CreateDirectory(dir);
        var path = PathGuard.EnsureWithin(dir, Path.Combine(dir, PathGuard.SanitizeFileName(fileName) + ".sample"));
        if (!File.Exists(path) || new FileInfo(path).Length != artifact.Content.Length)
            await File.WriteAllBytesAsync(path, artifact.Content, ct);
        return path;
    }

    private async Task<Dictionary<string, int>> LinkedCasesAsync(CancellationToken ct)
    {
        var tagged = await db.Cases.AsNoTracking().Where(c => c.Tags.Contains("challenge:")).Select(c => new { c.Id, c.Tags }).ToListAsync(ct);
        var map = new Dictionary<string, int>();
        foreach (var c in tagged)
            foreach (var t in c.Tags.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                if (t.StartsWith("challenge:")) map.TryAdd(t["challenge:".Length..], c.Id);
        return map;
    }

    private static ChallengeSummaryDto Summarize(ChallengeDefinition c, List<ChallengeAttempt> attempts, List<ChallengeHintUse> hints, Dictionary<string, int> linked)
    {
        var mine = attempts.Where(a => a.ChallengeId == c.Id).ToList();
        var solved = mine.Where(a => a.IsCorrect).Select(a => a.TaskId).Distinct().Count();
        var earned = mine.Where(a => a.IsCorrect).Sum(a => a.PointsAwarded);
        var status = solved == c.Tasks.Count ? "Completed" : mine.Count > 0 || hints.Any(h => h.ChallengeId == c.Id) ? "InProgress" : "NotStarted";
        return new ChallengeSummaryDto(c.Id, c.Title, c.Codename, c.Difficulty, c.Category, c.EstimatedMinutes, c.Summary,
            c.TotalPoints, earned, solved, c.Tasks.Count, status, linked.TryGetValue(c.Id, out var caseId) ? caseId : null);
    }
}
