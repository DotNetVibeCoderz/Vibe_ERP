using System.IO.Compression;
using System.Text;
using System.Text.Json;
using BagusErp.Toolbox;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.AI;

namespace BagusErp.Toolbox.Tests;

/// <summary>A Bagus ERP in a folder of this computer, with a SQLite database, keys and an attached file.</summary>
public sealed class FakeInstallation : IDisposable
{
    public string Root { get; } = Directory.CreateTempSubdirectory("bagus-toolbox-test-").FullName;
    public string App => Path.Combine(Root, "app");
    public string Data => Path.Combine(App, "App_Data");
    public string Db => Path.Combine(Data, "bagus.db");
    public string Settings => Path.Combine(Root, "settings.json");

    public FakeInstallation(string marker, string version = "1.2.3")
    {
        Directory.CreateDirectory(Path.Combine(Data, "keys"));
        Directory.CreateDirectory(Path.Combine(Data, "files"));
        File.WriteAllText(Path.Combine(App, "BagusErp.Web.deps.json"), "{\"libraries\":{\"BagusErp.Web/" + version + "\":{\"type\":\"project\"}}}");
        File.WriteAllText(Path.Combine(Data, "keys", "key-1.xml"), "<key>" + marker + "</key>");
        File.WriteAllText(Path.Combine(Data, "files", "faktur.txt"), "lampiran " + marker);
        using (var c = new SqliteConnection($"Data Source={Db};Pooling=False"))
        {
            c.Open();
            using var q = c.CreateCommand();
            q.CommandText = $"CREATE TABLE partners (name TEXT); INSERT INTO partners VALUES ('{marker}');";
            q.ExecuteNonQuery();
        }
        File.WriteAllText(Settings, JsonSerializer.Serialize(new Dictionary<string, string>
        {
            ["ASPNETCORE_ENVIRONMENT"] = "Development", ["ASPNETCORE_URLS"] = "http://0.0.0.0:5099", ["Database__Provider"] = "Sqlite",
            ["ConnectionStrings__Default"] = $"Data Source={Db}", ["Setup__AdminPassword"] = "Rahasia12345", ["Setup__CompanyName"] = "PT " + marker, ["App__BaseUrl"] = "http://erp.contoh.co.id"
        }));
    }

    public string Partner()
    {
        using var c = new SqliteConnection($"Data Source={Db};Pooling=False");
        c.Open();
        using var q = c.CreateCommand();
        q.CommandText = "SELECT name FROM partners";
        return (string)q.ExecuteScalar()!;
    }

    public Task<Installation?> FindAsync(ITarget t) => Installation.FindAsync(t, App, Settings);
    public void Dispose() { SqliteConnection.ClearAllPools(); try { Directory.Delete(Root, true); } catch (IOException) { } }
}

public class BackupTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("kata-sandi-cadangan")]
    public async Task A_backup_restores_database_keys_and_files_and_is_checked(string? password)
    {
        await using var t = new LocalTarget();
        using var old = new FakeInstallation("lama");
        using var fresh = new FakeInstallation("baru", "1.2.3");
        var from = (await old.FindAsync(t))!;
        Assert.Equal(("1.2.3", InstallKind.Folder, "Sqlite"), (from.Version, from.Kind, from.Provider));
        var folder = Directory.CreateTempSubdirectory("bagus-backups-").FullName;
        var backup = await Backups.CreateAsync(t, from, folder, password);
        Assert.Equal(password is not null, backup.Encrypted);
        Assert.Contains(backup.Manifest.Parts, p => p.Name == "database.sqlite");
        if (password is not null) await Assert.ThrowsAsync<ToolboxException>(() => Backups.OpenAsync(backup.Path, "salah"));

        var to = (await fresh.FindAsync(t))!;
        var steps = await Backups.RestoreAsync(t, to, backup.Path, password, settings: true);
        Assert.Equal("lama", fresh.Partner());
        Assert.Equal("<key>lama</key>", File.ReadAllText(Path.Combine(fresh.Data, "keys", "key-1.xml")));
        Assert.Equal("lampiran lama", File.ReadAllText(Path.Combine(fresh.Data, "files", "faktur.txt")));
        Assert.True(File.Exists(fresh.Db + ".before-restore"));
        // Business settings come along; the database connection of the new place stays its own.
        var after = Installation.ParseJson(File.ReadAllText(fresh.Settings));
        Assert.Equal(("PT lama", $"Data Source={fresh.Db}"), (after["Setup__CompanyName"], after["ConnectionStrings__Default"]));
        Assert.Contains(steps, s => s.StartsWith("Carried over"));
        Directory.Delete(folder, true);
    }

    [Fact]
    public async Task A_changed_backup_is_refused()
    {
        await using var t = new LocalTarget();
        using var old = new FakeInstallation("asli");
        var folder = Directory.CreateTempSubdirectory("bagus-backups-").FullName;
        var plain = await Backups.CreateAsync(t, (await old.FindAsync(t))!, folder, null);
        using (var zip = ZipFile.Open(plain.Path, ZipArchiveMode.Update))
        {
            zip.GetEntry("database.sqlite")!.Delete();
            using var w = new StreamWriter(zip.CreateEntry("database.sqlite").Open());
            w.Write("bukan basis data");
        }
        Assert.Contains("damaged", (await Assert.ThrowsAsync<ToolboxException>(() => Backups.OpenAsync(plain.Path, null))).Message);

        var secret = await Backups.CreateAsync(t, (await old.FindAsync(t))!, folder, "sandi-panjang-sekali");
        var bytes = File.ReadAllBytes(secret.Path);
        bytes[bytes.Length / 2] ^= 1;
        File.WriteAllBytes(secret.Path, bytes);
        Assert.Contains("changed", (await Assert.ThrowsAsync<ToolboxException>(() => Backups.OpenAsync(secret.Path, "sandi-panjang-sekali"))).Message);
        Directory.Delete(folder, true);
    }
}

