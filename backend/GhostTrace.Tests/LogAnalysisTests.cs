using System.Text;
using GhostTrace.Api.Services.Challenges;
using GhostTrace.Api.Services.Logs;

namespace GhostTrace.Tests;

public class LogParserTests
{
    private static readonly DateTime Now = new(2026, 11, 21, 0, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void LinuxParser_FailedPasswordForInvalidUser()
    {
        var p = new LinuxSyslogParser(2026, Now);
        Assert.True(p.TryParse("Nov  3 02:14:07 web01 sshd[1234]: Failed password for invalid user admin from 185.220.101.47 port 4022 ssh2", 1, out var e));
        Assert.Equal(new DateTime(2026, 11, 3, 2, 14, 7, DateTimeKind.Utc), e.Timestamp);
        Assert.Equal(EventTypes.AuthFailure, e.EventType);
        Assert.Equal("admin", e.UserName);
        Assert.Equal("185.220.101.47", e.SourceIp);
        Assert.Equal("sshd", e.Process);
        Assert.Equal("web01", e.Host);
    }

    [Fact]
    public void LinuxParser_AcceptedSudoAndUseradd()
    {
        var p = new LinuxSyslogParser(2026, Now);
        Assert.True(p.TryParse("Nov  3 02:22:41 h sshd[9]: Accepted password for backup from 10.0.0.9 port 1 ssh2", 1, out var a));
        Assert.Equal(EventTypes.AuthSuccess, a.EventType);
        Assert.True(p.TryParse("Nov  3 02:24:10 h sudo:   backup : TTY=pts/0 ; PWD=/ ; USER=root ; COMMAND=/bin/id", 2, out var s));
        Assert.Equal(EventTypes.PrivilegeUse, s.EventType);
        Assert.Equal("backup", s.UserName);
        Assert.True(p.TryParse("Nov  3 02:25:02 h useradd[1]: new user: name=sysupd, UID=0", 3, out var u));
        Assert.Equal(EventTypes.AccountCreated, u.EventType);
        Assert.Equal("sysupd", u.UserName);
    }

    [Fact]
    public void LinuxParser_FutureDateRollsBackOneYear()
    {
        var p = new LinuxSyslogParser(2026, Now);
        Assert.True(p.TryParse("Dec 30 10:00:00 h cron[1]: tick", 1, out var e));
        Assert.Equal(2025, e.Timestamp.Year);
    }

    [Fact]
    public void LinuxParser_RejectsGarbage()
    {
        var p = new LinuxSyslogParser(2026, Now);
        Assert.False(p.TryParse("this is not a syslog line", 1, out _));
    }

    [Fact]
    public void WindowsCsv_UsesHeaderMapping_AndQuotedCommas()
    {
        var p = new WindowsEventCsvParser();
        Assert.False(p.TryParse("TimeCreated,EventID,Level,Computer,Account,IpAddress,Message", 1, out _)); // başlık
        Assert.True(p.TryParse("2026-11-05 23:47:12,4624,Information,WS-07,m.kaya,10.10.4.22,\"Logon, type 10 \"\"remote\"\"\"", 2, out var e));
        Assert.Equal(EventTypes.AuthSuccess, e.EventType);
        Assert.Equal("4624", e.EventCode);
        Assert.Equal("m.kaya", e.UserName);
        Assert.Equal("10.10.4.22", e.SourceIp);
        Assert.Equal("Logon, type 10 \"remote\"", e.Message);
    }

    [Fact]
    public void WindowsCsv_ExtractsAccountFromMessage_WhenColumnMissing()
    {
        var p = new WindowsEventCsvParser();
        p.TryParse("\"TimeCreated\",\"Id\",\"MachineName\",\"Message\"", 1, out _);
        Assert.True(p.TryParse("\"2026-11-06 00:31:05\",\"1102\",\"WS\",\"The audit log was cleared. Account Name:\tm.kaya Source Network Address: 10.1.1.1\"", 2, out var e));
        Assert.Equal(EventTypes.LogCleared, e.EventType);
        Assert.Equal("m.kaya", e.UserName);
        Assert.Equal("10.1.1.1", e.SourceIp);
    }

    [Theory]
    [InlineData("a,b,c", new[] { "a", "b", "c" })]
    [InlineData("\"a,b\",c", new[] { "a,b", "c" })]
    [InlineData("\"x \"\"y\"\"\",", new[] { "x \"y\"", "" })]
    public void SplitCsv_Rfc4180(string line, string[] expected) =>
        Assert.Equal(expected, WindowsEventCsvParser.SplitCsv(line));

    [Fact]
    public void Apache_ParsesCombinedFormat_AndConvertsToUtc()
    {
        var p = new ApacheAccessLogParser();
        Assert.True(p.TryParse("45.155.205.233 - - [09/Nov/2026:04:15:03 +0300] \"GET /uploads/img.php?cmd=whoami HTTP/1.1\" 200 9 \"-\" \"Nikto/2.5.0\"", 1, out var e));
        Assert.Equal(new DateTime(2026, 11, 9, 1, 15, 3, DateTimeKind.Utc), e.Timestamp);
        Assert.Equal(200, e.HttpStatus);
        Assert.Equal("Nikto/2.5.0", e.UserAgent);
        Assert.Equal(EventTypes.HttpRequest, e.EventType);
    }

    [Fact]
    public void Generic_ParsesIsoLine_AndClassifies()
    {
        var p = new GenericIsoLogParser();
        Assert.True(p.TryParse("2026-11-10 03:01:00 [WARN] Login failed for user=admin ip=10.1.1.1", 1, out var e));
        Assert.Equal(EventTypes.AuthFailure, e.EventType);
        Assert.Equal("admin", e.UserName);
        Assert.Equal("10.1.1.1", e.SourceIp);
    }

    [Fact]
    public void FormatDetector_PicksBestParser()
    {
        Assert.IsType<LinuxSyslogParser>(LogFormatDetector.Detect(["Nov  3 02:14:07 h sshd[1]: x", "Nov  3 02:14:08 h sshd[1]: y"], 2026));
        Assert.IsType<WindowsEventCsvParser>(LogFormatDetector.Detect(["TimeCreated,EventID,Message", "2026-01-01 00:00:00,4624,x"], 2026));
        Assert.IsType<ApacheAccessLogParser>(LogFormatDetector.Detect(["1.1.1.1 - - [09/Nov/2026:01:15:03 +0000] \"GET / HTTP/1.1\" 200 9"], 2026));
        Assert.Null(LogFormatDetector.Detect(["lorem ipsum", "dolor sit amet"], 2026));
    }
}

public class LogAnomalyDetectorTests
{
    private static readonly AnomalySettings Settings = new(OffHoursStart: 22, OffHoursEnd: 6, BruteForceThreshold: 5, BruteForceWindowMinutes: 10, RepeatedEventThreshold: 8);

