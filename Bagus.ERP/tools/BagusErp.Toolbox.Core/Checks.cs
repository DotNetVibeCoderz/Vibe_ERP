using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;

namespace BagusErp.Toolbox;

public enum Severity { Ok, Info, Warning, Critical }
public enum Area { Availability, Capacity, Security, Configuration, Logs, Backup, Updates }

/// <param name="FixId">A fix of <see cref="Fixes"/> that solves it, when there is one.</param>
public sealed record Finding(string Id, Severity Severity, Area Area, string Title, string Detail, string? FixId = null);

/// <summary>Everything one check of a server found.</summary>
public sealed record CheckResult
{
    public required string Server { get; init; }
    public Installation? Installation { get; init; }
    public SystemProfile? Profile { get; init; }
    public LogReport? Logs { get; init; }
    public List<Finding> Findings { get; init; } = [];
    public DateTime At { get; init; } = DateTime.UtcNow;
    public Severity Worst => Findings.Count == 0 ? Severity.Ok : Findings.Max(f => f.Severity);
    /// <summary>100 with nothing found; criticals cost 25, warnings 8, notes 1.</summary>
    public int Score => Math.Max(0, 100 - Findings.Sum(f => f.Severity switch { Severity.Critical => 25, Severity.Warning => 8, Severity.Info => 1, _ => 0 }));
}

public sealed record CheckOptions(int LogHours = 24, bool Network = true, DateTime? LastBackup = null);

/// <summary>Looks at a server the way an experienced administrator would: is it up, is there room, is it safe, does the log say something.</summary>
public static class Checks
{
    public static async Task<CheckResult> RunAsync(ITarget t, string serverName, Installation? i, CheckOptions o, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        var findings = new List<Finding>();
        progress?.Report("Reading the system");
        var profile = await Profiler.RunAsync(t, i, ct);
        progress?.Report("Reading the log");
        var (app, auth) = await Logs.CollectAsync(t, i, o.LogHours, ct);
        var logs = Logs.Analyze(app, auth, o.LogHours);
        if (i is null) findings.Add(new("no-installation", Severity.Info, Area.Availability, "No Bagus ERP found", "None of the places the install scripts use has an installation. Give the folder of the program on this server, or install it."));
        else
        {
            Availability(i, profile, findings);
            progress?.Report("Checking the settings");
            await ConfigurationAsync(t, i, profile, findings, ct);
            if (o.Network) { progress?.Report("Checking certificates and versions"); await NetworkAsync(i, profile, findings, ct); }
            Backups(o.LastBackup, findings);
        }
        Capacity(profile, findings);
        await SshAsync(t, findings, ct);
        LogFindings(logs, findings);
        return new CheckResult { Server = serverName, Installation = i, Profile = profile, Logs = logs, Findings = [.. findings.OrderByDescending(f => f.Severity).ThenBy(f => f.Area)] };
    }

    private static void Availability(Installation i, SystemProfile p, List<Finding> f)
    {
        if (p.ServiceState is not ("active" or "Running"))
            f.Add(new("service-down", Severity.Critical, Area.Availability, "Bagus ERP is not running", $"The service is '{p.ServiceState}'. Nobody can work until it runs again.", "restart-service"));
        else if (p.HealthStatus != 200)
            f.Add(new("health-failing", Severity.Critical, Area.Availability, "Bagus ERP does not answer as healthy", $"{i.LocalUrl}/health/ready answered {(p.HealthStatus == 0 ? "nothing" : p.HealthStatus.ToString())}. Usually the database cannot be reached; the log says why.", "restart-service"));
        else if (p.HealthMs > 2000)
            f.Add(new("health-slow", Severity.Warning, Area.Availability, "Bagus ERP answers slowly", $"The health check took {p.HealthMs:N0} ms. More than 2 seconds means the database or the server is overloaded."));
        if (i.Kind != InstallKind.Docker && p.Runtimes.Count == 0)
            f.Add(new("no-runtime", Severity.Warning, Area.Configuration, "No ASP.NET Core runtime found", "The program needs the ASP.NET Core 10 runtime. Running the install script again installs it."));
    }

    private static void Capacity(SystemProfile p, List<Finding> f)
    {
        foreach (var d in p.Disks.Where(d => d.Percent >= 80))
            f.Add(new($"disk-{d.Mount}", d.Percent >= 90 ? Severity.Critical : Severity.Warning, Area.Capacity, $"Disk {d.Mount} is {d.Percent:N0}% full",
                $"{Bytes(d.Size - d.Used)} free of {Bytes(d.Size)}. A full disk stops the database and the backups.", "clean-logs"));
        if (p.MemoryTotal > 0 && p.MemoryUsedPercent >= 90)
            f.Add(new("memory", Severity.Warning, Area.Capacity, $"Memory is {p.MemoryUsedPercent:N0}% used", $"{Bytes(p.MemoryAvailable)} available of {Bytes(p.MemoryTotal)}. Bagus ERP wants at least 1 GB for itself."));
        if (p.LoadIsPercent ? p.Load >= 90 : p.Cpus > 0 && p.Load > p.Cpus * 2)
            f.Add(new("load", Severity.Warning, Area.Capacity, "The processor is overloaded", $"{p.LoadText} on {p.Cpus} processors."));
    }

