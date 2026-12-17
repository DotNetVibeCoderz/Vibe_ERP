using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace BagusErp.Toolbox;

public enum ServerKind { ThisComputer, Ssh }

/// <summary>A server the toolbox knows. Password and key passphrase are stored encrypted.</summary>
public sealed record Server(long Id, string Name, ServerKind Kind, string Host, int Port, string User, string? Password, string? KeyFile, string? KeyPassphrase, string Fingerprint, string? AppDir = null, string? SettingsPath = null)
{
    public SshSettings Ssh => new(Host, Port, User, Password, KeyFile, KeyPassphrase, Fingerprint);
    public bool IsRemote => Kind == ServerKind.Ssh;
    public string Address => IsRemote ? $"{User}@{Host}:{Port}" : Environment.MachineName;
}

public sealed record RunRecord(long Id, long ServerId, string Kind, DateTime At, string Status, string Summary, string Json);
public sealed record BackupRecord(long Id, long ServerId, string Path, DateTime At, long Size, string Sha256, bool Encrypted, string Version);

/// <summary>
/// The toolbox's own memory in SQLite: servers, checks that ran, backups made and settings. Secrets are encrypted with a key that only
/// this user on this computer can read (DPAPI on Windows, a file readable by the user alone elsewhere).
/// </summary>
public sealed class Store : IDisposable
{
    private readonly SqliteConnection _db;
    private readonly byte[] _key;
    public string Folder { get; }