    private static ParsedLogEntry Fail(DateTime t, string ip, int line) =>
        new() { LineNumber = line, Timestamp = t, EventType = EventTypes.AuthFailure, SourceIp = ip, UserName = "root" };

    [Fact]
    public void BruteForce_FlagsBurst_AndCompromiseAfterIt()
    {
        var t0 = new DateTime(2026, 11, 3, 10, 0, 0, DateTimeKind.Utc);
        var entries = Enumerable.Range(0, 6).Select(i => Fail(t0.AddSeconds(i * 20), "1.2.3.4", i)).ToList();
        entries.Add(new ParsedLogEntry { LineNumber = 99, Timestamp = t0.AddMinutes(3), EventType = EventTypes.AuthSuccess, SourceIp = "1.2.3.4", UserName = "backup" });

        LogAnomalyDetector.Analyze(entries, Settings);

        Assert.All(entries.Take(6), e => Assert.Contains(LogFlags.BruteForce, e.Flags));
        Assert.Contains(LogFlags.CompromiseSuspected, entries[^1].Flags);
        Assert.Equal("Critical", entries[^1].Severity);
    }

    [Fact]
    public void BruteForce_NotFlagged_WhenSpreadOutsideWindow()
    {
        var t0 = new DateTime(2026, 11, 3, 10, 0, 0, DateTimeKind.Utc);
        var entries = Enumerable.Range(0, 6).Select(i => Fail(t0.AddMinutes(i * 15), "1.2.3.4", i)).ToList();
        LogAnomalyDetector.Analyze(entries, Settings);
        Assert.All(entries, e => Assert.DoesNotContain(LogFlags.BruteForce, e.Flags));
        Assert.All(entries, e => Assert.Contains(LogFlags.FailedLogin, e.Flags));
    }

    [Theory]
    [InlineData(23, true)]
    [InlineData(2, true)]
    [InlineData(5, true)]
    [InlineData(6, false)]
    [InlineData(14, false)]
    public void OffHours_WrapsAroundMidnight(int hour, bool expected) =>
        Assert.Equal(expected, LogAnomalyDetector.IsOffHours(new DateTime(2026, 1, 1, hour, 30, 0), 22, 6));

