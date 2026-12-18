using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace BagusErp.Toolbox;

public sealed record BackupPart(string Name, long Size, string Sha256);
/// <summary>What a backup holds. Kept as manifest.json in the archive.</summary>
public sealed record BackupManifest(string Format, string Version, string Host, InstallKind Kind, string Provider, string Database, DateTime CreatedAt, bool Demo, List<BackupPart> Parts);
public sealed record BackupInfo(string Path, DateTime At, long Size, string Sha256, bool Encrypted, BackupManifest Manifest);

/// <summary>
/// Backups of a whole installation: the database, the data folder (sign-in keys, attached files, plugins) and the settings. The archive is
/// a zip with a manifest that lists every part with its SHA-256; with a password it is encrypted (AES-256 and HMAC-SHA256, the key from
/// the password with PBKDF2). Keep the password: without it the backup cannot be opened.
/// </summary>
public static class Backups
{
    public const string Format = "bagus-backup-1";
    private const string Magic = "BAGUSBK1";

    private static string Work(ITarget t) => t.Temp("bagus-toolbox-" + Guid.NewGuid().ToString("N")[..8]);
    private static string Join(ITarget t, string dir, string name) => t.Os == OsKind.Windows ? $"{dir}\\{name}" : $"{dir}/{name}";

    public static string ServiceCommand(ITarget t, Installation i, bool start) => i.Kind switch
    {
        InstallKind.LinuxService => $"systemctl {(start ? "start" : "stop")} {i.ServiceName}",
        InstallKind.MacService => start ? $"launchctl kickstart system/{i.ServiceName} 2>/dev/null || launchctl bootstrap system /Library/LaunchDaemons/{i.ServiceName}.plist" : $"launchctl kill TERM system/{i.ServiceName} 2>/dev/null; sleep 3",
        InstallKind.WindowsService => $"{(start ? "Start" : "Stop")}-Service {i.ServiceName}",
        InstallKind.Docker => $"cd {t.Quote(i.ComposeDir!)} && docker compose {(start ? "start" : "stop")} web worker",
        _ => t.Os == OsKind.Windows ? "$null" : "true"
    };

    /// <summary>Service installations belong to root on Linux and macOS; the commands for them go through sudo, which must not ask for a password.</summary>
    public static string Root(ITarget t, Installation i, string command) =>
        t.Os == OsKind.Windows || i.Kind == InstallKind.Folder || t.IsLocal && Environment.UserName == "root" ? command : $"sudo -n sh -c {t.Quote(command)}";

