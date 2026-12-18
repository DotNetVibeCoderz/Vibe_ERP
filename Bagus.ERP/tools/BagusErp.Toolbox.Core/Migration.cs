using System.Formats.Tar;
using System.IO.Compression;
using System.Reflection;

namespace BagusErp.Toolbox;

public enum TargetDatabase { SameKind, NewPostgreSql, Existing }

/// <param name="Database">SameKind keeps SQLite as SQLite; NewPostgreSql installs PostgreSQL on the new server (Linux, macOS); Existing uses <paramref name="Connection"/>.</param>
/// <param name="Domain">Public name on the new server; on Linux it gets HTTPS with Caddy.</param>
public sealed record MoveOptions(TargetDatabase Database = TargetDatabase.SameKind, string? Provider = null, string? Connection = null, string? Domain = null, string? BackupPassword = null, string? WorkFolder = null);

public sealed record Step(string Title, bool Ok, string Detail);

/// <summary>
/// Moving Bagus ERP to a new server: the same program is installed there with the install script, then the database, the sign-in keys,
/// the files and the business settings follow. Copying data to a server that already runs Bagus ERP keeps it in step with the first one.
/// </summary>
public static class Migration
{
    public static async Task<List<Step>> MoveAsync(ITarget source, Installation from, ITarget target, MoveOptions o, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        var steps = new List<Step>();
        var work = o.WorkFolder ?? Directory.CreateTempSubdirectory("bagus-move-").FullName;
        if (from.Kind == InstallKind.Docker) throw new ToolboxException("Moving a Docker installation: run the Docker install script on the new server, then use Copy data.");
        if (from.Provider.Equals("SqlServer", StringComparison.OrdinalIgnoreCase) && o.Database != TargetDatabase.Existing) throw new ToolboxException("For SQL Server, give the connection of the database on the new side.");
        if ((from.Provider.Equals("MySql", StringComparison.OrdinalIgnoreCase) || from.Provider.Equals("MariaDb", StringComparison.OrdinalIgnoreCase)) && o.Database != TargetDatabase.Existing) throw new ToolboxException("For MySQL or MariaDB, give the connection of the database on the new side.");
        if (o.Database == TargetDatabase.NewPostgreSql && target.Os == OsKind.Windows) throw new ToolboxException("PostgreSQL is installed by the toolbox on Linux and macOS only; on Windows give an existing database.");

        progress?.Report("Making a backup of the old server");
        var backup = await Backups.CreateAsync(source, from, work, o.BackupPassword, progress, ct);
        steps.Add(new("Backup of the old server", true, $"{Path.GetFileName(backup.Path)}, {Checks.Bytes(backup.Size)}"));

        progress?.Report("Packing the program");
        var package = Path.Combine(work, $"bagus-erp-host-{from.Version}.zip");
        await PackageAsync(source, from, package, ct);
        steps.Add(new("Program of the old server packed", true, $"version {from.Version}"));

        progress?.Report("Installing on the new server");
        var remote = target.Temp("bagus-erp-host.zip");
        await using (var f = File.OpenRead(package)) await target.UploadAsync(f, remote, ct);
        var output = await InstallAsync(target, remote, from, o, ct);
        steps.Add(new("Installed on the new server", true, Last(output)));

        var to = await Installation.FindAsync(target, ct: ct) ?? throw new ToolboxException("The new installation was not found after the install script ran.");
        progress?.Report("Bringing over the data");
        var restored = await Backups.RestoreAsync(target, to, backup.Path, o.BackupPassword, settings: true, progress, ct);
        steps.Add(new("Data and settings brought over", true, string.Join("; ", restored)));
        // The demo switch follows the old server: the install script may have set it for SQLite.
        if (to.Demo != from.Demo) { await to.SetAsync(target, "Demo__Enabled", from.Demo ? "true" : "false", ct); await target.RunAsync(Backups.Root(target, to, Fixes.All[0].Plan(new(target, to, false))), ct: ct); }
        if (o.Domain is { Length: > 0 } d) await to.SetAsync(target, "App__BaseUrl", $"https://{d}", ct);

        progress?.Report("Checking the new server");
        steps.Add(await VerifyAsync(target, to, from.Version, ct));
        return steps;
    }

    /// <summary>Copies the data of one installation over another that already runs (for a standby server or a test copy).</summary>
    public static async Task<List<Step>> CopyDataAsync(ITarget source, Installation from, ITarget target, Installation to, string? password, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        var steps = new List<Step>();
        var work = Directory.CreateTempSubdirectory("bagus-copy-").FullName;
        try
        {
            var backup = await Backups.CreateAsync(source, from, work, password, progress, ct);
            steps.Add(new("Backup of the source", true, Checks.Bytes(backup.Size)));
            var restored = await Backups.RestoreAsync(target, to, backup.Path, password, settings: false, progress, ct);
            steps.Add(new("Restored on the target", true, string.Join("; ", restored)));
            steps.Add(await VerifyAsync(target, to, from.Version, ct));
        }
        finally { Directory.Delete(work, true); }
        return steps;
    }

