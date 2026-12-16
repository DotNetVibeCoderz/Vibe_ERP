using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace BagusErp.DevKit;

/// <param name="Key">Short name, for example bagus-web. Templates in several languages share it.</param>
/// <param name="Item">Adds files to a plugin instead of making a project.</param>
public sealed record Template(string Folder, string Key, string Name, string Description, string Language, string Kind, bool Item, string SourceName);

/// <summary>The same templates as the package BagusErp.Templates for "dotnet new", without the need to install anything.</summary>
public static partial class Templates
{
    private const string Prefix = "template:";
    [GeneratedRegex("^[A-Za-z][A-Za-z0-9_]*(\\.[A-Za-z][A-Za-z0-9_]*)*$")] private static partial Regex ValidName();
    [GeneratedRegex("[^a-z0-9]")] private static partial Regex NotKey();

    private static readonly Dictionary<string, string> Resources = typeof(Templates).Assembly.GetManifestResourceNames().Where(n => n.StartsWith(Prefix)).ToDictionary(n => n[Prefix.Length..].Replace('\\', '/'));
    public static IReadOnlyList<Template> All { get; } = [.. Resources.Keys.Where(k => k.EndsWith("/.template.config/template.json")).Order().Select(Parse)];

    private static string Read(string path)
    {
        using var s = new StreamReader(typeof(Templates).Assembly.GetManifestResourceStream(Resources[path])!, Encoding.UTF8);
        return s.ReadToEnd();
    }

    private static Template Parse(string path)
    {
        var t = JsonNode.Parse(Read(path))!;
        var key = t["shortName"] is JsonArray a ? a[0]!.ToString() : t["shortName"]!.ToString();
        return new(path.Split('/')[0], key, t["name"]!.ToString(), t["description"]!.ToString(), t["tags"]!["language"]!.ToString(), t["classifications"]!.AsArray()[^1]!.ToString(), t["tags"]!["type"]!.ToString() == "item", t["sourceName"]!.ToString());
    }

    public static Template Get(string key, string? language = null)
    {
        var found = All.Where(t => t.Key.Equals(key, StringComparison.OrdinalIgnoreCase) || t.Key.Equals("bagus-" + key, StringComparison.OrdinalIgnoreCase)).ToList();
        if (found.Count == 0) throw new InvalidOperationException($"There is no template '{key}'.");
        return found.FirstOrDefault(t => t.Language.Equals(language ?? "C#", StringComparison.OrdinalIgnoreCase) || (language is "cs" or "csharp" && t.Language == "C#") || (language is "ts" && t.Language == "TypeScript"))
            ?? (language is null ? found[0] : throw new InvalidOperationException($"Template '{key}' is not available in {language}."));
    }

    public static bool IsValidName(string name) => name.Length <= 80 && ValidName().IsMatch(name);
    public static string KeyOf(string name) => NotKey().Replace(name.ToLowerInvariant(), "");

    /// <summary>File name → content, with the names filled in.</summary>
    /// <param name="module">For items: the namespace of the plugin they are added to.</param>
    public static SortedDictionary<string, string> Render(Template t, string name, string? module = null)
    {
        if (!IsValidName(name)) throw new InvalidOperationException($"'{name}' is not a valid name. Use letters and digits, and start with a letter.");
        if (module is not null && !IsValidName(module)) throw new InvalidOperationException($"'{module}' is not a valid name. Use letters and digits, and start with a letter.");
        string Fill(string s)
        {
            s = s.Replace(t.SourceName, name).Replace(t.SourceName.ToLowerInvariant(), KeyOf(name));
            return t.Item ? s.Replace("BagusModule", module ?? "MyPlugin").Replace("bagusmodule", KeyOf(module ?? "MyPlugin")) : s;
        }
        var files = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var path in Resources.Keys.Where(k => k.StartsWith(t.Folder + "/") && !k.Contains("/.template.config/"))) files[Fill(path[(t.Folder.Length + 1)..])] = Fill(Read(path));
        return files;
    }

    /// <summary>Writes the template into a folder. Existing files are never overwritten.</summary>
    public static IReadOnlyList<string> Create(Template t, string name, string folder, string? module = null)
    {
        var files = Render(t, name, module);
        var existing = files.Keys.FirstOrDefault(f => File.Exists(Path.Combine(folder, f)));
        if (existing is not null) throw new InvalidOperationException($"{existing} already exists in {folder}.");
        foreach (var (file, text) in files)
        {
            var path = Path.Combine(folder, file);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text, new UTF8Encoding(false));
        }
        return [.. files.Keys];
    }
}
