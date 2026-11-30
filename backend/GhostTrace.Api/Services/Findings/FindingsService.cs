using GhostTrace.Api.Data;
using GhostTrace.Api.Dtos;
using GhostTrace.Api.Models;
using GhostTrace.Api.Services.Logs;
using Microsoft.EntityFrameworkCore;

namespace GhostTrace.Api.Services.Findings;

/// <summary>
/// Delil ve log analiz sonuçlarından otomatik bulgular üretir.
/// Bulgular gerçek veritabanı kayıtlarından türetilir; sabit metin değildir.
/// </summary>
public sealed class FindingsService(GhostTraceDbContext db)
{
    public async Task<List<FindingDto>> GetAsync(int caseId, CancellationToken ct)
    {
        var findings = new List<FindingDto>();

        // ------------------------------------------------ Delil bulguları
        var evidence = await db.Evidence.AsNoTracking().Where(e => e.CaseId == caseId).ToListAsync(ct);
        foreach (var e in evidence)
        {
            if (e.Integrity == IntegrityStatus.Tampered)
                findings.Add(new("Critical", "Bütünlük", $"Delil değiştirilmiş: {e.OriginalFileName}",
                    $"Edinim SHA-256 {e.AcquisitionSha256} iken son doğrulamada {e.VerificationSha256} hesaplandı. Delil zinciri bozulmuş.",
                    EvidenceId: e.Id));
            if (e.Integrity == IntegrityStatus.Missing)
                findings.Add(new("Critical", "Bütünlük", $"Delil dosyası kayıp: {e.OriginalFileName}",
                    "Çalışma klasöründe dosya bulunamadı.", EvidenceId: e.Id));
            if (e.ExtensionMismatch)
                findings.Add(new("High", "Dosya imzası", $"Uzantı/imza uyuşmazlığı: {e.OriginalFileName}",
                    $"Dosya .{e.ClaimedExtension} uzantılı ancak imzası {e.DetectedType} ({e.MagicBytesHex?[..Math.Min(16, e.MagicBytesHex.Length)]}). Kasıtlı gizleme olabilir.",
                    EvidenceId: e.Id));
            if (e.PotentiallyDangerous)
                findings.Add(new("Medium", "Zararlı içerik riski", $"Çalıştırılabilir içerik: {e.OriginalFileName}",
                    $"{e.DetectedType}. Dosya izole klasörde salt-okunur saklanıyor ve çalıştırılmadı.", EvidenceId: e.Id));
            if (e.Entropy is > 7.5 && e.DetectedCategory is not ("Archive" or "Image" or "Media"))
                findings.Add(new("Medium", "Entropi", $"Yüksek entropi: {e.OriginalFileName}",
                    $"Shannon entropisi {e.Entropy:F2} bit/byte. Şifrelenmiş veya paketlenmiş içerik olabilir.", EvidenceId: e.Id));
        }

        // ------------------------------------------------ Log bulguları
        var flagged = await db.LogEntries.AsNoTracking()
            .Where(l => l.CaseId == caseId && l.Flags != "")
            .Select(l => new { l.Timestamp, l.EventType, l.EventCode, l.SourceIp, l.UserName, l.Flags, l.Message })
            .ToListAsync(ct);

        foreach (var g in flagged.Where(l => l.Flags.Contains(",BRUTE_FORCE,")).GroupBy(l => l.SourceIp ?? l.UserName ?? "?"))
        {
            var users = g.Select(x => x.UserName).Where(u => u != null).Distinct().Take(6).ToList();
            findings.Add(new("High", "Kimlik doğrulama",
                $"Brute-force saldırısı: {g.Key}",
                $"{g.Count()} başarısız deneme ({g.Min(x => x.Timestamp):yyyy-MM-dd HH:mm:ss} – {g.Max(x => x.Timestamp):HH:mm:ss} UTC). Denenen hesaplar: {string.Join(", ", users)}.",
                RelatedIp: g.First().SourceIp));
        }

        foreach (var c in flagged.Where(l => l.Flags.Contains(",COMPROMISE_SUSPECTED,")))
            findings.Add(new("Critical", "Hesap ele geçirme",
                $"Başarısız denemeler sonrası başarılı giriş: {c.UserName}",
                $"{c.Timestamp:yyyy-MM-dd HH:mm:ss} UTC'de {c.SourceIp} adresinden '{c.UserName}' hesabına giriş yapıldı.",
                c.SourceIp, c.UserName));

        foreach (var c in flagged.Where(l => l.Flags.Contains(",LOG_CLEARED,")))
            findings.Add(new("Critical", "Anti-forensic",
                "Denetim günlüğü temizlendi",
                $"{c.Timestamp:yyyy-MM-dd HH:mm:ss} UTC — olay {c.EventCode}{(c.UserName is null ? "" : $", kullanıcı {c.UserName}")}. İz gizleme girişimi.",
                c.SourceIp, c.UserName));

        foreach (var c in flagged.Where(l => l.Flags.Contains(",ACCOUNT_CREATED,")))
            findings.Add(new("High", "Kalıcılık", $"Yeni hesap oluşturuldu: {c.UserName}",
                $"{c.Timestamp:yyyy-MM-dd HH:mm:ss} UTC — {Shorten(c.Message)}", c.SourceIp, c.UserName));

        foreach (var c in flagged.Where(l => l.Flags.Contains(",SERVICE_INSTALLED,")))
            findings.Add(new("High", "Kalıcılık", "Yeni servis kuruldu",
                $"{c.Timestamp:yyyy-MM-dd HH:mm:ss} UTC — {Shorten(c.Message)}", c.SourceIp, c.UserName));

        foreach (var g in flagged.Where(l => l.Flags.Contains(",WEB_ATTACK,")).GroupBy(l => l.SourceIp ?? "?"))
            findings.Add(new("High", "Web saldırısı", $"Web saldırı desenleri: {g.Key}",
                $"{g.Count()} istek saldırı deseni içeriyor. Örnek: {Shorten(g.First().Message)}", g.Key));

        foreach (var g in flagged.Where(l => l.Flags.Contains(",SCANNER,")).GroupBy(l => l.SourceIp ?? "?"))
            findings.Add(new("Medium", "Keşif", $"Otomatik tarayıcı: {g.Key}",
                $"{g.Count()} istek bilinen bir güvenlik tarayıcısının user-agent'ını taşıyor.", g.Key));

        var offHours = flagged.Where(l => l.Flags.Contains(",OFF_HOURS,") && l.EventType != EventTypes.AuthFailure).ToList();
        foreach (var g in offHours.GroupBy(l => l.UserName ?? l.SourceIp ?? "?").Where(g => g.Count() >= 2))
            findings.Add(new("Medium", "Olağan dışı saat", $"Mesai dışı etkinlik: {g.Key}",
                $"{g.Count()} kullanıcı eylemi olağan dışı saatlerde ({g.Min(x => x.Timestamp):yyyy-MM-dd HH:mm} – {g.Max(x => x.Timestamp):HH:mm} UTC).",
                g.First().SourceIp, g.First().UserName));

        return findings
            .OrderByDescending(f => LogFlags.Rank(f.Severity))
            .ThenBy(f => f.Category)
            .ToList();
    }

    private static string Shorten(string s) => s.Length <= 140 ? s : s[..137] + "...";
}
