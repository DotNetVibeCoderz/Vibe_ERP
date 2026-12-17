using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace BagusErp.Toolbox;

public enum InstallKind { LinuxService, MacService, WindowsService, Docker, Folder }

/// <summary>
/// A Bagus ERP found on a computer: where the program, the settings and the data are, and how it is run. The install scripts put things
/// in known places, so these are looked for first; a folder can also be given by hand.
/// </summary>
public sealed partial class Installation
{
    public required InstallKind Kind { get; init; }
    public required string AppDir { get; init; }
    public required string SettingsPath { get; init; }
    public required string DataDir { get; init; }
    public string? ServiceName { get; init; }
    /// <summary>For Docker: the folder with compose.yaml.</summary>
    public string? ComposeDir { get; init; }
    public Dictionary<string, string> Settings { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public string Version { get; set; } = "";

    public string Provider => Get("Database__Provider") ?? (Kind == InstallKind.Docker ? "PostgreSql" : "Sqlite");
    public string? Connection => Get("ConnectionStrings__Default");
    public string? BaseUrl => Get("App__BaseUrl");
    public string LocalUrl => Get("ASPNETCORE_URLS")?.Split(';')[0].Replace("0.0.0.0", "127.0.0.1").Replace("+", "127.0.0.1").Replace("*", "127.0.0.1") ?? (Kind == InstallKind.Docker ? "https://localhost" : "http://127.0.0.1:5080");
    public bool Demo => Get("Demo__Enabled") is "true" or "True";
    public string? Get(string key) => Settings.TryGetValue(key, out var v) && v.Length > 0 ? v : Settings.TryGetValue(key.Replace("__", ":"), out var w) && w.Length > 0 ? w : null;

    /// <summary>The SQLite file, when the database is SQLite.</summary>
    public string? SqliteFile => Provider.Equals("Sqlite", StringComparison.OrdinalIgnoreCase)
        ? (Connection is { } c && ConnectionPart(c, "Data Source") is { } file ? file : Path.Combine(AppDir, "App_Data", "bagus.db").Replace('\\', '/'))
        : null;

    /// <summary>One part of a connection string, such as Host or Password.</summary>
    public static string? ConnectionPart(string connection, params string[] names) =>
        connection.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split('=', 2)).Where(p => p.Length == 2)
            .FirstOrDefault(p => names.Any(n => p[0].Trim().Equals(n, StringComparison.OrdinalIgnoreCase)))?[1].Trim();

    /// <summary>The settings without their secrets, for a report or for the AI.</summary>
    public Dictionary<string, string> SafeSettings() => Settings.ToDictionary(s => s.Key, s => Secret(s.Key) ? "•••" : s.Key.Contains("ConnectionStrings", StringComparison.OrdinalIgnoreCase) ? PasswordPart().Replace(s.Value, "$1•••") : s.Value);
    public static bool Secret(string key) => Regex.IsMatch(key, "Password|Secret|ApiKey|Token|Key$", RegexOptions.IgnoreCase) && !key.Contains("Path", StringComparison.OrdinalIgnoreCase);
    [GeneratedRegex(@"((?:Password|Pwd)\s*=)[^;]*", RegexOptions.IgnoreCase)] private static partial Regex PasswordPart();