    public static async Task<BackupInfo> CreateAsync(ITarget t, Installation i, string folder, string? password, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        var work = Work(t);
        var stamp = DateTime.UtcNow;
        var local = Directory.CreateTempSubdirectory("bagus-backup-");
        var parts = new List<BackupPart>();
        string database;
        try
        {
            await t.MustAsync(t.Os == OsKind.Windows ? $"New-Item -ItemType Directory -Force {work} | Out-Null" : $"mkdir -p {work} && chmod 700 {work}", ct: ct);
            progress?.Report("Copying the database");
            database = await DumpAsync(t, i, work, ct);
            progress?.Report("Packing the data folder");
            await t.MustAsync(Root(t, i, DataPackCommand(t, i, work)), TimeSpan.FromMinutes(30), ct);
            if (i.SettingsPath.Length > 0)
                await t.MustAsync(Root(t, i, t.Os == OsKind.Windows ? $"Copy-Item {t.Quote(i.SettingsPath)} {Join(t, work, "settings" + Path.GetExtension(i.SettingsPath))}" : $"cp {t.Quote(i.SettingsPath)} {work}/settings{(i.SettingsPath.EndsWith(".json") ? ".json" : ".env")}"), ct: ct);
            // Files made as root must be readable for the download, which runs as the signed-in user.
            if (t.Os != OsKind.Windows && i.Kind != InstallKind.Folder) await t.RunAsync(Root(t, i, $"chown -R {(await t.MustAsync("id -u", ct: ct)).Trim()} {work}"), ct: ct);
            progress?.Report("Bringing the backup here");
            var names = (await t.MustAsync(t.Os == OsKind.Windows ? $"Get-ChildItem {work} | ForEach-Object Name" : $"ls -1 {work}", ct: ct)).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            foreach (var name in names)
            {
                var file = Path.Combine(local.FullName, name);
                await using (var f = File.Create(file)) await t.DownloadAsync(Join(t, work, name), f, ct);
                parts.Add(new(name, new FileInfo(file).Length, Sha(file)));
            }
        }
        finally { await t.RunAsync(Root(t, i, t.Os == OsKind.Windows ? $"Remove-Item -Recurse -Force {work} -ErrorAction SilentlyContinue" : $"rm -rf {work}"), ct: CancellationToken.None); }

        var manifest = new BackupManifest(Format, i.Version, t.Name, i.Kind, i.Provider, database, stamp, i.Demo, parts);
        await File.WriteAllTextAsync(Path.Combine(local.FullName, "manifest.json"), JsonSerializer.Serialize(manifest, Json.Options), ct);
        Directory.CreateDirectory(folder);
        var name0 = $"bagus-backup-{Safe(t.Name)}-{stamp:yyyyMMdd-HHmmss}";
        for (var n = 2; File.Exists(Path.Combine(folder, name0 + ".zip")) || File.Exists(Path.Combine(folder, name0 + ".bagusbackup")); n++) name0 = $"bagus-backup-{Safe(t.Name)}-{stamp:yyyyMMdd-HHmmss}-{n}";
        var zip = Path.Combine(folder, name0 + ".zip");
        ZipFile.CreateFromDirectory(local.FullName, zip, CompressionLevel.Fastest, false);
        local.Delete(true);
        var result = zip;
        if (password is { Length: > 0 })
        {
            progress?.Report("Encrypting");
            result = Path.Combine(folder, name0 + ".bagusbackup");
            await EncryptAsync(zip, result, password, ct);
            File.Delete(zip);
        }
        return new BackupInfo(result, stamp, new FileInfo(result).Length, Sha(result), password is { Length: > 0 }, manifest);
    }

    private static string Safe(string s) => new([.. s.Select(c => char.IsLetterOrDigit(c) || c is '-' or '.' ? c : '-')]);

    public static string Sha(string file)
    {
        using var f = File.OpenRead(file);
        return Convert.ToHexStringLower(SHA256.HashData(f));
    }

