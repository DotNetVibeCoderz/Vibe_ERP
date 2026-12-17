namespace BagusErp.Toolbox;

public enum Risk { Low, Medium, High }

public sealed record FixContext(ITarget Target, Installation? Installation, bool ConnectedWithKey);

/// <summary>A repair the toolbox knows how to make. Only these are ever run: the AI may suggest one by its id, never a command of its own.</summary>
public sealed class Fix
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public required string Explain { get; init; }
    public required Risk Risk { get; init; }
    public required Func<FixContext, string?> NotPossible { get; init; }
    /// <summary>What would be done, in words and commands, for a dry run.</summary>
    public required Func<FixContext, string> Plan { get; init; }
    public required Func<FixContext, CancellationToken, Task<string>> RunAsync { get; init; }
}

public sealed record FixOutcome(string Id, bool Applied, string Output);

public static class Fixes
{
    private static string? NeedsService(FixContext c) => c.Installation is null ? "No Bagus ERP was found on this server." : null;

    private static string Restart(FixContext c) => c.Installation!.Kind switch
    {
        InstallKind.LinuxService => $"systemctl restart {c.Installation.ServiceName}",
        InstallKind.MacService => $"launchctl kickstart -k system/{c.Installation.ServiceName}",
        InstallKind.WindowsService => $"Restart-Service {c.Installation.ServiceName}",
        InstallKind.Docker => $"cd {c.Target.Quote(c.Installation.ComposeDir!)} && docker compose restart web worker",
        _ => "echo 'This installation is not run as a service; start it again yourself.'"
    };

    private static string Sudo(FixContext c, string command) => c.Target.Os == OsKind.Windows || c.Target.IsLocal && Environment.UserName == "root" ? command : $"sudo -n sh -c {c.Target.Quote(command)}";

    private static async Task<string> SettingAsync(FixContext c, string key, string? value, bool restart, CancellationToken ct)
    {
        await c.Installation!.SetAsync(c.Target, key, value, ct);
        return $"{key} {(value is null ? "removed" : "set")}." + (restart ? "\n" + await c.Target.MustAsync(Sudo(c, Restart(c)), ct: ct) : "");
    }

    public static readonly IReadOnlyList<Fix> All =
    [
        new()
        {
            Id = "restart-service", Title = "Restart Bagus ERP", Risk = Risk.Low,
            Explain = "Stops and starts the service. People are signed out for a few seconds.",
            NotPossible = NeedsService, Plan = c => Restart(c),
            RunAsync = async (c, ct) => await c.Target.MustAsync(Sudo(c, Restart(c)), TimeSpan.FromMinutes(3), ct)
        },
        new()
        {
            Id = "tighten-settings", Title = "Let only the service read the settings", Risk = Risk.Low,
            Explain = "Sets the settings file to mode 600, so other accounts cannot read the database password.",
            NotPossible = c => NeedsService(c) ?? (c.Target.Os == OsKind.Windows || c.Installation!.SettingsPath.Length == 0 ? "The settings of Windows installations are protected by their folder." : null),
            Plan = c => $"chmod 600 {c.Target.Quote(c.Installation!.SettingsPath)}",
            RunAsync = async (c, ct) => await c.Target.MustAsync(Sudo(c, $"chmod 600 {c.Target.Quote(c.Installation!.SettingsPath)}"), ct: ct) + "Mode is now 600."
        },
        new()
        {
            Id = "remove-setup-password", Title = "Remove the first admin password from the settings", Risk = Risk.Low,
            Explain = "The password was needed only for the first start; the admin account keeps its current password.",
            NotPossible = c => NeedsService(c) ?? (c.Installation!.Kind is InstallKind.Docker or InstallKind.MacService ? "Change it in the settings file yourself on this kind of installation." : null),
            Plan = c => $"Remove Setup__AdminPassword from {c.Installation!.SettingsPath}",
            RunAsync = (c, ct) => SettingAsync(c, "Setup__AdminPassword", null, false, ct)
        },
        new()
        {
            Id = "set-production", Title = "Run in Production mode", Risk = Risk.Medium,
            Explain = "Sets ASPNETCORE_ENVIRONMENT to Production and restarts. Error pages stop showing inner details; sign-in then needs HTTPS outside the server.",
            NotPossible = c => NeedsService(c) ?? (c.Installation!.Kind is InstallKind.Docker or InstallKind.MacService ? "Change it in the settings file yourself on this kind of installation." : null),
            Plan = c => $"ASPNETCORE_ENVIRONMENT=Production in {c.Installation!.SettingsPath}, then {Restart(c)}",
            RunAsync = (c, ct) => SettingAsync(c, "ASPNETCORE_ENVIRONMENT", "Production", true, ct)
        },
        new()
        {
            Id = "bind-localhost", Title = "Listen on this server only", Risk = Risk.Medium,
            Explain = "Bagus ERP then answers only on 127.0.0.1. Do this when a reverse proxy with HTTPS is in front; without one, nobody else can reach it.",
            NotPossible = c => NeedsService(c) ?? (c.Installation!.Kind is InstallKind.Docker or InstallKind.MacService ? "Change it in the settings file yourself on this kind of installation." : null),
            Plan = c => $"ASPNETCORE_URLS=http://127.0.0.1:{new Uri(c.Installation!.LocalUrl).Port}, then {Restart(c)}",
            RunAsync = (c, ct) => SettingAsync(c, "ASPNETCORE_URLS", $"http://127.0.0.1:{new Uri(c.Installation!.LocalUrl).Port}", true, ct)
        },
        new()
        {
            Id = "clean-logs", Title = "Make room by trimming old system logs", Risk = Risk.Low,
            Explain = "Keeps the last 14 days of the system journal (Linux), or of the Bagus ERP log (macOS), or removes unused Docker build data.",
            NotPossible = c => c.Target.Os == OsKind.Windows ? "Windows trims its event logs by itself." : null,
            Plan = c => CleanCommand(c),
            RunAsync = async (c, ct) => await c.Target.MustAsync(Sudo(c, CleanCommand(c)), TimeSpan.FromMinutes(5), ct)
        },
        new()
        {
            Id = "update-runtime", Title = "Update the ASP.NET Core runtime", Risk = Risk.Medium,
            Explain = "Installs the newest ASP.NET Core 10 runtime with Microsoft's install script, then restarts Bagus ERP.",
            NotPossible = c => NeedsService(c) ?? (c.Installation!.Kind == InstallKind.Docker ? "Containers get the runtime with a new image: run the Docker install script again." : null),
            Plan = c => $"{RuntimeCommand(c)}\n{Restart(c)}",
            RunAsync = async (c, ct) => await c.Target.MustAsync(Sudo(c, RuntimeCommand(c)), TimeSpan.FromMinutes(10), ct) + "\n" + await c.Target.MustAsync(Sudo(c, Restart(c)), TimeSpan.FromMinutes(3), ct)
        },
        new()
        {
            Id = "harden-ssh", Title = "Make SSH sign-in safer", Risk = Risk.High,
            Explain = "Root may sign in only with a key, and passwords are turned off. Done only when this connection itself uses a key, so you cannot lock yourself out; the configuration is tested before SSH reloads.",
            NotPossible = c => c.Target.Os == OsKind.Windows ? "Not for Windows." : !c.ConnectedWithKey ? "Connect with an SSH key first; otherwise turning passwords off would lock you out." : null,
            Plan = c => SshCommand,
            RunAsync = async (c, ct) => await c.Target.MustAsync(Sudo(c, SshCommand), TimeSpan.FromMinutes(2), ct)
        },
    ];

