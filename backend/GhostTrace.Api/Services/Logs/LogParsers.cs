using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace GhostTrace.Api.Services.Logs;

public static class EventTypes
{
    public const string AuthSuccess = "AUTH_SUCCESS";
    public const string AuthFailure = "AUTH_FAILURE";
    public const string SessionOpen = "SESSION_OPEN";
    public const string SessionClose = "SESSION_CLOSE";
    public const string PrivilegeUse = "PRIVILEGE_USE";
    public const string AccountCreated = "ACCOUNT_CREATED";
    public const string AccountChange = "ACCOUNT_CHANGE";
    public const string LogCleared = "LOG_CLEARED";
    public const string ObjectAccess = "OBJECT_ACCESS";
    public const string ProcessCreated = "PROCESS_CREATED";
    public const string ServiceInstalled = "SERVICE_INSTALLED";
    public const string HttpRequest = "HTTP_REQUEST";
    public const string HttpError = "HTTP_ERROR";
    public const string System = "SYSTEM";

    /// <summary>Bir kullanıcının/saldırganın eylemi olarak değerlendirilen türler (olağan dışı saat analizi için).</summary>
    public static readonly HashSet<string> UserActivity =
    [
        AuthSuccess, AuthFailure, SessionOpen, PrivilegeUse, AccountCreated, AccountChange,
        LogCleared, ObjectAccess, ProcessCreated, ServiceInstalled
    ];
}

/// <summary>Ayrıştırılmış tek log satırı (veritabanından bağımsız alan modeli).</summary>
public sealed class ParsedLogEntry
{
    public int LineNumber { get; set; }
    public DateTime Timestamp { get; set; }
    public string EventType { get; set; } = EventTypes.System;
    public string? EventCode { get; set; }
    public string? Host { get; set; }
    public string? Process { get; set; }
    public string? SourceIp { get; set; }
    public string? UserName { get; set; }
    public string Message { get; set; } = "";
    public string Severity { get; set; } = "Info";
    public HashSet<string> Flags { get; } = [];
    /// <summary>Apache/Nginx için HTTP durum kodu ve user-agent (anomali tespitinde kullanılır).</summary>
    public int? HttpStatus { get; set; }
    public string? UserAgent { get; set; }
}

public interface ILogLineParser
{
    string Format { get; }
    /// <summary>Örnek satırların ne kadarını tanıdığı (format tespiti için 0..1).</summary>
    double Score(IReadOnlyList<string> sample);
    bool TryParse(string line, int lineNumber, out ParsedLogEntry entry);
}

internal static partial class Rx
{
    [GeneratedRegex(@"\b(?:(?:25[0-5]|2[0-4]\d|1?\d?\d)\.){3}(?:25[0-5]|2[0-4]\d|1?\d?\d)\b")]
    public static partial Regex IPv4();
}

// =====================================================================================
// Linux syslog / auth.log  ("Nov  3 02:14:07 web01 sshd[1234]: Failed password ...")
// =====================================================================================
public sealed partial class LinuxSyslogParser(int referenceYear, DateTime? now = null) : ILogLineParser
{
    public string Format => "Linux syslog/auth.log";
    private readonly DateTime _now = now ?? DateTime.UtcNow;

    [GeneratedRegex(@"^(?<mon>[A-Z][a-z]{2})\s+(?<day>\d{1,2})\s(?<time>\d{2}:\d{2}:\d{2})\s(?<host>\S+)\s(?<proc>[^\s:\[]+)(?:\[(?<pid>\d+)\])?:\s?(?<msg>.*)$")]
    private static partial Regex Bsd();

    [GeneratedRegex(@"^(?<ts>\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d+)?(?:Z|[+-]\d{2}:?\d{2})?)\s(?<host>\S+)\s(?<proc>[^\s:\[]+)(?:\[(?<pid>\d+)\])?:\s?(?<msg>.*)$")]
    private static partial Regex Rfc5424();

    [GeneratedRegex(@"Failed (?:password|publickey) for (?:invalid user )?(?<user>\S+) from (?<ip>[\d\.a-fA-F:]+)")]
    private static partial Regex FailedPassword();

    [GeneratedRegex(@"Invalid user (?<user>\S+) from (?<ip>[\d\.a-fA-F:]+)")]
    private static partial Regex InvalidUser();