    /// <summary>The database as a file in the work folder. Returns its format.</summary>
    private static async Task<string> DumpAsync(ITarget t, Installation i, string work, CancellationToken ct)
    {
        if (i.SqliteFile is { } db)
        {
            // A consistent copy needs the program stopped for a moment.
            await t.MustAsync(Root(t, i, ServiceCommand(t, i, false)), TimeSpan.FromMinutes(2), ct);
            try { await t.MustAsync(Root(t, i, t.Os == OsKind.Windows ? $"Copy-Item {t.Quote(db)} {Join(t, work, "database.sqlite")}" : $"cp {t.Quote(db)} {work}/database.sqlite"), TimeSpan.FromMinutes(30), ct); }
            finally { await t.RunAsync(Root(t, i, ServiceCommand(t, i, true)), TimeSpan.FromMinutes(2), ct); }
            return "sqlite";
        }
        if (i.Provider.Equals("PostgreSql", StringComparison.OrdinalIgnoreCase))
        {
            if (i.Kind == InstallKind.Docker)
            {
                await t.MustAsync($"cd {t.Quote(i.ComposeDir!)} && docker compose exec -T postgres pg_dump -U bagus -d bagus -Fc > {work}/database.pgdump", TimeSpan.FromHours(2), ct);
                return "pgdump";
            }
            var c = i.Connection ?? throw new ToolboxException("The settings have no connection string.");
            string host = Installation.ConnectionPart(c, "Host", "Server") ?? "localhost", port = Installation.ConnectionPart(c, "Port") ?? "5432",
                name = Installation.ConnectionPart(c, "Database") ?? "bagus", user = Installation.ConnectionPart(c, "Username", "User ID", "User") ?? "bagus", pass = Installation.ConnectionPart(c, "Password") ?? "";
            await t.MustAsync(t.Os == OsKind.Windows
                ? $"$env:PGPASSWORD={t.Quote(pass)}; $pg = (Get-Command pg_dump -ErrorAction SilentlyContinue).Source; if (-not $pg) {{ $pg = (Get-ChildItem \"$env:ProgramFiles\\PostgreSQL\\*\\bin\\pg_dump.exe\" | Select-Object -Last 1).FullName }}; if (-not $pg) {{ throw 'pg_dump was not found; install the PostgreSQL client tools.' }}; & $pg -h {host} -p {port} -U {user} -d {name} -Fc -f {Join(t, work, "database.pgdump")}"
                : $"command -v pg_dump >/dev/null || {{ echo 'pg_dump was not found; install the PostgreSQL client (postgresql-client).' >&2; exit 1; }}; PGPASSWORD={t.Quote(pass)} pg_dump -h {t.Quote(host)} -p {port} -U {t.Quote(user)} -d {t.Quote(name)} -Fc -f {work}/database.pgdump",
                TimeSpan.FromHours(2), ct);
            return "pgdump";
        }
        if (i.Provider.Equals("SqlServer", StringComparison.OrdinalIgnoreCase))
        {
            var c = i.Connection ?? throw new ToolboxException("The settings have no connection string.");
            var name = Installation.ConnectionPart(c, "Database", "Initial Catalog") ?? throw new ToolboxException("The connection string names no database.");
            if (t.Os != OsKind.Windows) throw new ToolboxException("Backups of SQL Server are made on Windows servers; on Linux use the backup of SQL Server itself.");
            // SQL Server writes the file itself, into its own backup folder; it is copied from there.
            await t.MustAsync($$"""
                $c = New-Object System.Data.SqlClient.SqlConnection({{t.Quote(c)}}); $c.Open()
                $q = $c.CreateCommand(); $q.CommandTimeout = 0
                $q.CommandText = "SELECT CAST(SERVERPROPERTY('InstanceDefaultBackupPath') AS nvarchar(400))"; $dir = $q.ExecuteScalar()
                $file = Join-Path $dir ('bagus-toolbox-' + [Guid]::NewGuid().ToString('N') + '.bak')
                $q.CommandText = "BACKUP DATABASE [{{name.Replace("]", "]]")}}] TO DISK = N'$file' WITH COPY_ONLY, INIT"; [void]$q.ExecuteNonQuery(); $c.Close()
                Move-Item $file {{Join(t, work, "database.bak")}}
                """, TimeSpan.FromHours(2), ct);
            return "mssql";
        }
        if (IsMySql(i))
        {
            var (host, port, name, user, pass) = MySqlParts(i);
            await t.MustAsync(t.Os == OsKind.Windows
                ? $"$env:MYSQL_PWD={t.Quote(pass)}; {MySqlTool(t, "mysqldump", "mariadb-dump")}; & $tool -h {host} -P {port} -u {user} --single-transaction --routines --triggers --default-character-set=utf8mb4 --result-file={Join(t, work, "database.sql")} {name}"
                : $"{MySqlTool(t, "mysqldump", "mariadb-dump")}; MYSQL_PWD={t.Quote(pass)} \"$tool\" -h {t.Quote(host)} -P {port} -u {t.Quote(user)} --single-transaction --routines --triggers --default-character-set=utf8mb4 --result-file={work}/database.sql {t.Quote(name)}",
                TimeSpan.FromHours(2), ct);
            return "mysqldump";
        }
        throw new ToolboxException($"Backups of {i.Provider} are not supported.");
    }

    private static bool IsMySql(Installation i) => i.Provider.Equals("MySql", StringComparison.OrdinalIgnoreCase) || i.Provider.Equals("MariaDb", StringComparison.OrdinalIgnoreCase);

    private static (string Host, string Port, string Name, string User, string Pass) MySqlParts(Installation i)
    {
        var c = i.Connection ?? throw new ToolboxException("The settings have no connection string.");
        return (Installation.ConnectionPart(c, "Server", "Host", "Data Source") ?? "localhost", Installation.ConnectionPart(c, "Port") ?? "3306",
            Installation.ConnectionPart(c, "Database", "Initial Catalog") ?? "bagus", Installation.ConnectionPart(c, "User ID", "Username", "User", "Uid") ?? "bagus", Installation.ConnectionPart(c, "Password", "Pwd") ?? "");
    }