public class CheckTests
{
    private static readonly string Journal = """
        2026-12-18T01:00:01+0700 erp bagus-erp[11]: [01:00:01 INF] Now listening on: http://127.0.0.1:5080
        2026-12-18T01:05:00+0700 erp bagus-erp[11]: [01:05:00 WRN] Sign-in refused for admin from 203.0.113.9 (web)
        2026-12-18T01:06:00+0700 erp bagus-erp[11]: [01:06:00 ERR] Failed executing DbCommand (35ms) [Parameters=[@p0='5'], CommandType='Text', CommandTimeout='30']
        2026-12-18T02:06:00+0700 erp bagus-erp[11]: [02:06:00 ERR] Failed executing DbCommand (41ms) [Parameters=[@p0='7'], CommandType='Text', CommandTimeout='30']
        some line that is not from Serilog
        """;

    [Fact]
    public void The_log_is_grouped_and_attacks_are_counted()
    {
        var auth = string.Concat(Enumerable.Repeat("Dec 18 sshd[1]: Failed password for root from 198.51.100.4 port 22 ssh2\n", 60));
        var r = Logs.Analyze(Journal, auth, 24);
        Assert.Equal((4, 2, 1), (r.Lines, r.Errors, r.Warnings));
        var db = Assert.Single(r.Groups, g => g.Level == "ERR");
        Assert.Equal(2, db.Count); // the same message with different numbers
        Assert.Equal(new AddressCount("203.0.113.9", 1), Assert.Single(r.RefusedSignIns));
        Assert.Equal(60, r.FailedSsh.Single().Count);
    }

    [Fact]
    public void A_burst_stands_out_from_the_usual_hours()
    {
        var hours = Enumerable.Range(0, 12).Select(h => (new DateTime(2026, 12, 18, h, 0, 0, DateTimeKind.Utc), h == 9 ? 80 : 3)).ToList();
        var spike = Assert.Single(Logs.Spikes(new LogReport { PerHour = hours }));
        Assert.Equal((9, 80), (spike.Hour.Hour, spike.Count));
    }

    [Fact]
    public async Task A_check_finds_the_weak_settings_and_offers_fixes()
    {
        await using var t = new LocalTarget();
        using var app = new FakeInstallation("cek");
        var i = (await app.FindAsync(t))!;
        var r = await Checks.RunAsync(t, "uji", i, new CheckOptions(Network: false));
        var ids = r.Findings.Select(f => f.Id).ToHashSet();
        Assert.Contains("not-production", ids);
        Assert.Contains("setup-password", ids);
        Assert.Contains("no-https", ids);
        Assert.Contains("no-backup", ids);
        Assert.Equal("set-production", r.Findings.Single(f => f.Id == "not-production").FixId);
        Assert.True(r.Score < 100);
        Assert.NotNull(r.Profile);
        Assert.True(r.Profile!.Cpus > 0 && r.Profile.MemoryTotal > 0 && r.Profile.Disks.Count > 0, JsonSerializer.Serialize(r.Profile));
    }

    [Fact]
    public async Task A_fix_says_what_it_would_do_and_then_does_it()
    {
        await using var t = new LocalTarget();
        using var app = new FakeInstallation("fix");
        var i = (await app.FindAsync(t))!;
        var plan = await Fixes.ApplyAsync("remove-setup-password", new(t, i, false), dryRun: true);
        Assert.False(plan.Applied);
        Assert.Contains("Setup__AdminPassword", plan.Output);
        Assert.Contains("Setup__AdminPassword", File.ReadAllText(app.Settings));
        var done = await Fixes.ApplyAsync("remove-setup-password", new(t, i, false), dryRun: false);
        Assert.True(done.Applied);
        Assert.DoesNotContain("Setup__AdminPassword", File.ReadAllText(app.Settings));
        Assert.False((await Fixes.ApplyAsync("harden-ssh", new(t, i, ConnectedWithKey: false), false)).Applied); // never without a key
        await Assert.ThrowsAsync<ToolboxException>(() => Fixes.ApplyAsync("rm-rf", new(t, i, false), false));
    }
}