    [GeneratedRegex(@"Accepted (?:password|publickey|keyboard-interactive/pam) for (?<user>\S+) from (?<ip>[\d\.a-fA-F:]+)")]
    private static partial Regex Accepted();

    [GeneratedRegex(@"authentication failure;.*?(?:rhost=(?<ip>\S*))?\s*(?:user=(?<user>\S+))?$")]
    private static partial Regex PamFailure();

    [GeneratedRegex(@"^\s*(?<user>\S+)\s*:\s.*COMMAND=(?<cmd>.*)$")]
    private static partial Regex Sudo();

    [GeneratedRegex(@"new user: name=(?<user>[^,\s]+)")]
    private static partial Regex NewUser();

    [GeneratedRegex(@"session opened for user (?<user>[^\s(]+)")]
    private static partial Regex SessionOpened();

    [GeneratedRegex(@"session closed for user (?<user>[^\s(]+)")]
    private static partial Regex SessionClosed();

    [GeneratedRegex(@"(?:password changed|usermod|add '(?<user>[^']+)' to group|changed password)", RegexOptions.IgnoreCase)]
    private static partial Regex AccountChange();

    public double Score(IReadOnlyList<string> sample) =>
        sample.Count == 0 ? 0 : sample.Count(l => Bsd().IsMatch(l) || Rfc5424().IsMatch(l)) / (double)sample.Count;

    public bool TryParse(string line, int lineNumber, out ParsedLogEntry entry)
    {
        entry = new ParsedLogEntry { LineNumber = lineNumber };
        DateTime ts;
        Match m = Bsd().Match(line);
        if (m.Success)
        {
            var text = $"{m.Groups["mon"].Value} {m.Groups["day"].Value.PadLeft(2, '0')} {referenceYear} {m.Groups["time"].Value}";
            if (!DateTime.TryParseExact(text, "MMM dd yyyy HH:mm:ss", CultureInfo.InvariantCulture,
                    DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out ts))
                return false;
            // syslog yıl içermez: gelecekte kalan tarih bir önceki yıla aittir
            if (ts > _now.AddDays(2)) ts = ts.AddYears(-1);
        }
        else
        {
            m = Rfc5424().Match(line);
            if (!m.Success) return false;
            if (!DateTimeOffset.TryParse(m.Groups["ts"].Value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var dto))
                return false;
            ts = dto.UtcDateTime;
        }

        entry.Timestamp = DateTime.SpecifyKind(ts, DateTimeKind.Utc);
        entry.Host = m.Groups["host"].Value;
        entry.Process = m.Groups["proc"].Value;
        var msg = m.Groups["msg"].Value;
        entry.Message = msg;
        Classify(entry, msg);
        return true;
    }

    private static void Classify(ParsedLogEntry e, string msg)
    {
        Match m;
        if ((m = FailedPassword().Match(msg)).Success || (m = InvalidUser().Match(msg)).Success)
        {
            e.EventType = EventTypes.AuthFailure;
            e.UserName = m.Groups["user"].Value;
            e.SourceIp = m.Groups["ip"].Value;
        }
        else if ((m = Accepted().Match(msg)).Success)
        {
            e.EventType = EventTypes.AuthSuccess;
            e.UserName = m.Groups["user"].Value;
            e.SourceIp = m.Groups["ip"].Value;
        }
        else if (msg.Contains("authentication failure") && (m = PamFailure().Match(msg)).Success)
        {
            e.EventType = EventTypes.AuthFailure;
            e.UserName = NullIfEmpty(m.Groups["user"].Value);
            e.SourceIp = NullIfEmpty(m.Groups["ip"].Value);
        }
        else if (e.Process == "sudo" && (m = Sudo().Match(msg)).Success)
        {
            e.EventType = EventTypes.PrivilegeUse;
            e.UserName = m.Groups["user"].Value;
        }
        else if ((m = NewUser().Match(msg)).Success)
        {
            e.EventType = EventTypes.AccountCreated;
            e.UserName = m.Groups["user"].Value;
        }
        else if ((m = SessionOpened().Match(msg)).Success)
        {
            e.EventType = EventTypes.SessionOpen;
            e.UserName = m.Groups["user"].Value;
        }
        else if ((m = SessionClosed().Match(msg)).Success)
        {
            e.EventType = EventTypes.SessionClose;
            e.UserName = m.Groups["user"].Value;
        }
        else if (AccountChange().IsMatch(msg))
        {
            e.EventType = EventTypes.AccountChange;
        }

        e.SourceIp ??= Rx.IPv4().Match(msg) is { Success: true } ip ? ip.Value : null;
    }

