using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using BagusErp.DevKit;

namespace BagusAppGen.Tests;

public partial class TextTests
{
    [GeneratedRegex("""\bT\["((?:[^"\\]|\\.)+)"|\{l:T '([^']+)'\}|^ +"\w+" => "([^"]+)"|, "\w+" => "([A-Z][^"]+)"|(?:InvalidOperationException|FormatException|HttpRequestException)\("((?:[^"\\]|\\.)+)"\)""", RegexOptions.Multiline)] private static partial Regex Texts();

    private static string Root([CallerFilePath] string here = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "../../tools"));

    [Theory]
    [InlineData("BagusAppGen", true)]
    public void Every_text_has_an_Indonesian_translation(string project, bool templates)
    {
        var known = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(Root(), project, "i18n", "id.json")))!;
        var files = Directory.EnumerateFiles(Path.Combine(Root(), project), "*.*", SearchOption.AllDirectories).Where(f => Path.GetExtension(f) is ".cs" or ".axaml" or ".razor" && !Regex.IsMatch(f, @"[\\/](obj|bin|Ai[\\/](Tools|Workspace|Calculator))"));
        var used = files.SelectMany(f => Texts().Matches(File.ReadAllText(f)).Select(m => m.Groups.Values.Skip(1).First(g => g.Success).Value.Replace("\\\"", "\""))).ToHashSet();
        if (templates) foreach (var t in Templates.All.Where(t => !t.Item)) { used.Add(t.Name); used.Add(t.Description); }
        var missing = used.Where(t => !known.ContainsKey(t)).Order().ToList();
        Assert.True(missing.Count == 0, "Missing: " + JsonSerializer.Serialize(missing));
    }
}