    public static Dictionary<string, string> ParseEnv(string text) =>
        text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith('#') && l.Contains('='))
            .Select(l => l.Split('=', 2)).GroupBy(p => p[0].Trim()).ToDictionary(g => g.Key, g => g.Last()[1].Trim().Trim('"'), StringComparer.OrdinalIgnoreCase);

    public static Dictionary<string, string> ParseJson(string text) =>
        (JsonNode.Parse(text) as JsonObject ?? []).Where(p => p.Value is JsonValue).ToDictionary(p => p.Key, p => p.Value!.ToString(), StringComparer.OrdinalIgnoreCase);

    /// <summary>Looks in the places the install scripts use, or in the folder given for this server.</summary>
    public static async Task<Installation?> FindAsync(ITarget t, string? appDir = null, string? settingsPath = null, CancellationToken ct = default)
    {
        Installation? found = null;
        if (appDir is { Length: > 0 })
            found = new Installation { Kind = InstallKind.Folder, AppDir = appDir, SettingsPath = settingsPath ?? "", DataDir = Path.Combine(appDir, "App_Data").Replace('\\', '/') };
        else if (t.Os == OsKind.Windows)
        {
            if ((await t.RunAsync("Test-Path \"$env:ProgramData\\BagusERP\\settings.json\"", ct: ct)).Output.Trim() == "True")
            {
                var programData = (await t.MustAsync("$env:ProgramData", ct: ct)).Trim();
                var programFiles = (await t.MustAsync("$env:ProgramFiles", ct: ct)).Trim();
                found = new Installation { Kind = InstallKind.WindowsService, AppDir = $"{programFiles}\\BagusERP", SettingsPath = $"{programData}\\BagusERP\\settings.json", DataDir = $"{programData}\\BagusERP", ServiceName = "BagusERP" };
            }
        }
        else
        {
            var probe = await t.RunAsync("""
                for f in /etc/bagus-erp.env /usr/local/var/bagus-erp/settings.env; do [ -f "$f" ] && echo "service $f"; done
                for d in /root/bagus-erp /home/*/bagus-erp /Users/*/bagus-erp "$HOME/bagus-erp"; do [ -f "$d/.env" ] && [ -f "$d/source/deploy/docker/compose.yaml" ] && echo "docker $d"; done
                true
                """, ct: ct);
            var lines = probe.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (lines.FirstOrDefault(l => l.StartsWith("service ")) is { } s)
            {
                var file = s[8..];
                found = file == "/etc/bagus-erp.env"
                    ? new Installation { Kind = InstallKind.LinuxService, AppDir = "/opt/bagus-erp", SettingsPath = file, DataDir = "/var/lib/bagus-erp", ServiceName = "bagus-erp" }
                    : new Installation { Kind = InstallKind.MacService, AppDir = "/usr/local/bagus-erp", SettingsPath = file, DataDir = "/usr/local/var/bagus-erp", ServiceName = "com.gravicode.bagus-erp" };
            }
            else if (lines.FirstOrDefault(l => l.StartsWith("docker ")) is { } d)
            {
                var dir = d[7..];
                found = new Installation { Kind = InstallKind.Docker, AppDir = $"{dir}/source", SettingsPath = $"{dir}/.env", DataDir = "/data", ComposeDir = $"{dir}/source/deploy/docker" };
            }
        }
        if (found is null) return null;
        if (found.SettingsPath.Length > 0 && await ReadSettingsAsync(t, found.SettingsPath, ct) is { } read)
            foreach (var (k, v) in found.SettingsPath.EndsWith(".json") ? ParseJson(read) : ParseEnv(read)) found.Settings[k] = v;
        if (found.Kind == InstallKind.Docker) found.Settings["Database__Provider"] = "PostgreSql";
        found.Version = await VersionAsync(t, found, ct);
        return found;
    }

    /// <summary>
    /// The settings file. On Linux and macOS the install scripts give it to root with mode 600, because it holds the database password:
    /// an administrator account reads it with sudo, without a password prompt (sudo -n), or not at all.
    /// </summary>
    private static async Task<string?> ReadSettingsAsync(ITarget t, string path, CancellationToken ct)
    {
        var q = t.Quote(path);
        var r = await t.RunAsync(t.Os == OsKind.Windows ? $"Get-Content -Raw {q}" : $"cat {q} 2>/dev/null || sudo -n cat {q}", ct: ct);
        return r.Ok ? r.Output : null;
    }

    private static async Task WriteSettingsAsync(ITarget t, string path, string text, CancellationToken ct)
    {
        if (t.Os == OsKind.Windows) { await t.WriteTextAsync(path, text, ct); return; }
        // Written over the old file, so that its owner and mode stay.
        var temp = t.Temp($"bagus-settings-{Guid.NewGuid():N}");
        await t.WriteTextAsync(temp, text, ct);
        var copy = $"cat {t.Quote(temp)} > {t.Quote(path)}";
        await t.MustAsync($"{{ {copy} 2>/dev/null || sudo -n sh -c {t.Quote(copy)}; }}; status=$?; rm -f {t.Quote(temp)}; exit $status", ct: ct);
    }

    /// <summary>The version in the deps file of the web host, which every release carries.</summary>
    private static async Task<string> VersionAsync(ITarget t, Installation i, CancellationToken ct)
    {
        var path = i.Kind == InstallKind.Docker ? $"{i.AppDir}/Directory.Build.props" : (t.Os == OsKind.Windows ? $"{i.AppDir}\\BagusErp.Web.deps.json" : $"{i.AppDir}/BagusErp.Web.deps.json");
        var r = await t.RunAsync(t.Os == OsKind.Windows ? $"Get-Content -Raw {t.Quote(path)}" : $"cat {t.Quote(path)} 2>/dev/null", ct: ct);
        var m = Regex.Match(r.Output, i.Kind == InstallKind.Docker ? "<Version>([^<]+)</Version>" : "\"BagusErp\\.Web/([0-9][^\"]*)\"");
        return m.Success ? m.Groups[1].Value : "";
    }

    /// <summary>Changes one setting where it is kept. Windows services also get it in their environment.</summary>
    public async Task SetAsync(ITarget t, string key, string? value, CancellationToken ct = default)
    {
        if (value is null) Settings.Remove(key); else Settings[key] = value;
        if (SettingsPath.EndsWith(".json"))
            await WriteSettingsAsync(t, SettingsPath, JsonSerializer.Serialize(Settings, Json.Options), ct);
        else
        {
            var text = await ReadSettingsAsync(t, SettingsPath, ct) ?? throw new ToolboxException($"{SettingsPath} cannot be read.");
            var lines = text.Replace("\r", "").Split('\n').Where(l => !l.StartsWith(key + "=", StringComparison.Ordinal)).ToList();
            while (lines.Count > 0 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
            if (value is not null) lines.Add($"{key}={value}");
            await WriteSettingsAsync(t, SettingsPath, string.Join('\n', lines) + "\n", ct);
        }
        if (Kind == InstallKind.WindowsService)
            await t.MustAsync($$"""
                $s = Get-Content -Raw {{t.Quote(SettingsPath)}} | ConvertFrom-Json
                $e = @("ASPNETCORE_CONTENTROOT={{AppDir}}") + ($s.PSObject.Properties | ForEach-Object { "$($_.Name)=$($_.Value)" })
                Set-ItemProperty "HKLM:\SYSTEM\CurrentControlSet\Services\{{ServiceName}}" -Name Environment -Type MultiString -Value $e
                """, ct: ct);
    }
}