    private static string? NullIfEmpty(string s) => string.IsNullOrWhiteSpace(s) ? null : s;
}

// =====================================================================================
// Windows Event Log CSV — Event Viewer "Save as CSV" veya
// Get-WinEvent | Export-Csv çıktısı. Başlık satırından sütunlar eşlenir.
// =====================================================================================
public sealed partial class WindowsEventCsvParser : ILogLineParser
{
    public string Format => "Windows Event Log (CSV)";

    private Dictionary<string, int>? _columns;

    private static readonly string[] TimeCols = ["timecreated", "date and time", "timestamp", "time", "datetime", "date"];
    private static readonly string[] IdCols = ["eventid", "event id", "id"];
    private static readonly string[] HostCols = ["computer", "machinename", "computername", "host"];
    private static readonly string[] UserCols = ["account", "targetusername", "user", "username", "subjectusername"];
    private static readonly string[] IpCols = ["ipaddress", "sourceip", "source network address", "ip", "clientaddress"];
    private static readonly string[] MsgCols = ["message", "description", "taskdisplayname", "task category"];
    private static readonly string[] SourceCols = ["source", "providername", "logname"];

    [GeneratedRegex(@"Account Name:\s+(?<v>[^\s\-]\S*)", RegexOptions.IgnoreCase)]
    private static partial Regex AccountName();

    [GeneratedRegex(@"Source Network Address:\s+(?<v>[\d\.a-fA-F:]+)", RegexOptions.IgnoreCase)]
    private static partial Regex SourceAddress();

    public double Score(IReadOnlyList<string> sample)
    {
        var header = sample.FirstOrDefault(l => !l.StartsWith("#TYPE", StringComparison.OrdinalIgnoreCase));
        if (header is null) return 0;
        var cols = SplitCsv(header).Select(c => c.Trim().ToLowerInvariant()).ToList();
        var hasId = cols.Any(c => IdCols.Contains(c));
        var hasTime = cols.Any(c => TimeCols.Contains(c));
        return hasId && hasTime ? 0.99 : 0;
    }

    public bool TryParse(string line, int lineNumber, out ParsedLogEntry entry)
    {
        entry = new ParsedLogEntry { LineNumber = lineNumber };
        if (string.IsNullOrWhiteSpace(line) || line.StartsWith("#TYPE", StringComparison.OrdinalIgnoreCase)) return false;
        var fields = SplitCsv(line);

        if (_columns is null)
        {
            // İlk satır başlık
            _columns = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < fields.Count; i++) _columns.TryAdd(fields[i].Trim(), i);
            return false;
        }

        var tsRaw = Get(fields, TimeCols);
        if (tsRaw is null || !TryParseTime(tsRaw, out var ts)) return false;
        entry.Timestamp = ts;
        entry.EventCode = Get(fields, IdCols);
        entry.Host = Get(fields, HostCols);
        entry.Process = Get(fields, SourceCols);
        var msg = Get(fields, MsgCols) ?? "";
        entry.Message = msg.ReplaceLineEndings(" ").Trim();
        entry.UserName = Get(fields, UserCols) ?? (AccountName().Match(msg) is { Success: true } a ? a.Groups["v"].Value.Trim() : null);
        entry.SourceIp = Get(fields, IpCols) ?? (SourceAddress().Match(msg) is { Success: true } s ? s.Groups["v"].Value : null);
        if (entry.SourceIp is "-" or "") entry.SourceIp = null;
        if (entry.UserName is "-" or "") entry.UserName = null;