    private static async Task ConfigurationAsync(ITarget t, Installation i, SystemProfile p, List<Finding> f, CancellationToken ct)
    {
        if (i.Kind == InstallKind.Docker) return;
        var environment = i.Get("ASPNETCORE_ENVIRONMENT") ?? "Production";
        if (!environment.Equals("Production", StringComparison.OrdinalIgnoreCase))
            f.Add(new("not-production", Severity.Warning, Area.Configuration, $"Running in {environment} mode", "Development mode shows inner details of errors and turns off protections. Servers run in Production.", "set-production"));
        if (i.Demo)
            f.Add(new("demo", Severity.Info, Area.Configuration, "The demo is switched on", "This installation holds sample data and demo users with a known password. Use it to try things, not for real work."));
        if (i.Get("Setup__AdminPassword") is not null)
            f.Add(new("setup-password", Severity.Warning, Area.Security, "The first admin password is still in the settings", "It was only needed for the first start. Anyone who reads the settings file knows a password that may still work.", "remove-setup-password"));
        if (i.Get("Plugins__AllowUpload") is "true" or "True")
            f.Add(new("plugin-upload", Severity.Warning, Area.Security, "Plugins can be installed over the network", "An administrator account can then put code on the server. Turn it on only while installing a plugin."));
        if (i.BaseUrl is { } url && url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !url.Contains("localhost"))
            f.Add(new("no-https", Severity.Critical, Area.Security, "Bagus ERP is reached without HTTPS", $"{url} sends passwords and data in the clear. Put a reverse proxy with a certificate in front (the Linux install script does it with --domain)."));
        var port = new Uri(i.LocalUrl).Port;
        if (p.Listening.Any(l => (l.StartsWith("0.0.0.0:") || l.StartsWith("*:") || l.StartsWith("[::]:") || l.StartsWith("*.")) && (l.EndsWith(":" + port) || l.EndsWith("." + port))))
            f.Add(new("open-port", Severity.Warning, Area.Security, $"Port {port} is open to the network", "Bagus ERP itself speaks plain HTTP. It should listen on 127.0.0.1 only, with HTTPS in front.", "bind-localhost"));
        if (t.Os != OsKind.Windows && i.SettingsPath.Length > 0)
        {
            var mode = (await t.RunAsync($"stat -c %a {t.Quote(i.SettingsPath)} 2>/dev/null || stat -f %Lp {t.Quote(i.SettingsPath)}", ct: ct)).Output.Trim();
            if (mode.Length >= 3 && mode[^2..] != "00")
                f.Add(new("settings-readable", Severity.Critical, Area.Security, "Other users can read the settings", $"{i.SettingsPath} has mode {mode}; it holds the database password. It should be 600.", "tighten-settings"));
        }
        if (i.Provider.Equals("Sqlite", StringComparison.OrdinalIgnoreCase) && !i.Demo)
            f.Add(new("sqlite", Severity.Warning, Area.Configuration, "SQLite is used outside a demo", "SQLite is for trying Bagus ERP. Move to PostgreSQL or SQL Server before real work grows: the Move tab copies everything to a new server."));
    }

