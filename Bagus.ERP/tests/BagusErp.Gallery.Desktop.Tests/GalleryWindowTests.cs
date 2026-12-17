using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using AvaloniaEdit;

namespace BagusErp.Gallery.Desktop.Tests;

public static class HeadlessApp
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}

public sealed class UiFixture : IDisposable
{
    public HeadlessUnitTestSession Session { get; } = HeadlessUnitTestSession.StartNew(typeof(HeadlessApp));
    /// <summary>Set BAGUS_SHOTS to a folder to keep pictures of the window.</summary>
    public static void Shot(Window w, string name)
    {
        // Capturing waits for the renderer, which on a CI runner sometimes never answers. Pictures are taken only when asked for.
        if (Environment.GetEnvironmentVariable("BAGUS_SHOTS") is not { Length: > 0 } folder) return;
        var frame = w.CaptureRenderedFrame() ?? throw new InvalidOperationException("Nothing was drawn.");
        frame.Save(Path.Combine(folder, name + ".png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
    }
    // Ending the session waits for the renderer, which sometimes never answers; the process ends anyway.
    public void Dispose() => Task.Run(Session.Dispose).Wait(TimeSpan.FromSeconds(5));
}

public class GalleryWindowTests(UiFixture f) : IClassFixture<UiFixture>
{
    [Fact(Timeout = 120_000)]
    public Task The_window_finds_samples_and_shows_their_code_in_both_languages() => f.Session.Dispatch(() =>
    {
        var model = new GalleryModel();
        model.UseLanguage("en");
        var w = new MainWindow(model) { Width = 1360, Height = 860 };
        // Showing the window starts the renderer, which on CI runners sometimes never finishes. Only pictures need it.
        var shots = Environment.GetEnvironmentVariable("BAGUS_SHOTS") is { Length: > 0 };
        if (shots) w.Show();
        model.Search = "loyal";
        Assert.Single(model.Found);
        model.Sample = model.Found[0];
        Assert.EndsWith("LoyaltyModule.cs", model.File);
        Assert.Contains("LoyaltyHandler", w.FindControl<TextEditor>("Editor")!.Text);
        model.Search = "";
        model.Category = model.Categories.Single(c => c.Key == "Workflows");
        Assert.All(model.Found, s => Assert.Equal("Workflows", s.Category));
        model.Category = model.Categories[0];
        model.Sample = model.Found.First(s => s.Id == "web-python");
        Assert.True(model.CanTry);
        if (shots) { w.UpdateLayout(); UiFixture.Shot(w, "gallery-desktop-en"); }
        model.UseLanguage("id");
        Assert.Equal("Galeri Pengembangan Kustom", model.T["Gallery"]);
        Assert.Equal("Aplikasi web dengan Python", model.Sample!.Title);
        Assert.Equal("Aplikasi", model.Categories[1].Title);
        if (shots) { w.UpdateLayout(); UiFixture.Shot(w, "gallery-desktop-id"); }
        model.UseLanguage("en");
        if (shots) w.Close();
        return Task.CompletedTask;
    }, CancellationToken.None);

    [Fact(Timeout = 60_000)]
    public async Task Trying_a_sample_on_a_site_that_is_not_there_says_why_and_forgets_the_password()
    {
        var model = new GalleryModel { Site = "http://127.0.0.1:9", Password = "secret" };
        model.Sample = Catalog.All.First(s => s.Try is not null);
        await model.TryAsync();
        Assert.NotEqual("", model.Status);
        Assert.Equal("", model.Password);
        Assert.False(model.Busy);
    }

    [Fact]
    public void Every_text_of_the_window_has_an_Indonesian_text()
    {
        var labels = typeof(GalleryModel).GetField("Labels", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetValue(null) as Dictionary<string, string>;
        var source = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "tools", "BagusErp.Gallery.Desktop", "GalleryModel.cs"));
        var used = System.Text.RegularExpressions.Regex.Matches(source, "Texts\\.Get\\(\"([^\"]+)\"").Select(m => m.Groups[1].Value);
        Assert.Equal("", string.Join("|", labels!.Values.Concat(used).Where(t => !Texts.Indonesia.ContainsKey(t))));
    }
}