public class AnalystTests
{
    private sealed class FakeModel(string reply) : IChatClient
    {
        public string Seen { get; private set; } = "";
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken ct = default)
        {
            Seen = string.Join("\n", messages.Select(m => m.Text));
            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, reply)));
        }
        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken ct = default) => throw new NotSupportedException();
        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    [Fact]
    public async Task The_model_sees_no_secrets_and_may_only_pick_known_fixes()
    {
        await using var t = new LocalTarget();
        using var app = new FakeInstallation("ai");
        var i = (await app.FindAsync(t))!;
        var check = new CheckResult
        {
            Server = "uji", Installation = i,
            Findings = [new("not-production", Severity.Warning, Area.Configuration, "Running in Development mode", "...", "set-production")],
            Logs = new LogReport { Groups = [new("ERR", "x", 3, null, null, "Login of budi@contoh.co.id failed with Password=Rahasia123 and token abcdefghijklmnopqrstuvwxyz0123456789ABCDEFGH")] }
        };
        var model = new FakeModel("""Sure: {"summary":"Development mode on a server.","urgency":"now","causes":[{"title":"Wrong mode","evidence":"ASPNETCORE_ENVIRONMENT","confidence":"high"}],"actions":[{"title":"Switch","detail":"Use Production","fixId":"set-production"},{"title":"Wipe","detail":"rm -rf /","fixId":"rm-rf"}]}""");
        var a = await Analyst.AnalyzeAsync(model, "test-model", check, "id");
        Assert.Equal(("now", "set-production"), (a.Urgency, a.Actions[0].FixId));
        Assert.Null(a.Actions[1].FixId); // not in the catalogue
        foreach (var secret in new[] { "Rahasia12345", "budi@contoh.co.id", "Rahasia123", "abcdefghijklmnopqrstuvwxyz0123456789ABCDEFGH" }) Assert.DoesNotContain(secret, model.Seen);
        Assert.Contains("Indonesian", model.Seen);
    }
}

public class ReportAndStoreTests
{
    [Fact]
    public void Reports_are_real_pdf_and_word_files()
    {
        var check = new CheckResult { Server = "erp-1", Findings = [new("disk", Severity.Critical, Area.Capacity, "Disk / is 95% full", "1 GB free", "clean-logs")], Profile = new SystemProfile { Host = "erp-1", Cpus = 4, Disks = [new("/", 100, 95)] } };
        var doc = Reports.FromCheck(check, new AiAnalysis("Disk hampir penuh.", "now", [], [new("Bersihkan", "journal", "clean-logs")], "m"));
        var pdf = Reports.Render(doc, ReportFormat.Pdf);
        Assert.Equal("%PDF", Encoding.ASCII.GetString(pdf, 0, 4));
        var docx = Reports.Render(doc, ReportFormat.Word);
        using var zip = new ZipArchive(new MemoryStream(docx));
        var xml = new StreamReader(zip.GetEntry("word/document.xml")!.Open()).ReadToEnd();
        Assert.Contains("Disk / is 95% full", xml);
        Assert.Contains("Dibuat oleh Gravicode Studios dipimpin oleh Kang Fadhil", xml);
    }

    [Fact]
    public void Server_passwords_are_stored_encrypted()
    {
        var folder = Directory.CreateTempSubdirectory("bagus-store-").FullName;
        using (var s = new Store(folder))
        {
            Assert.Single(s.Servers(), x => x.Kind == ServerKind.ThisComputer);
            s.Save(new Server(0, "erp-jkt", ServerKind.Ssh, "10.0.0.5", 22, "admin", "sandi-ssh-rahasia", null, null, ""));
            Assert.Equal("sandi-ssh-rahasia", s.Server("erp-jkt").Password);
            s.SetSecret("ai.key", "sk-rahasia");
            Assert.Equal("sk-rahasia", s.GetSecret("ai.key"));
        }
        SqliteConnection.ClearAllPools();
        var raw = File.ReadAllBytes(Path.Combine(folder, "toolbox.db"));
        Assert.DoesNotContain("sandi-ssh-rahasia", Encoding.UTF8.GetString(raw));
        Assert.DoesNotContain("sk-rahasia", Encoding.UTF8.GetString(raw));
        using (var again = new Store(folder)) Assert.Equal("sandi-ssh-rahasia", again.Server("erp-jkt").Password);
        SqliteConnection.ClearAllPools();
        Directory.Delete(folder, true);
    }
}
