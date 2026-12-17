using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using BagusErp.Toolbox.Desktop;

namespace BagusErp.Toolbox.Tests;

public static class HeadlessToolbox
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}

public sealed class ToolboxUi : IDisposable
{
    public HeadlessUnitTestSession Session { get; } = HeadlessUnitTestSession.StartNew(typeof(HeadlessToolbox));
    // Ending the session waits for the renderer, which sometimes never answers; the process ends anyway.
    public void Dispose() => Task.Run(Session.Dispose).Wait(TimeSpan.FromSeconds(5));
}

public class WindowTests(ToolboxUi ui) : IClassFixture<ToolboxUi>
{
    /// <summary>A check as a Linux server with problems would give it, so that every page has something to show.</summary>
    internal static CheckResult Sample()
    {
        var now = DateTime.UtcNow;
        var installation = new Installation { Kind = InstallKind.LinuxService, AppDir = "/opt/bagus-erp", SettingsPath = "/etc/bagus-erp.env", DataDir = "/var/lib/bagus-erp", ServiceName = "bagus-erp", Version = "1.0.0" };
        installation.Settings["Database__Provider"] = "PostgreSql";
        return new CheckResult
        {
            Server = "erp-jakarta",
            Installation = installation,
            Profile = new SystemProfile { Host = "erp-jakarta", Os = "Ubuntu 24.04.1 LTS", Cpus = 4, Load = 1.3, MemoryTotal = 8L << 30, MemoryAvailable = 3L << 30, ServiceState = "active", HealthStatus = 200, HealthMs = 42, DataDisk = new DiskUse("/", 80L << 30, 69L << 30) },
            Logs = new LogReport
            {
                Lines = 18_240, Errors = 37, Warnings = 112, Hours = 24,
                PerHour = [.. Enumerable.Range(0, 24).Select(h => (now.AddHours(h - 24), h is 14 or 15 ? 46 : h % 5 + 2))],
                Groups = [new("ERR", "Npgsql timeout after #ms", 21, now.AddHours(-10), now.AddHours(-9), "Npgsql.NpgsqlException: Exception while reading from stream; timeout after 30000ms"), new("WRN", "Slow request # ms", 64, null, null, "Slow request GET /api/v1/sales-orders took 2350 ms")],
                RefusedSignIns = [new("203.0.113.40", 31)],
                FailedSsh = [new("198.51.100.7", 412), new("192.0.2.81", 96)]
            },
            Findings =
            [
                new("disk-data", Severity.Warning, Area.Capacity, "The data disk is 86% full", "11 GB left on /. Backups and the database need room to grow.", "clean-logs"),
                new("ssh-password", Severity.Critical, Area.Security, "SSH accepts passwords", "412 failed SSH sign-ins from 198.51.100.7 in 24 hours.", "harden-ssh"),
                new("settings-readable", Severity.Warning, Area.Security, "Other accounts can read the settings", "/etc/bagus-erp.env holds the database password and has mode 644.", "tighten-settings"),
                new("update", Severity.Info, Area.Updates, "Bagus ERP 1.1.0 is out", "This server runs 1.0.0.")
            ]
        };
    }

    [Fact(Timeout = 120_000)]
    public Task The_window_shows_a_check_on_every_page_in_both_languages() => ui.Session.Dispatch(() =>
    {
        var folder = Directory.CreateTempSubdirectory("bagus-toolbox-ui").FullName;
        using var store = new Store(folder);
        Texts.Language = "en";
        var model = new ToolboxModel(store);
        var w = new MainWindow(model) { Width = 1320, Height = 860 };
        var shots = Environment.GetEnvironmentVariable("BAGUS_SHOTS");
        if (shots is { Length: > 0 }) w.Show();
        Assert.Equal("This computer", model.Server!.Name);
        model.Show(Sample());
        Assert.Equal(58, model.Check!.Score);
        Assert.Equal("critical", model.ScoreTone);
        Assert.Equal(4, model.Findings.Count);
        Assert.Equal(2, model.SecurityFindings.Count);
        Assert.Equal(24, model.Bars.Count);
        Assert.Contains("PostgreSql", model.Product);
        Assert.Equal("ERP-JAKARTA", model.Tape);
        Assert.Equal("86%", model.DiskText);
        Assert.Equal("11.0 GB free on /", model.DiskSub);
        model.Analysis = new AiAnalysis("Someone is guessing SSH passwords and the disk fills up.", "today", [new("Password sign-in on SSH", "412 failures from one address", "high")], [new("Turn off SSH passwords", "Connect with a key first.", "harden-ssh"), new("Make room on the disk", "Old journal files take 6 GB.", "clean-logs")], "gpt-5-mini");
        foreach (var page in new[] { "overview", "logs", "security", "ai", "backup", "move", "reports", "servers" })
        {
            model.GoCommand.Execute(page);
            Assert.Equal(page, model.Page);
            if (shots is { Length: > 0 }) Shot(w, shots, $"toolbox-{page}-en");
        }
        model.Indonesian = true;
        Assert.Equal("Ringkasan", model.T["overview"]);
        Assert.Equal("Komputer ini", model.Server!.Name);
        Assert.NotNull(model.Check); // switching the language keeps the check
        model.Analysis = new AiAnalysis("Ada yang mencoba menebak kata sandi SSH, dan disk hampir penuh.", "hari ini", [new("Login SSH dengan kata sandi", "412 kegagalan dari satu alamat", "tinggi")], [new("Matikan kata sandi SSH", "Sambungkan dengan kunci lebih dulu.", "harden-ssh"), new("Kosongkan ruang disk", "Jurnal lama memakai 6 GB.", "clean-logs")], "gpt-5-mini");
        foreach (var page in new[] { "overview", "logs", "security", "ai", "backup", "move", "reports", "servers" })
        {
            model.GoCommand.Execute(page);
            if (shots is { Length: > 0 }) Shot(w, shots, $"toolbox-{page}-id");
        }
        if (shots is { Length: > 0 }) w.Close();
        Texts.Language = "en";
        return Task.CompletedTask;
    }, CancellationToken.None);

    private static void Shot(Window w, string folder, string name)
    {
        w.UpdateLayout();
        var frame = w.CaptureRenderedFrame() ?? throw new InvalidOperationException("Nothing was drawn.");
        frame.Save(Path.Combine(folder, name + ".png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
    }
}