    public static Fix? Find(string id) => All.FirstOrDefault(f => f.Id == id);

    private static string CleanCommand(FixContext c) => c.Installation?.Kind switch
    {
        InstallKind.Docker => "docker builder prune -f && docker image prune -f",
        InstallKind.MacService => $"f={c.Target.Quote(c.Installation.DataDir + "/logs/bagus-erp.log")}; tail -n 200000 \"$f\" > \"$f.tmp\" && mv \"$f.tmp\" \"$f\"",
        _ => "journalctl --vacuum-time=14d"
    };

    private static string RuntimeCommand(FixContext c) => c.Target.Os switch
    {
        OsKind.Windows => "Invoke-WebRequest https://dot.net/v1/dotnet-install.ps1 -OutFile $env:TEMP\\dotnet-install.ps1 -UseBasicParsing; & $env:TEMP\\dotnet-install.ps1 -Channel 10.0 -Runtime aspnetcore -InstallDir (Join-Path $env:ProgramFiles 'dotnet')",
        OsKind.MacOs => "curl -fsSL https://dot.net/v1/dotnet-install.sh | bash -s -- --channel 10.0 --runtime aspnetcore --install-dir /usr/local/share/dotnet",
        _ => "curl -fsSL https://dot.net/v1/dotnet-install.sh | bash -s -- --channel 10.0 --runtime aspnetcore --install-dir /usr/share/dotnet"
    };

    private const string SshCommand = """
        f=/etc/ssh/sshd_config.d/90-bagus-toolbox.conf
        mkdir -p /etc/ssh/sshd_config.d
        printf 'PermitRootLogin prohibit-password\nPasswordAuthentication no\nKbdInteractiveAuthentication no\n' > "$f"
        grep -q '^Include /etc/ssh/sshd_config.d' /etc/ssh/sshd_config || sed -i '1i Include /etc/ssh/sshd_config.d/*.conf' /etc/ssh/sshd_config
        if sshd -t; then (systemctl reload ssh 2>/dev/null || systemctl reload sshd) && echo 'SSH now takes keys only.'; else rm -f "$f"; echo 'The new SSH configuration did not pass its test; nothing changed.' >&2; exit 1; fi
        """;

    /// <summary>Runs a fix, or with <paramref name="dryRun"/> only says what it would do.</summary>
    public static async Task<FixOutcome> ApplyAsync(string id, FixContext c, bool dryRun, CancellationToken ct = default)
    {
        var fix = Find(id) ?? throw new ToolboxException($"There is no fix '{id}'.");
        if (fix.NotPossible(c) is { } why) return new(id, false, why);
        if (dryRun) return new(id, false, fix.Plan(c));
        return new(id, true, await fix.RunAsync(c, ct));
    }
}