    /// <summary>Finds the MySQL or MariaDB client tool into $tool: either name on the path, else, on Windows, under Program Files.</summary>
    private static string MySqlTool(ITarget t, string mysql, string mariadb) => t.Os == OsKind.Windows
        ? $"$tool = (Get-Command {mysql},{mariadb} -ErrorAction SilentlyContinue | Select-Object -First 1).Source; if (-not $tool) {{ $tool = (Get-ChildItem \"$env:ProgramFiles\\MySQL\\*\\bin\\{mysql}.exe\",\"$env:ProgramFiles\\MariaDB*\\bin\\{mariadb}.exe\" -ErrorAction SilentlyContinue | Select-Object -Last 1).FullName }}; if (-not $tool) {{ throw '{mysql} was not found; install the MySQL or MariaDB client tools.' }}"
        : $"tool=$(command -v {mysql} || command -v {mariadb}) || {{ echo '{mysql} was not found; install the MySQL or MariaDB client (mysql-client or mariadb-client).' >&2; exit 1; }}";

    private static string DataPackCommand(ITarget t, Installation i, string work)
    {
        if (i.Kind == InstallKind.Docker) return $"cd {t.Quote(i.ComposeDir!)} && docker compose exec -T web tar czf - -C /data . > {work}/data.tgz";
        var skip = i.SqliteFile is { } db ? Path.GetFileName(db) : "none";
        return t.Os == OsKind.Windows
            ? $"$items = Get-ChildItem {t.Quote(i.DataDir)} -Force | Where-Object {{ $_.Name -notin @('{skip}','{skip}-wal','{skip}-shm','settings.json','logs') }}; if ($items) {{ Compress-Archive -Path $items.FullName -DestinationPath {Join(t, work, "data.zip")} }} else {{ New-Item {Join(t, work, "data.zip")} | Out-Null }}"
            : $"tar czf {work}/data.tgz -C {t.Quote(i.DataDir)} --exclude='./{skip}' --exclude='./{skip}-wal' --exclude='./{skip}-shm' --exclude=./logs --exclude=./settings.env .";
    }

    // Encryption: header, then AES-256-CBC, then HMAC-SHA256 of everything before it.
    private static (byte[] Enc, byte[] Mac) Keys(string password, byte[] salt)
    {
        var both = Rfc2898DeriveBytes.Pbkdf2(password, salt, 600_000, HashAlgorithmName.SHA256, 64);
        return (both[..32], both[32..]);
    }

