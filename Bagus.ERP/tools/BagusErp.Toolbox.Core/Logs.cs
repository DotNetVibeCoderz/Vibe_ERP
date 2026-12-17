using System.Globalization;
using System.Text.RegularExpressions;

namespace BagusErp.Toolbox;

public sealed record LogLine(DateTime? At, string Level, string Message);
/// <summary>Lines with the same message once numbers, ids and addresses are taken out.</summary>
public sealed record LogGroup(string Level, string Pattern, int Count, DateTime? First, DateTime? Last, string Example);
public sealed record AddressCount(string Address, int Count);

public sealed record LogReport
{
    public int Lines { get; init; }
    public int Errors { get; init; }
    public int Warnings { get; init; }
    public List<LogGroup> Groups { get; init; } = [];
    /// <summary>Errors and warnings per hour, oldest first.</summary>
    public List<(DateTime Hour, int Count)> PerHour { get; init; } = [];
    public List<AddressCount> RefusedSignIns { get; init; } = [];
    public List<AddressCount> FailedSsh { get; init; } = [];
    public int Hours { get; init; }
}

/// <summary>Reads the log of Bagus ERP and of the system, and makes it short enough to look at.</summary>
public static partial class Logs
{
    [GeneratedRegex(@"\[(?<time>\d\d:\d\d:\d\d) (?<level>VRB|DBG|INF|WRN|ERR|FTL)\] (?<msg>.*)$")] private static partial Regex Serilog();
    [GeneratedRegex(@"^(?<stamp>\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d(?:[.,]\d+)?(?:[+-]\d\d:?\d\d|Z)?)")] private static partial Regex Stamp();
    [GeneratedRegex(@"\b[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}\b|\d+(?:[.,:]\d+)*|'[^']*'|""[^""]*""", RegexOptions.IgnoreCase)] private static partial Regex Variable();
    [GeneratedRegex(@"Sign-in refused for .* from (?<ip>[0-9a-fA-F:.]+)")] private static partial Regex Refused();
    [GeneratedRegex(@"(?:Failed password|Invalid user|authentication failure).*?(?:from|rhost=)\s*(?<ip>[0-9a-fA-F:.]+)")] private static partial Regex SshFailed();

    /// <summary>The log of the last hours, as raw text, from where this installation writes it.</summary>
    public static async Task<(string App, string Auth)> CollectAsync(ITarget t, Installation? i, int hours, CancellationToken ct = default)
    {
        var since = DateTime.UtcNow.AddHours(-hours);
        string app = "", auth = "";
        if (t.Os == OsKind.Windows)
        {
            app = (await t.RunAsync($$"""
                Get-WinEvent -FilterHashtable @{ LogName = 'Application'; StartTime = (Get-Date).AddHours(-{{hours}}) } -ErrorAction SilentlyContinue |
                  Where-Object { $_.ProviderName -match 'BagusERP|\.NET Runtime|Application Error' } | Select-Object -First 5000 |
                  ForEach-Object { $l = @{2='ERR';3='WRN'}[[int]$_.Level]; if (-not $l) { $l = 'INF' }; "$($_.TimeCreated.ToUniversalTime().ToString('o')) [$($_.TimeCreated.ToString('HH:mm:ss')) $l] $($_.Message -replace '\r?\n',' ')" }
                """, TimeSpan.FromMinutes(3), ct)).Output;
            auth = (await t.RunAsync($$"""
                Get-WinEvent -FilterHashtable @{ LogName = 'Security'; Id = 4625; StartTime = (Get-Date).AddHours(-{{hours}}) } -MaxEvents 5000 -ErrorAction SilentlyContinue |
                  ForEach-Object { "Failed password from $($_.Properties[19].Value)" }
                """, TimeSpan.FromMinutes(3), ct)).Output;
        }
        else
        {
            var stamp = since.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            app = i?.Kind switch
            {
                InstallKind.LinuxService => (await t.RunAsync($"journalctl -u {i.ServiceName} --since '{stamp} UTC' -o short-iso --no-pager 2>/dev/null | tail -n 50000", TimeSpan.FromMinutes(3), ct)).Output,
                InstallKind.MacService => (await t.RunAsync($"tail -n 50000 {t.Quote(i.DataDir + "/logs/bagus-erp.log")} 2>/dev/null", ct: ct)).Output,
                InstallKind.Docker => (await t.RunAsync($"cd {t.Quote(i.ComposeDir!)} && docker compose logs --no-color --timestamps --since {hours}h web worker 2>/dev/null | tail -n 50000", TimeSpan.FromMinutes(3), ct)).Output,
                _ => ""
            };
            auth = (await t.RunAsync($"(journalctl -u ssh -u sshd --since '{stamp} UTC' --no-pager 2>/dev/null || tail -n 20000 /var/log/auth.log /var/log/secure 2>/dev/null) | grep -E 'Failed password|Invalid user|authentication failure' | tail -n 20000", TimeSpan.FromMinutes(2), ct)).Output;
        }
        return (app, auth);
    }