    private static string Last(string text) => text.Split('\n', StringSplitOptions.RemoveEmptyEntries).LastOrDefault(l => l.Contains("running", StringComparison.OrdinalIgnoreCase))?.Trim() ?? "done";

    /// <summary>The program folder of the old server as a zip, the form the install scripts take with --package.</summary>
    private static async Task PackageAsync(ITarget source, Installation from, string zip, CancellationToken ct)
    {
        var archive = source.Temp("bagus-erp-app.tgz");
        if (source.Os == OsKind.Windows)
        {
            var remoteZip = source.Temp("bagus-erp-app.zip");
            await source.MustAsync($"Compress-Archive -Path (Get-ChildItem {source.Quote(from.AppDir)} | Where-Object Name -ne 'App_Data').FullName -DestinationPath {remoteZip} -Force", TimeSpan.FromMinutes(10), ct);
            await using var f = File.Create(zip);
            await source.DownloadAsync(remoteZip, f, ct);
            await source.RunAsync($"Remove-Item {remoteZip}", ct: ct);
            return;
        }
        await source.MustAsync($"tar czf {archive} -C {source.Quote(from.AppDir)} --exclude=./App_Data .", TimeSpan.FromMinutes(10), ct);
        var tgz = zip + ".tgz";
        await using (var f = File.Create(tgz)) await source.DownloadAsync(archive, f, ct);
        await source.RunAsync($"rm -f {archive}", ct: ct);
        await using (var input = File.OpenRead(tgz))
        await using (var gz = new GZipStream(input, CompressionMode.Decompress))
        await using (var tar = new TarReader(gz))
        using (var output = ZipFile.Open(zip, ZipArchiveMode.Create))
            while (await tar.GetNextEntryAsync(cancellationToken: ct) is { } e)
            {
                var name = e.Name.TrimStart('.', '/');
                if (e.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile) || name.Length == 0 || e.DataStream is null) continue;
                await using var w = output.CreateEntry(name, CompressionLevel.Fastest).Open();
                await e.DataStream.CopyToAsync(w, ct);
            }
        File.Delete(tgz);
    }

    public static string Script(string name)
    {
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Install." + name) ?? throw new ToolboxException($"The install script {name} is missing from the toolbox.");
        return new StreamReader(s).ReadToEnd();
    }

    private static async Task<string> InstallAsync(ITarget target, string package, Installation from, MoveOptions o, CancellationToken ct)
    {
        string? provider = from.Provider, connection = o.Connection;
        if (o.Database == TargetDatabase.Existing) provider = o.Provider ?? from.Provider;
        if (target.Os == OsKind.Windows)
        {
            var script = target.Temp("install-windows.ps1");
            await target.WriteTextAsync(script, Script("install-windows.ps1"), ct);
            var db = from.SqliteFile is not null && o.Database == TargetDatabase.SameKind ? "-Demo" : $"-Database {provider} -Connection {target.Quote(connection ?? "")}";
            return await target.MustAsync($"& {script} -Package {package} {db} -Company {target.Quote(from.Get("Setup__CompanyName") ?? "My Company")}", TimeSpan.FromMinutes(20), ct);
        }
        var name = target.Os == OsKind.MacOs ? "install-macos.sh" : "install-linux.sh";
        var path = target.Temp(name);
        await target.WriteTextAsync(path, Script(name), ct);
        var args = o.Database switch
        {
            TargetDatabase.NewPostgreSql => "--with-postgres",
            TargetDatabase.Existing => $"--database {provider} --connection {target.Quote(connection ?? "")}",
            _ when from.SqliteFile is not null => "--demo",
            _ => "--with-postgres"
        };
        if (o.Domain is { Length: > 0 } d && target.Os == OsKind.Linux) args += $" --domain {target.Quote(d)}";
        var company = target.Quote(from.Get("Setup__CompanyName") ?? "My Company");
        return await target.MustAsync($"sudo -n bash {path} --package {package} {args} --company {company} && rm -f {path} {package}", TimeSpan.FromMinutes(20), ct);
    }

    private static async Task<Step> VerifyAsync(ITarget target, Installation to, string version, CancellationToken ct)
    {
        for (var tries = 0; tries < 60; tries++)
        {
            var p = await Profiler.RunAsync(target, to, ct);
            if (p.HealthStatus == 200)
            {
                var found = await Installation.FindAsync(target, to.Kind == InstallKind.Folder ? to.AppDir : null, to.Kind == InstallKind.Folder ? to.SettingsPath : null, ct);
                var same = found?.Version == version;
                return new("The new server answers", same, same ? $"Healthy, version {version}, in {p.HealthMs:N0} ms" : $"Healthy, but it runs {found?.Version} instead of {version}");
            }
            await Task.Delay(TimeSpan.FromSeconds(3), ct);
        }
        return new("The new server answers", false, "It did not become healthy within three minutes; check its log in the Logs tab.");
    }
}