        entry.EventType = entry.EventCode switch
        {
            "4624" => EventTypes.AuthSuccess,
            "4625" or "4771" => EventTypes.AuthFailure,
            "4776" when msg.Contains("fail", StringComparison.OrdinalIgnoreCase) => EventTypes.AuthFailure,
            "4634" or "4647" => EventTypes.SessionClose,
            "4648" or "4672" or "4673" => EventTypes.PrivilegeUse,
            "4720" => EventTypes.AccountCreated,
            "4722" or "4724" or "4728" or "4732" or "4738" or "4756" => EventTypes.AccountChange,
            "1102" or "104" => EventTypes.LogCleared,
            "4656" or "4663" or "5140" or "5145" => EventTypes.ObjectAccess,
            "4688" => EventTypes.ProcessCreated,
            "7045" or "4697" => EventTypes.ServiceInstalled,
            _ => EventTypes.System
        };
        return true;
    }

    private string? Get(List<string> fields, string[] names)
    {
        foreach (var n in names)
            if (_columns!.TryGetValue(n, out var idx) && idx < fields.Count && !string.IsNullOrWhiteSpace(fields[idx]))
                return fields[idx].Trim();
        return null;
    }

    private static bool TryParseTime(string raw, out DateTime ts)
    {
        string[] formats =
        [
            "yyyy-MM-dd HH:mm:ss", "yyyy-MM-ddTHH:mm:ss", "yyyy-MM-ddTHH:mm:ssZ", "yyyy-MM-ddTHH:mm:ss.fffffffZ",
            "dd.MM.yyyy HH:mm:ss", "M/d/yyyy h:mm:ss tt", "M/d/yyyy H:mm:ss", "dd/MM/yyyy HH:mm:ss"
        ];
        if (DateTime.TryParseExact(raw, formats, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out ts))
            return true;
        if (DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out ts))
            return true;
        return false;
    }

    /// <summary>
    /// Event Viewer CSV'lerinde Message alanı tırnak içinde çok satırlı olabilir.
    /// Tırnak sayısı tekse kayıt henüz bitmemiştir; sonraki satırla birleştirilmelidir.
    /// </summary>
    public static bool HasUnbalancedQuotes(string record)
    {
        var count = 0;
        foreach (var c in record) if (c == '"') count++;
        return count % 2 != 0;
    }

    /// <summary>RFC 4180 uyumlu CSV satır bölücü (tırnak içinde virgül ve "" kaçışı desteklenir).</summary>
    public static List<string> SplitCsv(string line)
    {
        var result = new List<string>();
        var sb = new StringBuilder();
        var inQuotes = false;
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (inQuotes)
            {
                if (c == '"')
                {
                    if (i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i++; }
                    else inQuotes = false;
                }
                else sb.Append(c);
            }
            else if (c == '"') inQuotes = true;
            else if (c == ',') { result.Add(sb.ToString()); sb.Clear(); }
            else sb.Append(c);
        }
        result.Add(sb.ToString());
        return result;
    }
}

// =====================================================================================
// Apache / Nginx combined log
// 45.1.2.3 - - [03/Nov/2026:02:14:07 +0000] "GET /index.php HTTP/1.1" 200 512 "-" "Mozilla/5.0"
// =====================================================================================
public sealed partial class ApacheAccessLogParser : ILogLineParser
{
    public string Format => "Apache/Nginx access log";

    [GeneratedRegex("^(?<ip>\\S+) \\S+ (?<user>\\S+) \\[(?<ts>[^\\]]+)\\] \"(?<method>[A-Z]+) (?<path>\\S+)[^\"]*\" (?<status>\\d{3}) (?<size>\\S+)(?: \"(?<ref>[^\"]*)\" \"(?<ua>[^\"]*)\")?")]
    private static partial Regex Combined();

    public double Score(IReadOnlyList<string> sample) =>
        sample.Count == 0 ? 0 : sample.Count(l => Combined().IsMatch(l)) / (double)sample.Count;

    public bool TryParse(string line, int lineNumber, out ParsedLogEntry entry)
    {
        entry = new ParsedLogEntry { LineNumber = lineNumber };
        var m = Combined().Match(line);
        if (!m.Success) return false;
        if (!DateTimeOffset.TryParseExact(m.Groups["ts"].Value, "dd/MMM/yyyy:HH:mm:ss zzz",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var dto))
            return false;

        var status = int.Parse(m.Groups["status"].Value, CultureInfo.InvariantCulture);
        entry.Timestamp = dto.UtcDateTime;
        entry.SourceIp = m.Groups["ip"].Value;
        var user = m.Groups["user"].Value;
        entry.UserName = user == "-" ? null : user;
        entry.EventCode = status.ToString(CultureInfo.InvariantCulture);
        entry.HttpStatus = status;
        entry.UserAgent = m.Groups["ua"].Success ? m.Groups["ua"].Value : null;
        entry.Process = m.Groups["method"].Value;
        entry.Message = $"{m.Groups["method"].Value} {m.Groups["path"].Value} → {status}" +
                        (string.IsNullOrEmpty(entry.UserAgent) ? "" : $" | UA: {entry.UserAgent}");
        entry.EventType = status >= 400 ? EventTypes.HttpError : EventTypes.HttpRequest;
        return true;
    }
}

