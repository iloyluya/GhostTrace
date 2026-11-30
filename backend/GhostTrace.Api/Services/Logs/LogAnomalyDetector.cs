using System.Text.RegularExpressions;

namespace GhostTrace.Api.Services.Logs;

public static class LogFlags
{
    public const string FailedLogin = "FAILED_LOGIN";
    public const string BruteForce = "BRUTE_FORCE";
    public const string OffHours = "OFF_HOURS";
    public const string Repeated = "REPEATED";
    public const string CompromiseSuspected = "COMPROMISE_SUSPECTED";
    public const string PrivilegeUse = "PRIVILEGE_USE";
    public const string AccountCreated = "ACCOUNT_CREATED";
    public const string LogCleared = "LOG_CLEARED";
    public const string ServiceInstalled = "SERVICE_INSTALLED";
    public const string WebAttack = "WEB_ATTACK";
    public const string Scanner = "SCANNER";

    public static string SeverityOf(string flag) => flag switch
    {
        LogCleared or CompromiseSuspected => "Critical",
        BruteForce or WebAttack or AccountCreated or ServiceInstalled => "High",
        FailedLogin or OffHours or Scanner or Repeated => "Medium",
        PrivilegeUse => "Low",
        _ => "Info"
    };

    public static int Rank(string severity) => severity switch
    {
        "Critical" => 4, "High" => 3, "Medium" => 2, "Low" => 1, _ => 0
    };

    public static readonly string[] All =
        [FailedLogin, BruteForce, OffHours, Repeated, CompromiseSuspected, PrivilegeUse, AccountCreated, LogCleared, ServiceInstalled, WebAttack, Scanner];
}

public sealed record AnomalySettings(
    int OffHoursStart = 0,
    int OffHoursEnd = 6,
    int BruteForceThreshold = 5,
    int BruteForceWindowMinutes = 10,
    int RepeatedEventThreshold = 8);

/// <summary>
/// Kural tabanlı anormallik tespiti. Satır bazlı kurallar (başarısız giriş, olağan dışı saat,
/// web saldırı desenleri) ve pencere bazlı kurallar (brute-force, tekrar eden olay,
/// başarısız denemeler sonrası başarılı giriş) uygulanır.
/// </summary>
public static partial class LogAnomalyDetector
{
    [GeneratedRegex(@"(\.\./|%2e%2e|/etc/passwd|union(\s|%20|\+)+select|<script|%3cscript|cmd=|exec=|\.php\?.*=(whoami|id|ls|cat|wget|curl)|base64_decode|/wp-admin/install|\bselect\b.+\bfrom\b|' ?or ?'1'='1|\.\.%2f)", RegexOptions.IgnoreCase)]
    private static partial Regex WebAttackPattern();

    [GeneratedRegex(@"(nikto|sqlmap|nmap|masscan|gobuster|dirbuster|wpscan|hydra|zgrab|nuclei|acunetix|feroxbuster)", RegexOptions.IgnoreCase)]
    private static partial Regex ScannerPattern();

    public static bool IsOffHours(DateTime ts, int start, int end)
    {
        var h = ts.Hour;
        return start <= end ? h >= start && h < end : h >= start || h < end; // gece yarısını aşan aralık desteklenir
    }

    public static void Analyze(List<ParsedLogEntry> entries, AnomalySettings s)
    {
        if (entries.Count == 0) return;

        // ---------- 1) Satır bazlı kurallar
        foreach (var e in entries)
        {
            switch (e.EventType)
            {
                case EventTypes.AuthFailure: e.Flags.Add(LogFlags.FailedLogin); break;
                case EventTypes.PrivilegeUse: e.Flags.Add(LogFlags.PrivilegeUse); break;
                case EventTypes.AccountCreated: e.Flags.Add(LogFlags.AccountCreated); break;
                case EventTypes.LogCleared: e.Flags.Add(LogFlags.LogCleared); break;
                case EventTypes.ServiceInstalled: e.Flags.Add(LogFlags.ServiceInstalled); break;
            }

            if (EventTypes.UserActivity.Contains(e.EventType) && IsOffHours(e.Timestamp, s.OffHoursStart, s.OffHoursEnd))
                e.Flags.Add(LogFlags.OffHours);

            if (e.EventType is EventTypes.HttpRequest or EventTypes.HttpError)
            {
                if (WebAttackPattern().IsMatch(e.Message)) e.Flags.Add(LogFlags.WebAttack);
                if (e.UserAgent is not null && ScannerPattern().IsMatch(e.UserAgent)) e.Flags.Add(LogFlags.Scanner);
            }
        }

        var ordered = entries.OrderBy(e => e.Timestamp).ThenBy(e => e.LineNumber).ToList();
        var window = TimeSpan.FromMinutes(Math.Max(1, s.BruteForceWindowMinutes));

        // ---------- 2) Brute-force: aynı kaynaktan pencere içinde ≥ eşik başarısız giriş
        var failuresByKey = ordered.Where(e => e.EventType == EventTypes.AuthFailure)
            .GroupBy(e => e.SourceIp ?? ("user:" + (e.UserName ?? "?")));
        var bruteSources = new HashSet<string>();
        foreach (var g in failuresByKey)
        {
            var list = g.ToList();
            var left = 0;
            for (var right = 0; right < list.Count; right++)
            {
                while (list[right].Timestamp - list[left].Timestamp > window) left++;
                if (right - left + 1 >= s.BruteForceThreshold)
                {
                    for (var k = left; k <= right; k++) list[k].Flags.Add(LogFlags.BruteForce);
                    bruteSources.Add(g.Key);
                }
            }
        }

        // ---------- 3) Başarısız denemeler sonrası aynı kaynaktan başarılı giriş → ele geçirme şüphesi
        foreach (var success in ordered.Where(e => e.EventType == EventTypes.AuthSuccess && e.SourceIp is not null))
        {
            if (!bruteSources.Contains(success.SourceIp!)) continue;
            var priorFailures = ordered.Count(e => e.EventType == EventTypes.AuthFailure && e.SourceIp == success.SourceIp
                                                    && e.Timestamp <= success.Timestamp
                                                    && success.Timestamp - e.Timestamp <= TimeSpan.FromHours(24));
            if (priorFailures >= s.BruteForceThreshold) success.Flags.Add(LogFlags.CompromiseSuspected);
        }

        // ---------- 4) Tekrar eden olaylar: aynı (tür, kaynak, kullanıcı) pencere içinde ≥ eşik
        foreach (var g in ordered.Where(e => e.EventType != EventTypes.System && (e.SourceIp ?? e.UserName) is not null)
                     .GroupBy(e => (e.EventType, e.SourceIp, e.UserName, e.EventCode)))
        {
            var list = g.ToList();
            if (list.Count < s.RepeatedEventThreshold) continue;
            var left = 0;
            for (var right = 0; right < list.Count; right++)
            {
                while (list[right].Timestamp - list[left].Timestamp > window) left++;
                if (right - left + 1 >= s.RepeatedEventThreshold)
                    for (var k = left; k <= right; k++) list[k].Flags.Add(LogFlags.Repeated);
            }
        }

        // ---------- 5) Önem derecesi = bayrakların en yükseği
        foreach (var e in entries)
        {
            var sev = "Info";
            foreach (var f in e.Flags)
            {
                var fs = LogFlags.SeverityOf(f);
                if (LogFlags.Rank(fs) > LogFlags.Rank(sev)) sev = fs;
            }
            e.Severity = sev;
        }
    }
}