    [Fact]
    public void OffHours_AppliesOnlyToUserActivity()
    {
        var night = new DateTime(2026, 11, 3, 2, 0, 0, DateTimeKind.Utc);
        var entries = new List<ParsedLogEntry>
        {
            new() { Timestamp = night, EventType = EventTypes.AuthSuccess, UserName = "x" },
            new() { Timestamp = night, EventType = EventTypes.System },
        };
        LogAnomalyDetector.Analyze(entries, Settings);
        Assert.Contains(LogFlags.OffHours, entries[0].Flags);
        Assert.Empty(entries[1].Flags);
    }

    [Fact]
    public void WebAttack_AndScanner_AreFlagged()
    {
        var t = new DateTime(2026, 11, 9, 12, 0, 0, DateTimeKind.Utc);
        var entries = new List<ParsedLogEntry>
        {
            new() { Timestamp = t, EventType = EventTypes.HttpRequest, SourceIp = "9.9.9.9", Message = "GET /a.php?cmd=whoami → 200" },
            new() { Timestamp = t, EventType = EventTypes.HttpError, SourceIp = "9.9.9.9", Message = "GET /../../etc/passwd → 404", UserAgent = "sqlmap/1.7" },
            new() { Timestamp = t, EventType = EventTypes.HttpRequest, SourceIp = "8.8.8.8", Message = "GET /index.html → 200", UserAgent = "Mozilla/5.0" },
        };
        LogAnomalyDetector.Analyze(entries, Settings);
        Assert.Contains(LogFlags.WebAttack, entries[0].Flags);
        Assert.Contains(LogFlags.WebAttack, entries[1].Flags);
        Assert.Contains(LogFlags.Scanner, entries[1].Flags);
        Assert.Empty(entries[2].Flags);
    }

    [Fact]
    public void Repeated_FlagsSameEventBurst()
    {
        var t = new DateTime(2026, 11, 9, 12, 0, 0, DateTimeKind.Utc);
        var entries = Enumerable.Range(0, 10).Select(i => new ParsedLogEntry
        {
            LineNumber = i, Timestamp = t.AddSeconds(i), EventType = EventTypes.HttpError, EventCode = "404", SourceIp = "7.7.7.7", Message = "GET /x → 404"
        }).ToList();
        LogAnomalyDetector.Analyze(entries, Settings);
        Assert.All(entries, e => Assert.Contains(LogFlags.Repeated, e.Flags));
    }

    [Fact]
    public async Task EndToEnd_NightOwlScenario_Has37FailuresFromAttacker()
    {
        using var ws = new TempWorkspace();
        var artifact = ChallengeArtifacts.For("night-owl").Single(a => a.FileName == "auth.log");
        var path = ws.WriteFile("auth.log", artifact.Content);

        var (parser, entries, total) = await LogService.ParseFileAsync(path, "auto", 2026, CancellationToken.None);
        LogAnomalyDetector.Analyze(entries, Settings);

        Assert.IsType<LinuxSyslogParser>(parser);
        Assert.Equal(total, entries.Count); // tüm satırlar ayrıştırıldı
        Assert.Equal(ChallengeArtifacts.NightOwlFailedAttempts,
            entries.Count(e => e.EventType == EventTypes.AuthFailure && e.SourceIp == ChallengeArtifacts.NightOwlAttackerIp));
        var compromise = Assert.Single(entries, e => e.Flags.Contains(LogFlags.CompromiseSuspected));
        Assert.Equal("backup", compromise.UserName);
        Assert.Contains(entries, e => e.EventType == EventTypes.AccountCreated && e.UserName == "sysupd");
    }

    [Fact]
    public async Task EndToEnd_WindowsCsvWithMultilineMessages()
    {
        using var ws = new TempWorkspace();
        var csv = "TimeCreated,EventID,Account,Message\n" +
                  "2026-11-05 23:47:12,4624,m.kaya,\"Line one\nLine two\"\n" +
                  "2026-11-06 00:31:05,1102,m.kaya,\"cleared\"\n";
        var path = ws.WriteFile("sec.csv", Encoding.UTF8.GetBytes(csv));
        var (_, entries, _) = await LogService.ParseFileAsync(path, "auto", 2026, CancellationToken.None);
        Assert.Equal(2, entries.Count);
        Assert.Equal("Line one Line two", entries[0].Message);
        Assert.Equal(EventTypes.LogCleared, entries[1].EventType);
    }
}