    public Store(string? folder = null)
    {
        Folder = folder ?? (Environment.GetEnvironmentVariable("BAGUS_TOOLBOX_HOME") is { Length: > 0 } home ? home : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.Create), "BagusToolbox"));
        Directory.CreateDirectory(Folder);
        _key = LoadKey(Path.Combine(Folder, "secret.key"));
        _db = new SqliteConnection($"Data Source={Path.Combine(Folder, "toolbox.db")}");
        _db.Open();
        Execute("""
            PRAGMA journal_mode = WAL;
            CREATE TABLE IF NOT EXISTS servers (id INTEGER PRIMARY KEY, name TEXT NOT NULL UNIQUE, kind INTEGER NOT NULL, host TEXT NOT NULL, port INTEGER NOT NULL, user TEXT NOT NULL,
              password TEXT, key_file TEXT, key_passphrase TEXT, fingerprint TEXT NOT NULL DEFAULT '', app_dir TEXT, settings_path TEXT);
            CREATE TABLE IF NOT EXISTS runs (id INTEGER PRIMARY KEY, server_id INTEGER NOT NULL, kind TEXT NOT NULL, at TEXT NOT NULL, status TEXT NOT NULL, summary TEXT NOT NULL, json TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS backups (id INTEGER PRIMARY KEY, server_id INTEGER NOT NULL, path TEXT NOT NULL, at TEXT NOT NULL, size INTEGER NOT NULL, sha256 TEXT NOT NULL, encrypted INTEGER NOT NULL, version TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS settings (key TEXT PRIMARY KEY, value TEXT);
            CREATE INDEX IF NOT EXISTS runs_server ON runs (server_id, at);
            """);
        if (Servers().All(s => s.Kind != ServerKind.ThisComputer)) Save(new Server(0, "This computer", ServerKind.ThisComputer, "localhost", 0, Environment.UserName, null, null, null, ""));
    }

    private static byte[] LoadKey(string file)
    {
        if (File.Exists(file))
        {
            var stored = File.ReadAllBytes(file);
            return OperatingSystem.IsWindows() ? ProtectedData.Unprotect(stored, null, DataProtectionScope.CurrentUser) : stored;
        }
        var key = RandomNumberGenerator.GetBytes(32);
        if (OperatingSystem.IsWindows()) File.WriteAllBytes(file, ProtectedData.Protect(key, null, DataProtectionScope.CurrentUser));
        else
        {
            using var f = new FileStream(file, new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite });
            f.Write(key);
        }
        return key;
    }

    /// <summary>AES-GCM; nonce and tag travel with the text.</summary>
    public string? Protect(string? plain)
    {
        if (string.IsNullOrEmpty(plain)) return null;
        var data = Encoding.UTF8.GetBytes(plain);
        var nonce = RandomNumberGenerator.GetBytes(12);
        var (cipher, tag) = (new byte[data.Length], new byte[16]);
        using (var aes = new AesGcm(_key, 16)) aes.Encrypt(nonce, data, cipher, tag);
        return Convert.ToBase64String([.. nonce, .. tag, .. cipher]);
    }

    public string? Unprotect(string? stored)
    {
        if (string.IsNullOrEmpty(stored)) return null;
        var all = Convert.FromBase64String(stored);
        var plain = new byte[all.Length - 28];
        using var aes = new AesGcm(_key, 16);
        aes.Decrypt(all[..12], all[28..], all[12..28], plain);
        return Encoding.UTF8.GetString(plain);
    }

    private void Execute(string sql, params (string, object?)[] values)
    {
        using var c = _db.CreateCommand();
        c.CommandText = sql;
        foreach (var (k, v) in values) c.Parameters.AddWithValue(k, v ?? DBNull.Value);
        c.ExecuteNonQuery();
    }

    private List<T> Query<T>(string sql, Func<SqliteDataReader, T> read, params (string, object?)[] values)
    {
        using var c = _db.CreateCommand();
        c.CommandText = sql;
        foreach (var (k, v) in values) c.Parameters.AddWithValue(k, v ?? DBNull.Value);
        using var r = c.ExecuteReader();
        var list = new List<T>();
        while (r.Read()) list.Add(read(r));
        return list;
    }

    private static string? Text(SqliteDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);

    public List<Server> Servers() => Query("SELECT id, name, kind, host, port, user, password, key_file, key_passphrase, fingerprint, app_dir, settings_path FROM servers ORDER BY kind, name",
        r => new Server(r.GetInt64(0), r.GetString(1), (ServerKind)r.GetInt32(2), r.GetString(3), r.GetInt32(4), r.GetString(5), Unprotect(Text(r, 6)), Text(r, 7), Unprotect(Text(r, 8)), r.GetString(9), Text(r, 10), Text(r, 11)));

    public Server Server(string nameOrId) => Servers().FirstOrDefault(s => s.Name.Equals(nameOrId, StringComparison.OrdinalIgnoreCase) || s.Id.ToString() == nameOrId)
        ?? throw new ToolboxException($"There is no server '{nameOrId}'. Add it first.");

    public Server Save(Server s)
    {
        if (string.IsNullOrWhiteSpace(s.Name)) throw new ToolboxException("Give the server a name.");
        var values = new (string, object?)[] { ("$name", s.Name.Trim()), ("$kind", (int)s.Kind), ("$host", s.Host.Trim()), ("$port", s.Port), ("$user", s.User), ("$password", Protect(s.Password)),
            ("$key", s.KeyFile), ("$pass", Protect(s.KeyPassphrase)), ("$fp", s.Fingerprint), ("$app", s.AppDir), ("$settings", s.SettingsPath), ("$id", s.Id) };
        if (s.Id == 0)
        {
            Execute("INSERT INTO servers (name, kind, host, port, user, password, key_file, key_passphrase, fingerprint, app_dir, settings_path) VALUES ($name, $kind, $host, $port, $user, $password, $key, $pass, $fp, $app, $settings)", values);
            return Servers().First(x => x.Name == s.Name.Trim());
        }
        Execute("UPDATE servers SET name=$name, kind=$kind, host=$host, port=$port, user=$user, password=$password, key_file=$key, key_passphrase=$pass, fingerprint=$fp, app_dir=$app, settings_path=$settings WHERE id=$id", values);
        return s;
    }

    public void Delete(long id) { Execute("DELETE FROM servers WHERE id=$id AND kind<>0", ("$id", id)); Execute("DELETE FROM runs WHERE server_id=$id", ("$id", id)); }

    public void Trust(long id, string fingerprint) => Execute("UPDATE servers SET fingerprint=$fp WHERE id=$id", ("$fp", fingerprint), ("$id", id));

    public RunRecord AddRun(long serverId, string kind, string status, string summary, object details)
    {
        var json = JsonSerializer.Serialize(details, Json.Options);
        Execute("INSERT INTO runs (server_id, kind, at, status, summary, json) VALUES ($s, $k, $at, $st, $sum, $j)", ("$s", serverId), ("$k", kind), ("$at", DateTime.UtcNow.ToString("O")), ("$st", status), ("$sum", summary), ("$j", json));
        return Runs(serverId, 1)[0];
    }

    public List<RunRecord> Runs(long serverId, int take = 50, string? kind = null) => Query("SELECT id, server_id, kind, at, status, summary, json FROM runs WHERE server_id=$s AND ($k IS NULL OR kind=$k) ORDER BY id DESC LIMIT $n",
        r => new RunRecord(r.GetInt64(0), r.GetInt64(1), r.GetString(2), DateTime.Parse(r.GetString(3), null, System.Globalization.DateTimeStyles.RoundtripKind), r.GetString(4), r.GetString(5), r.GetString(6)), ("$s", serverId), ("$n", take), ("$k", kind));

    public void AddBackup(long serverId, BackupInfo b) => Execute("INSERT INTO backups (server_id, path, at, size, sha256, encrypted, version) VALUES ($s, $p, $at, $size, $sha, $e, $v)",
        ("$s", serverId), ("$p", b.Path), ("$at", b.At.ToString("O")), ("$size", b.Size), ("$sha", b.Sha256), ("$e", b.Encrypted ? 1 : 0), ("$v", b.Manifest.Version));

    public List<BackupRecord> Backups(long? serverId = null) => Query("SELECT id, server_id, path, at, size, sha256, encrypted, version FROM backups WHERE $s IS NULL OR server_id=$s ORDER BY id DESC",
        r => new BackupRecord(r.GetInt64(0), r.GetInt64(1), r.GetString(2), DateTime.Parse(r.GetString(3), null, System.Globalization.DateTimeStyles.RoundtripKind), r.GetInt64(4), r.GetString(5), r.GetInt64(6) == 1, r.GetString(7)), ("$s", serverId));

    public string? Get(string key) => Query("SELECT value FROM settings WHERE key=$k", r => Text(r, 0), ("$k", key)).FirstOrDefault();
    public void Set(string key, string? value) => Execute("INSERT INTO settings (key, value) VALUES ($k, $v) ON CONFLICT(key) DO UPDATE SET value=$v", ("$k", key), ("$v", value));
    public string? GetSecret(string key) => Unprotect(Get(key));
    public void SetSecret(string key, string? value) => Set(key, Protect(value));

    public void Dispose() { _db.Dispose(); SqliteConnection.ClearAllPools(); }
}

public static class Json
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { WriteIndented = true, Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };
}