    private static async Task NetworkAsync(Installation i, SystemProfile p, List<Finding> f, CancellationToken ct)
    {
        if (i.BaseUrl is { } url && url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Host != "localhost")
        {
            try
            {
                using var tcp = new TcpClient();
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct); limit.CancelAfter(TimeSpan.FromSeconds(10));
                await tcp.ConnectAsync(u.Host, u.Port, limit.Token);
                X509Certificate2? cert = null;
                await using var ssl = new SslStream(tcp.GetStream(), false, (_, c, _, _) => { cert = c is null ? null : new X509Certificate2(c); return true; });
                await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = u.Host }, limit.Token);
                if (cert is { } c && c.NotAfter.ToUniversalTime() - DateTime.UtcNow is var left && left < TimeSpan.FromDays(21))
                    f.Add(new("certificate", left < TimeSpan.FromDays(7) ? Severity.Critical : Severity.Warning, Area.Security, "The HTTPS certificate expires soon",
                        $"The certificate of {u.Host} ends on {c.NotAfter:yyyy-MM-dd}. Check that the automatic renewal of Caddy, Certbot or your provider works."));
            }
            catch (Exception e) when (e is SocketException or IOException or OperationCanceledException or System.Security.Authentication.AuthenticationException)
            {
                f.Add(new("https-unreachable", Severity.Info, Area.Availability, "The public address could not be checked", $"{url} did not answer from this computer: {e.Message}"));
            }
        }
        var latest = await Releases.LatestAsync(ct);
        if (latest is not null && i.Version.Length > 0 && Version.TryParse(latest, out var l) && Version.TryParse(i.Version, out var v) && v < l)
            f.Add(new("update", Severity.Info, Area.Updates, $"Bagus ERP {latest} is out", $"This server runs {i.Version}. Read the changelog, make a backup, then run the install script again to update."));
        var runtime = await Releases.LatestAspNetCoreAsync(ct);
        var installed = p.Runtimes.Select(r => r.Split(' ').Last()).Where(r => r.StartsWith("10.")).Select(r => Version.TryParse(r, out var x) ? x : null).OfType<Version>().DefaultIfEmpty().Max();
        if (runtime is not null && installed is not null && Version.TryParse(runtime, out var newest) && installed < newest)
            f.Add(new("runtime-update", Severity.Warning, Area.Updates, $"ASP.NET Core {runtime} has security fixes", $"This server has {installed}. Monthly .NET updates close security holes.", "update-runtime"));
    }

    private static void Backups(DateTime? last, List<Finding> f)
    {
        if (last is null) f.Add(new("no-backup", Severity.Warning, Area.Backup, "No backup made with the toolbox", "Make one now and keep a copy on another computer."));
        else if (DateTime.UtcNow - last > TimeSpan.FromDays(7)) f.Add(new("old-backup", Severity.Warning, Area.Backup, "The last backup is more than a week old", $"Made on {last:yyyy-MM-dd}."));
    }

    private static async Task SshAsync(ITarget t, List<Finding> f, CancellationToken ct)
    {
        if (t.Os == OsKind.Windows) return;
        var config = (await t.RunAsync("sshd -T 2>/dev/null | grep -Ei '^(permitrootlogin|passwordauthentication) ' || true", ct: ct)).Output.ToLowerInvariant();
        if (config.Contains("permitrootlogin yes"))
            f.Add(new("ssh-root", Severity.Warning, Area.Security, "SSH lets root sign in with a password", "Attackers try root first. Sign in as a normal user and use sudo.", "harden-ssh"));
        if (config.Contains("passwordauthentication yes"))
            f.Add(new("ssh-password", Severity.Info, Area.Security, "SSH accepts passwords", "Keys are much harder to guess. Once your key works, passwords can be turned off.", "harden-ssh"));
    }

    private static void LogFindings(LogReport r, List<Finding> f)
    {
        var fatal = r.Groups.Where(g => g.Level == "FTL").Sum(g => g.Count);
        if (fatal > 0) f.Add(new("log-fatal", Severity.Critical, Area.Logs, $"{fatal} fatal errors in the log", r.Groups.First(g => g.Level == "FTL").Example));
        if (r.Errors > 0) f.Add(new("log-errors", r.Errors > 100 ? Severity.Warning : Severity.Info, Area.Logs, $"{r.Errors} errors in {r.Hours} hours", $"Most frequent: {r.Groups.FirstOrDefault(g => g.Level == "ERR")?.Pattern ?? "-"}"));
        foreach (var (hour, count, usual) in Logs.Spikes(r))
            f.Add(new($"spike-{hour:yyyyMMddHH}", Severity.Warning, Area.Logs, $"Unusual burst of problems at {hour:yyyy-MM-dd HH}:00 UTC", $"{count} warnings and errors in that hour, where {usual} is usual."));
        foreach (var a in r.RefusedSignIns.Where(a => a.Count >= 20))
            f.Add(new($"signin-{a.Address}", a.Count >= 200 ? Severity.Critical : Severity.Warning, Area.Security, $"{a.Count} refused sign-ins from {a.Address}", "Someone may be guessing passwords. Bagus ERP locks accounts after five tries; block the address at the firewall if it goes on."));
        var ssh = r.FailedSsh.Sum(a => a.Count);
        if (ssh >= 50)
            f.Add(new("ssh-attack", ssh >= 1000 ? Severity.Critical : Severity.Warning, Area.Security, $"{ssh} failed SSH sign-ins", $"Mostly from {string.Join(", ", r.FailedSsh.Take(3).Select(a => $"{a.Address} ({a.Count})"))}. Use keys only and a tool such as fail2ban.", "harden-ssh"));
    }

    public static string Bytes(long b) => b switch { >= 1L << 30 => $"{b / (double)(1L << 30):N1} GB", >= 1L << 20 => $"{b / (double)(1L << 20):N0} MB", >= 1L << 10 => $"{b / 1024.0:N0} KB", _ => $"{b} B" };
}

/// <summary>Newest versions, asked from GitHub and Microsoft. Without a network there is simply no answer.</summary>
public static class Releases
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10), DefaultRequestHeaders = { { "User-Agent", "BagusToolbox" } } };

    public static async Task<string?> LatestAsync(CancellationToken ct)
    {
        try { return System.Text.Json.Nodes.JsonNode.Parse(await Http.GetStringAsync("https://api.github.com/repos/DotNetVibeCoderz/Vibe_ERP/releases/latest", ct))?["tag_name"]?.ToString().Replace("bagus-erp-v", ""); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException) { return null; }
    }

    public static async Task<string?> LatestAspNetCoreAsync(CancellationToken ct)
    {
        try { return System.Text.Json.Nodes.JsonNode.Parse(await Http.GetStringAsync("https://dotnetcli.blob.core.windows.net/dotnet/release-metadata/10.0/releases.json", ct))?["latest-runtime"]?.ToString(); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException) { return null; }
    }
}
