using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using BagusErp.Client;
using BagusErp.DevKit;

namespace BagusErp.Gallery;

/// <summary>A call to the API that shows the sample's subject on a real site.</summary>
public sealed record TryCall(string Method, string Path, bool WorkflowBody = false);

/// <summary>
/// One sample. Its code is never a copy: it comes from a template, a ready-made workflow or a sample project of the repository, which are all
/// built and tested, so the gallery cannot show code that no longer works.
/// </summary>
public sealed class Sample
{
    public required string Id { get; init; }
    public required string Category { get; init; }
    public required IReadOnlyDictionary<string, string> TitleText { get; init; }
    public required IReadOnlyDictionary<string, string> SummaryText { get; init; }
    public required string[] Tags { get; init; }
    public TryCall? Try { get; init; }
    internal JsonObject Source { get; init; } = [];

    public string Title => Text(TitleText);
    public string Summary => Text(SummaryText);
    public string Language => Source["language"]?.ToString() ?? (Source["workflow"] is not null ? "JSON" : "C#");
    private static string Text(IReadOnlyDictionary<string, string> t) => t.GetValueOrDefault(Texts.Language) ?? t["en"];

    private IReadOnlyDictionary<string, string>? _files;
    /// <summary>Path and content of every file, in a stable order.</summary>
    public IReadOnlyDictionary<string, string> Files => _files ??= Catalog.Load(this);
}

public static class Catalog
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);
    private static readonly Lazy<IReadOnlyList<Sample>> Samples = new(Read);
    public static IReadOnlyList<Sample> All => Samples.Value;
    public static IReadOnlyList<string> Categories => [.. All.Select(s => s.Category).Distinct()];

    private static string Resource(string name)
    {
        using var s = typeof(Catalog).Assembly.GetManifestResourceStream(name) ?? throw new InvalidOperationException($"{name} is not in the gallery.");
        return new StreamReader(s, Encoding.UTF8).ReadToEnd();
    }

    private static List<Sample> Read() => [.. JsonNode.Parse(Resource("catalog.json"))!.AsArray().Select(n => new Sample
    {
        Id = n!["id"]!.ToString(), Category = n["category"]!.ToString(), Tags = n["tags"]!.Deserialize<string[]>()!,
        TitleText = n["title"]!.Deserialize<Dictionary<string, string>>()!, SummaryText = n["summary"]!.Deserialize<Dictionary<string, string>>()!,
        Try = n["try"]?.Deserialize<TryCall>(Web), Source = n["source"]!.AsObject()
    })];

    internal static IReadOnlyDictionary<string, string> Load(Sample s)
    {
        if (s.Source["template"]?.ToString() is { } key)
        {
            var t = Templates.Get(key, s.Source["language"]?.ToString());
            return Templates.Render(t, t.Item ? "Vehicle" : "Acme", t.Item ? "Acme.Fleet" : null).Where(f => !f.Key.EndsWith(".gitignore", StringComparison.Ordinal)).ToDictionary();
        }
        if (s.Source["workflow"]?.ToString() is { } workflow)
        {
            var w = JsonNode.Parse(Resource("workflow-templates.json"))!.AsArray().First(x => x!["key"]!.ToString() == workflow)!;
            var file = new JsonObject { ["code"] = workflow, ["name"] = w["title"]!.ToString(), ["active"] = true };
            foreach (var (k, v) in w["fields"]!.AsObject()) file[k] = v?.DeepClone();
            return new Dictionary<string, string> { [workflow + ".workflow.json"] = file.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }) + "\n" };
        }
        return s.Source["files"]!.AsArray().Select(f => f!.ToString()).ToDictionary(f => f, f => Resource("file:" + f));
    }

    /// <summary>All files of a sample as a zip, ready to open in an editor.</summary>
    public static byte[] Zip(Sample s)
    {
        using var data = new MemoryStream();
        using (var zip = new ZipArchive(data, ZipArchiveMode.Create))
            foreach (var (path, content) in s.Files)
            {
                using var w = new StreamWriter(zip.CreateEntry(s.Id + "/" + path.Replace('\\', '/')).Open(), new UTF8Encoding(false));
                w.Write(content);
            }
        return data.ToArray();
    }

    /// <summary>Runs the sample's call on a site, with the rights of the client.</summary>
    public static async Task<JsonNode?> TryAsync(Sample s, BagusClient erp, CancellationToken ct = default)
    {
        var call = s.Try ?? throw new InvalidOperationException(Texts.Get("This sample has no call to try."));
        object? body = call.WorkflowBody ? JsonNode.Parse(s.Files.Values.First())!["steps"] : null;
        return await erp.JsonAsync(new HttpMethod(call.Method), call.Path, body, ct);
    }

    public static IEnumerable<Sample> Search(string? text, string? category) => All.Where(s =>
        (string.IsNullOrEmpty(category) || s.Category == category) &&
        (string.IsNullOrWhiteSpace(text) || $"{s.Title} {s.Summary} {s.Language} {string.Join(' ', s.Tags)}".Contains(text.Trim(), StringComparison.CurrentCultureIgnoreCase)));
}

/// <summary>Texts are English in code; i18n/id.json has the Indonesian ones.</summary>
public static class Texts
{
    public static string Language => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "id" ? "id" : "en";
    public static IReadOnlyDictionary<string, string> Indonesia { get; } = JsonSerializer.Deserialize<Dictionary<string, string>>(typeof(Texts).Assembly.GetManifestResourceStream("i18n.id.json")!)!;
    public static string Get(string text) => Language == "id" && Indonesia.TryGetValue(text, out var t) ? t : text;
    public static string Get(string text, params object[] args) => string.Format(CultureInfo.CurrentCulture, Get(text), args);
}