    public static IEnumerable<LogLine> Parse(string text)
    {
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            var m = Serilog().Match(line);
            if (!m.Success) continue;
            DateTime? at = null;
            // Docker puts a time stamp first; journald "short-iso" too.
            var s = Stamp().Match(line);
            if (s.Success && DateTime.TryParse(s.Groups["stamp"].Value, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var parsed)) at = parsed;
            yield return new LogLine(at, m.Groups["level"].Value, m.Groups["msg"].Value);
        }
    }

    public static string Pattern(string message) => Variable().Replace(message.Length > 300 ? message[..300] : message, "…");

    public static LogReport Analyze(string app, string auth, int hours)
    {
        var lines = Parse(app).ToList();
        var notable = lines.Where(l => l.Level is "WRN" or "ERR" or "FTL").ToList();
        var groups = notable.GroupBy(l => (l.Level, Pattern(l.Message)))
            .Select(g => new LogGroup(g.Key.Level, g.Key.Item2, g.Count(), g.Min(x => x.At), g.Max(x => x.At), g.First().Message.Length > 500 ? g.First().Message[..500] : g.First().Message))
            .OrderByDescending(g => g.Level is "FTL" or "ERR").ThenByDescending(g => g.Count).Take(50).ToList();
        var perHour = notable.Where(l => l.At is not null).GroupBy(l => new DateTime(l.At!.Value.Year, l.At.Value.Month, l.At.Value.Day, l.At.Value.Hour, 0, 0, DateTimeKind.Utc))
            .OrderBy(g => g.Key).Select(g => (g.Key, g.Count())).ToList();
        static List<AddressCount> Count(IEnumerable<string> ips) => [.. ips.GroupBy(x => x).Select(g => new AddressCount(g.Key, g.Count())).OrderByDescending(a => a.Count).Take(20)];
        return new LogReport
        {
            Lines = lines.Count, Hours = hours, Groups = groups, PerHour = perHour,
            Errors = lines.Count(l => l.Level is "ERR" or "FTL"), Warnings = lines.Count(l => l.Level == "WRN"),
            RefusedSignIns = Count(lines.Select(l => Refused().Match(l.Message)).Where(m => m.Success).Select(m => m.Groups["ip"].Value)),
            FailedSsh = Count(auth.Split('\n').Select(l => SshFailed().Match(l)).Where(m => m.Success).Select(m => m.Groups["ip"].Value))
        };
    }

    /// <summary>Hours with far more problems than usual: above the mean plus three standard deviations, and at least ten.</summary>
    public static List<(DateTime Hour, int Count, double Usual)> Spikes(LogReport r)
    {
        if (r.PerHour.Count < 4) return [];
        var counts = r.PerHour.Select(h => (double)h.Count).ToList();
        var result = new List<(DateTime, int, double)>();
        for (var k = 0; k < r.PerHour.Count; k++)
        {
            var others = counts.Where((_, j) => j != k).ToList();
            double mean = others.Average(), sd = Math.Sqrt(others.Average(x => (x - mean) * (x - mean)));
            if (r.PerHour[k].Count >= 10 && r.PerHour[k].Count > mean + 3 * Math.Max(sd, 1)) result.Add((r.PerHour[k].Hour, r.PerHour[k].Count, Math.Round(mean, 1)));
        }
        return result;
    }
}