// =====================================================================================
// Genel ISO-8601 zaman damgalı uygulama logları
// "2026-11-03 02:14:07 [WARN] Login failed for user=admin ip=10.0.0.5"
// =====================================================================================
public sealed partial class GenericIsoLogParser : ILogLineParser
{
    public string Format => "Generic (ISO-8601)";

    [GeneratedRegex(@"^\[?(?<ts>\d{4}-\d{2}-\d{2}[ T]\d{2}:\d{2}:\d{2}(?:[\.,]\d+)?(?:Z|[+-]\d{2}:?\d{2})?)\]?\s+(?:\[?(?<level>TRACE|DEBUG|INFO|NOTICE|WARN|WARNING|ERROR|ERR|CRIT|CRITICAL|FATAL|ALERT)\]?:?\s+)?(?<msg>.*)$", RegexOptions.IgnoreCase)]
    private static partial Regex Iso();

    [GeneratedRegex(@"(?:user(?:name)?|account|uid)[=:]\s*""?(?<u>[\w\.\-@\\]+)", RegexOptions.IgnoreCase)]
    private static partial Regex UserKv();

    public double Score(IReadOnlyList<string> sample) =>
        sample.Count == 0 ? 0 : sample.Count(l => Iso().IsMatch(l)) / (double)sample.Count * 0.9;

    public bool TryParse(string line, int lineNumber, out ParsedLogEntry entry)
    {
        entry = new ParsedLogEntry { LineNumber = lineNumber };
        var m = Iso().Match(line);
        if (!m.Success) return false;
        if (!DateTimeOffset.TryParse(m.Groups["ts"].Value.Replace(',', '.'), CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal, out var dto))
            return false;
        entry.Timestamp = dto.UtcDateTime;
        var msg = m.Groups["msg"].Value;
        entry.Message = msg;
        entry.Process = m.Groups["level"].Success ? m.Groups["level"].Value.ToUpperInvariant() : null;
        entry.SourceIp = Rx.IPv4().Match(msg) is { Success: true } ip ? ip.Value : null;
        entry.UserName = UserKv().Match(msg) is { Success: true } u ? u.Groups["u"].Value : null;

        var lower = msg.ToLowerInvariant();
        entry.EventType =
            lower.Contains("login failed") || lower.Contains("failed login") || lower.Contains("authentication failed")
            || lower.Contains("invalid password") || lower.Contains("access denied") ? EventTypes.AuthFailure
            : lower.Contains("login success") || lower.Contains("logged in") || lower.Contains("login ok") ? EventTypes.AuthSuccess
            : lower.Contains("user created") || lower.Contains("account created") ? EventTypes.AccountCreated
            : lower.Contains("privilege") || lower.Contains("sudo") || lower.Contains("elevat") ? EventTypes.PrivilegeUse
            : lower.Contains("log cleared") || lower.Contains("logs deleted") ? EventTypes.LogCleared
            : EventTypes.System;
        return true;
    }
}

public static class LogFormatDetector
{
    /// <summary>Örnek satırlara göre en yüksek skoru alan ayrıştırıcıyı seçer.</summary>
    public static ILogLineParser? Detect(IReadOnlyList<string> sample, int referenceYear, string? hint = null)
    {
        var nonEmpty = sample.Where(l => !string.IsNullOrWhiteSpace(l)).Take(50).ToList();
        ILogLineParser[] candidates =
        [
            new WindowsEventCsvParser(),
            new LinuxSyslogParser(referenceYear),
            new ApacheAccessLogParser(),
            new GenericIsoLogParser()
        ];

        if (!string.IsNullOrWhiteSpace(hint) && hint != "auto")
        {
            var forced = hint.ToLowerInvariant() switch
            {
                "windows" => candidates[0],
                "linux" => candidates[1],
                "apache" => candidates[2],
                "generic" => candidates[3],
                _ => null
            };
            if (forced is not null) return forced;
        }

        var best = candidates.Select(c => (parser: c, score: c.Score(nonEmpty))).MaxBy(x => x.score);
        return best.score >= 0.3 ? best.parser : null;
    }
}