    public static async Task EncryptAsync(string from, string to, string password, CancellationToken ct = default)
    {
        var (salt, iv) = (RandomNumberGenerator.GetBytes(16), RandomNumberGenerator.GetBytes(16));
        var (enc, mac) = Keys(password, salt);
        using var hmac = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA256, mac);
        await using var output = File.Create(to);
        byte[] header = [.. Encoding.ASCII.GetBytes(Magic), .. salt, .. iv];
        await output.WriteAsync(header, ct);
        hmac.AppendData(header);
        using var aes = Aes.Create();
        (aes.Key, aes.IV) = (enc, iv);
        await using (var input = File.OpenRead(from))
        await using (var crypto = new CryptoStream(new MacStream(output, hmac), aes.CreateEncryptor(), CryptoStreamMode.Write, leaveOpen: true))
            await input.CopyToAsync(crypto, ct);
        await output.WriteAsync(hmac.GetHashAndReset(), ct);
    }

    /// <summary>Checks the MAC first, so a changed or wrong-password file is refused before anything is decrypted.</summary>
    public static async Task DecryptAsync(string from, string to, string password, CancellationToken ct = default)
    {
        await using var input = File.OpenRead(from);
        var header = new byte[8 + 32];
        if (input.Length < header.Length + 32 || await input.ReadAsync(header, ct) != header.Length || Encoding.ASCII.GetString(header, 0, 8) != Magic) throw new ToolboxException("This is not an encrypted Bagus backup.");
        var (enc, mac) = Keys(password, header[8..24]);
        using (var hmac = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA256, mac))
        {
            hmac.AppendData(header);
            var buffer = new byte[81920];
            for (long left = input.Length - header.Length - 32; left > 0;)
            {
                var n = await input.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, left)), ct);
                hmac.AppendData(buffer, 0, n); left -= n;
            }
            var stored = new byte[32];
            await input.ReadExactlyAsync(stored, ct);
            if (!CryptographicOperations.FixedTimeEquals(stored, hmac.GetHashAndReset())) throw new ToolboxException("The password is wrong, or the backup was changed.");
        }
        input.Position = header.Length;
        using var aes = Aes.Create();
        (aes.Key, aes.IV) = (enc, header[24..40]);
        await using var output = File.Create(to);
        await using var crypto = new CryptoStream(new LimitedStream(input, input.Length - header.Length - 32), aes.CreateDecryptor(), CryptoStreamMode.Read);
        await crypto.CopyToAsync(output, ct);
    }

    /// <summary>Opens a backup and checks every part against the manifest. Returns the folder with the parts.</summary>
    public static async Task<(DirectoryInfo Folder, BackupManifest Manifest)> OpenAsync(string file, string? password, CancellationToken ct = default)
    {
        var folder = Directory.CreateTempSubdirectory("bagus-restore-");
        var zip = file;
        if (file.EndsWith(".bagusbackup", StringComparison.OrdinalIgnoreCase))
        {
            if (password is not { Length: > 0 }) throw new ToolboxException("This backup is encrypted; give its password.");
            zip = Path.Combine(folder.FullName, "backup.zip");
            await DecryptAsync(file, zip, password, ct);
        }
        ZipFile.ExtractToDirectory(zip, folder.FullName, overwriteFiles: true);
        if (zip != file) File.Delete(zip);
        var manifest = JsonSerializer.Deserialize<BackupManifest>(await File.ReadAllTextAsync(Path.Combine(folder.FullName, "manifest.json"), ct), Json.Options)
            ?? throw new ToolboxException("The backup has no manifest.");
        if (manifest.Format != Format) throw new ToolboxException($"This backup has the format {manifest.Format}, which this toolbox does not know.");
        foreach (var p in manifest.Parts)
        {
            var path = Path.Combine(folder.FullName, p.Name);
            if (!File.Exists(path) || Sha(path) != p.Sha256) throw new ToolboxException($"{p.Name} in the backup is damaged: its checksum does not match.");
        }
        return (folder, manifest);
    }

    /// <param name="settings">Also restore the settings of the backup, except the database connection and the paths of this server.</param>
    public static async Task<List<string>> RestoreAsync(ITarget t, Installation i, string file, string? password, bool settings, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        var steps = new List<string>();
        var (folder, m) = await OpenAsync(file, password, ct);
        var work = Work(t);
        try
        {
            if (m.Database == "sqlite" && i.SqliteFile is null)
                throw new ToolboxException($"The backup holds a SQLite database, but this installation uses {i.Provider}. Moving between kinds of database is not supported.");
            if (m.Database == "pgdump" && !i.Provider.Equals("PostgreSql", StringComparison.OrdinalIgnoreCase) || m.Database == "mssql" && !i.Provider.Equals("SqlServer", StringComparison.OrdinalIgnoreCase) || m.Database == "mysqldump" && !IsMySql(i))
                throw new ToolboxException($"The backup holds a {m.Provider} database, but this installation uses {i.Provider}.");
            progress?.Report("Sending the backup to the server");
            await t.MustAsync(t.Os == OsKind.Windows ? $"New-Item -ItemType Directory -Force {work} | Out-Null" : $"mkdir -p {work} && chmod 700 {work}", ct: ct);
            foreach (var p in m.Parts)
            {
                await using var f = File.OpenRead(Path.Combine(folder.FullName, p.Name));
                await t.UploadAsync(f, Join(t, work, p.Name), ct);
            }
            progress?.Report("Stopping Bagus ERP");
            await t.MustAsync(Root(t, i, ServiceCommand(t, i, false)), TimeSpan.FromMinutes(2), ct);
            steps.Add("Stopped Bagus ERP");
            progress?.Report("Restoring the database");
            await t.MustAsync(Root(t, i, RestoreDatabase(t, i, m, work)), TimeSpan.FromHours(2), ct);
            steps.Add($"Restored the {m.Provider} database");
            progress?.Report("Restoring the data folder");
            var data = m.Parts.FirstOrDefault(p => p.Name.StartsWith("data."));
            if (data is not null)
            {
                await t.MustAsync(Root(t, i, i.Kind == InstallKind.Docker
                    ? $"cd {t.Quote(i.ComposeDir!)} && docker compose run --rm -T --no-deps web tar xzf - -C /data < {work}/{data.Name}"
                    : t.Os == OsKind.Windows ? $"if ((Get-Item {Join(t, work, data.Name)}).Length -gt 0) {{ Expand-Archive {Join(t, work, data.Name)} {t.Quote(i.DataDir)} -Force }}"
                    : $"mkdir -p {t.Quote(i.DataDir)} && tar xzf {work}/{data.Name} -C {t.Quote(i.DataDir)} && (chown -R --reference={t.Quote(i.DataDir)} {t.Quote(i.DataDir)} 2>/dev/null || true)"), TimeSpan.FromHours(1), ct);
                steps.Add("Restored sign-in keys, files and plugins");
            }
            if (settings && m.Parts.FirstOrDefault(p => p.Name.StartsWith("settings.")) is { } s)
            {
                var text = await File.ReadAllTextAsync(Path.Combine(folder.FullName, s.Name), ct);
                var copied = 0;
                foreach (var (k, v) in s.Name.EndsWith(".json") ? Installation.ParseJson(text) : Installation.ParseEnv(text))
                    if (Carried(k) && i.Get(k) != v) { await i.SetAsync(t, k, v, ct); copied++; }
                steps.Add($"Carried over {copied} settings");
            }
        }
        finally
        {
            await t.RunAsync(Root(t, i, ServiceCommand(t, i, true)), TimeSpan.FromMinutes(2), CancellationToken.None);
            await t.RunAsync(Root(t, i, t.Os == OsKind.Windows ? $"Remove-Item -Recurse -Force {work} -ErrorAction SilentlyContinue" : $"rm -rf {work}"), ct: CancellationToken.None);
            folder.Delete(true);
        }
        steps.Add("Started Bagus ERP");
        return steps;
    }

    /// <summary>Settings that describe the business, not this server.</summary>
    public static bool Carried(string key) => !key.StartsWith("ASPNETCORE_", StringComparison.OrdinalIgnoreCase) && key is not ("Database__Provider" or "ConnectionStrings__Default" or "DataProtection__Path" or "Storage__Path" or "Plugins__Path" or "Setup__AdminPassword" or "POSTGRES_PASSWORD" or "SITE_ADDRESS");

    private static string RestoreDatabase(ITarget t, Installation i, BackupManifest m, string work)
    {
        switch (m.Database)
        {
            case "sqlite":
                var db = i.SqliteFile!;
                return t.Os == OsKind.Windows
                    ? $"if (Test-Path {t.Quote(db)}) {{ Copy-Item {t.Quote(db)} {t.Quote(db + ".before-restore")} -Force }}; Remove-Item {t.Quote(db + "-wal")},{t.Quote(db + "-shm")} -ErrorAction SilentlyContinue; Copy-Item {Join(t, work, "database.sqlite")} {t.Quote(db)} -Force"
                    : $"[ -f {t.Quote(db)} ] && cp {t.Quote(db)} {t.Quote(db + ".before-restore")}; rm -f {t.Quote(db + "-wal")} {t.Quote(db + "-shm")}; cp {work}/database.sqlite {t.Quote(db)} && (chown --reference={t.Quote(Path.GetDirectoryName(db)!.Replace('\\', '/'))} {t.Quote(db)} 2>/dev/null || true)";
            case "pgdump" when i.Kind == InstallKind.Docker:
                return $"cd {t.Quote(i.ComposeDir!)} && docker compose exec -T postgres pg_restore -U bagus -d bagus --clean --if-exists --no-owner < {work}/database.pgdump";
            case "pgdump":
                var c = i.Connection!;
                string host = Installation.ConnectionPart(c, "Host", "Server") ?? "localhost", port = Installation.ConnectionPart(c, "Port") ?? "5432",
                    name = Installation.ConnectionPart(c, "Database") ?? "bagus", user = Installation.ConnectionPart(c, "Username", "User ID", "User") ?? "bagus", pass = Installation.ConnectionPart(c, "Password") ?? "";
                return t.Os == OsKind.Windows
                    ? $"$env:PGPASSWORD={t.Quote(pass)}; $pg = (Get-Command pg_restore -ErrorAction SilentlyContinue).Source; if (-not $pg) {{ $pg = (Get-ChildItem \"$env:ProgramFiles\\PostgreSQL\\*\\bin\\pg_restore.exe\" | Select-Object -Last 1).FullName }}; & $pg -h {host} -p {port} -U {user} -d {name} --clean --if-exists --no-owner {Join(t, work, "database.pgdump")}"
                    : $"PGPASSWORD={t.Quote(pass)} pg_restore -h {t.Quote(host)} -p {port} -U {t.Quote(user)} -d {t.Quote(name)} --clean --if-exists --no-owner {work}/database.pgdump";
            case "mssql":
                var target = Installation.ConnectionPart(i.Connection!, "Database", "Initial Catalog")!.Replace("]", "]]");
                var master = System.Text.RegularExpressions.Regex.Replace(i.Connection!, @"(Database|Initial Catalog)\s*=[^;]*", "Database=master", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                return $$"""
                    $c = New-Object System.Data.SqlClient.SqlConnection({{t.Quote(master)}}); $c.Open(); $q = $c.CreateCommand(); $q.CommandTimeout = 0
                    $q.CommandText = "SELECT CAST(SERVERPROPERTY('InstanceDefaultBackupPath') AS nvarchar(400))"; $dir = $q.ExecuteScalar()
                    $file = Join-Path $dir ('bagus-restore-' + [Guid]::NewGuid().ToString('N') + '.bak'); Copy-Item {{Join(t, work, "database.bak")}} $file
                    $q.CommandText = "IF DB_ID(N'{{target}}') IS NOT NULL ALTER DATABASE [{{target}}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE"; [void]$q.ExecuteNonQuery()
                    $q.CommandText = "RESTORE DATABASE [{{target}}] FROM DISK = N'$file' WITH REPLACE"; [void]$q.ExecuteNonQuery()
                    $q.CommandText = "ALTER DATABASE [{{target}}] SET MULTI_USER"; [void]$q.ExecuteNonQuery(); $c.Close(); Remove-Item $file
                    """;
            case "mysqldump":
                var (mh, mp, mn, mu, mw) = MySqlParts(i);
                // The dump holds DROP TABLE IF EXISTS before each table, so it replaces what is there.
                return t.Os == OsKind.Windows
                    ? $"$env:MYSQL_PWD={t.Quote(mw)}; {MySqlTool(t, "mysql", "mariadb")}; $dump = ({Join(t, work, "database.sql")}) -replace '\\\\','/'; & $tool -h {mh} -P {mp} -u {mu} --default-character-set=utf8mb4 {mn} -e \"source $dump\""
                    : $"{MySqlTool(t, "mysql", "mariadb")}; MYSQL_PWD={t.Quote(mw)} \"$tool\" -h {t.Quote(mh)} -P {mp} -u {t.Quote(mu)} --default-character-set=utf8mb4 {t.Quote(mn)} < {work}/database.sql";
            default: throw new ToolboxException($"Unknown kind of database in the backup: {m.Database}.");
        }
    }

    private sealed class MacStream(Stream inner, IncrementalHash mac) : Stream
    {
        public override void Write(byte[] buffer, int offset, int count) { mac.AppendData(buffer, offset, count); inner.Write(buffer, offset, count); }
        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default) { mac.AppendData(buffer.Span); await inner.WriteAsync(buffer, ct); }
        public override bool CanRead => false; public override bool CanSeek => false; public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException(); public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() => inner.Flush();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }

    private sealed class LimitedStream(Stream inner, long size) : Stream
    {
        private readonly long _size = size;
        private long _left = size;
        public override int Read(byte[] buffer, int offset, int count) { var n = inner.Read(buffer, offset, (int)Math.Min(count, _left)); _left -= n; return n; }
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) { var n = await inner.ReadAsync(buffer[..(int)Math.Min(buffer.Length, _left)], ct); _left -= n; return n; }
        public override bool CanRead => true; public override bool CanSeek => false; public override bool CanWrite => false;
        public override long Length => _size; public override long Position { get => _size - _left; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
