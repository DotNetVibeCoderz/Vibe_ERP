using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using BagusErp.Client;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BagusErp.Gallery.Desktop;

public sealed record CategoryChoice(string? Key, string Title, int Count);

/// <summary>What the window shows: samples found by search and category, the chosen sample and file, and the result of trying it.</summary>
public sealed partial class GalleryModel : ObservableObject
{
    public ObservableCollection<CategoryChoice> Categories { get; } = [];
    public ObservableCollection<Sample> Found { get; } = [];
    public ObservableCollection<string> Files { get; } = [];

    [ObservableProperty] private string _search = "";
    [ObservableProperty] private CategoryChoice? _category;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasSample), nameof(CanTry))] private Sample? _sample;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Code))] private string? _file;
    [ObservableProperty] private string _site = "http://localhost:5080";
    [ObservableProperty] private string _user = "admin";
    [ObservableProperty] private string _password = "";
    [ObservableProperty] private string _result = "";
    [ObservableProperty] private string _status = "";
    [ObservableProperty] private bool _busy;
    [ObservableProperty] private Dictionary<string, string> _t = [];

    public bool HasSample => Sample is not null;
    public bool CanTry => Sample?.Try is not null;
    public string Code => Sample is not null && File is not null && Sample.Files.TryGetValue(File, out var c) ? c : "";
    public bool Indonesian => Texts.Language == "id";

    /// <summary>Set by the window: copies text to the clipboard and asks where to save a file.</summary>
    public Func<string, Task>? Copy { get; set; }
    public Func<string, Task<Stream?>>? SaveAs { get; set; }

    /// <summary>Texts of the window by short key, because bindings cannot index with spaces.</summary>
    private static readonly Dictionary<string, string> Labels = new() { ["Gallery"] = "Custom Development Gallery", ["Search"] = "Search samples", ["CopyFile"] = "Copy file", ["SaveAll"] = "Save all files…", ["TryIt"] = "Try it on a site", ["Site"] = "Site", ["User"] = "User name", ["Password"] = "Password", ["Run"] = "Run", ["Choose"] = "Choose a sample on the left." };

    public GalleryModel()
    {
        UseLanguage(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "id" ? "id" : "en");
    }

    [RelayCommand]
    public void UseLanguage(string language)
    {
        // Lists bound to the window clear their selection when their items are replaced, so remember it first.
        var keep = Sample;
        var chosen = Category?.Key;
        _quiet = true;
        var culture = CultureInfo.GetCultureInfo(language == "id" ? "id-ID" : "en-US");
        (CultureInfo.CurrentUICulture, CultureInfo.DefaultThreadCurrentUICulture) = (culture, culture);
        T = Labels.ToDictionary(l => l.Key, l => Texts.Get(l.Value));
        Categories.Clear();
        Categories.Add(new(null, Texts.Get("All"), Catalog.All.Count));
        foreach (var c in Catalog.Categories) Categories.Add(new(c, Texts.Get(c), Catalog.All.Count(s => s.Category == c)));
        Category = Categories.First(c => c.Key == chosen);
        _quiet = false;
        OnPropertyChanged(nameof(Indonesian));
        Refresh(keep);
    }

    partial void OnSearchChanged(string value) => Refresh();
    private bool _quiet;
    partial void OnCategoryChanged(CategoryChoice? value) { if (!_quiet) Refresh(); }

    partial void OnSampleChanged(Sample? value)
    {
        Files.Clear();
        if (value is null) { File = null; return; }
        foreach (var f in value.Files.Keys.OrderBy(Rank).ThenBy(k => k)) Files.Add(f);
        File = Files.FirstOrDefault();
        Result = "";
        Status = "";
    }

    private void Refresh(Sample? keep = null)
    {
        keep ??= Sample;
        Found.Clear();
        foreach (var s in Catalog.Search(Search, Category?.Key)) Found.Add(s);
        Sample = keep is not null && Found.Contains(keep) ? keep : null;
        // The title and summary follow the language even when the sample stays the same.
        OnPropertyChanged(nameof(Sample));
    }

    /// <summary>Code first, then the files around it.</summary>
    public static int Rank(string path) => Highlighter.LanguageOf(path) switch { "json" when path.EndsWith(".workflow.json", StringComparison.Ordinal) => 0, "json" => 3, "" => 4, _ => path.Contains("Test", StringComparison.Ordinal) ? 2 : path.EndsWith(".razor", StringComparison.Ordinal) ? 1 : 0 };

    [RelayCommand]
    private async Task CopyFileAsync()
    {
        if (Copy is null || Code.Length == 0) return;
        await Copy(Code);
        Status = Texts.Get("Copied {0}.", Path.GetFileName(File ?? ""));
    }

    [RelayCommand]
    private async Task SaveAllAsync()
    {
        if (Sample is null || SaveAs is null) return;
        await using var stream = await SaveAs(Sample.Id + ".zip");
        if (stream is null) return;
        await stream.WriteAsync(Catalog.Zip(Sample));
        Status = Texts.Get("Saved {0} files.", Sample.Files.Count);
    }

    /// <summary>Runs the sample's call on the site with the given account. The password is cleared afterwards.</summary>
    [RelayCommand]
    public async Task TryAsync()
    {
        if (Sample?.Try is null) return;
        (Busy, Result, Status) = (true, "", "");
        try
        {
            using var erp = new BagusClient(new BagusOptions { BaseUrl = new Uri(Site.Trim()), UserName = User.Trim(), Password = Password, MaxRetries = 0 });
            var r = await Catalog.TryAsync(Sample, erp);
            var text = r?.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }) ?? "";
            Result = text.Length > 50_000 ? text[..50_000] + "\n…" : text;
            Status = Texts.Get("{0} {1} answered.", Sample.Try.Method, Sample.Try.Path);
        }
        catch (Exception e) when (e is BagusException or HttpRequestException or InvalidOperationException or UriFormatException or TaskCanceledException)
        {
            Status = e is BagusException b ? $"{b.Message} ({(int)b.Status})" : e.Message;
        }
        finally { (Busy, Password) = (false, ""); }
    }
}
