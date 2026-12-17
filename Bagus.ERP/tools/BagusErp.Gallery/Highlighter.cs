using System.Text.RegularExpressions;

namespace BagusErp.Gallery;

/// <summary>A piece of code with its kind, for colouring. Kinds: text, comment, string, keyword, number, type.</summary>
public sealed record Token(string Kind, string Text);

/// <summary>Enough colouring to read samples: comments, strings, keywords and numbers per language. Not a parser.</summary>
public static partial class Highlighter
{
    private static readonly Dictionary<string, string> Keywords = new()
    {
        ["cs"] = "abstract as async await base bool break case catch class const continue decimal default do double else enum event false finally for foreach get if in init int interface internal is long namespace new null object override params partial private protected public readonly record required return sealed set static string switch this throw true try typeof using var virtual void when where while with yield",
        ["ts"] = "as async await break case catch class const continue default else export extends false finally for from function if import in interface let new null of private public readonly return static switch this throw true try type typeof undefined var void while",
        ["py"] = "and as async await break class continue def del elif else except False finally for from if import in is lambda None not or pass raise return True try while with yield",
        ["go"] = "break case chan const continue default defer else fallthrough for func go if import interface map nil package range return select struct switch type var true false",
        ["java"] = "abstract boolean break case catch class continue default do double else extends false final finally for if implements import instanceof int interface long new null package private protected public record return static super switch this throw true try var void while",
        ["json"] = "true false null"
    };

    public static string LanguageOf(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".cs" or ".razor" => "cs", ".ts" or ".js" or ".mjs" => "ts", ".py" => "py", ".go" => "go", ".java" => "java", ".json" or ".csproj" or ".xml" or ".md" => "json", _ => ""
    };

    [GeneratedRegex("""(?<comment>//[^\n]*|/\*.*?\*/|#[^\n]*)|(?<string>@?"(?:[^"\\\n]|\\.)*"|'(?:[^'\\\n]|\\.)*'|`[^`]*`)|(?<number>\b\d+(?:\.\d+)?m?\b)|(?<word>\b[A-Za-z_][A-Za-z0-9_]*\b)""", RegexOptions.Singleline)]
    private static partial Regex Pattern();

    public static IEnumerable<Token> Tokens(string code, string path)
    {
        var language = LanguageOf(path);
        var words = Keywords.TryGetValue(language, out var k) ? k.Split(' ').ToHashSet() : [];
        var at = 0;
        foreach (Match m in Pattern().Matches(code))
        {
            if (m.Index > at) yield return new("text", code[at..m.Index]);
            at = m.Index + m.Length;
            if (m.Groups["comment"].Success && (m.Value[0] != '#' || language == "py")) yield return new("comment", m.Value);
            else if (m.Groups["comment"].Success) yield return new("text", m.Value);
            else if (m.Groups["string"].Success) yield return new("string", m.Value);
            else if (m.Groups["number"].Success) yield return new("number", m.Value);
            else if (words.Contains(m.Value)) yield return new("keyword", m.Value);
            else if (char.IsUpper(m.Value[0]) && language is "cs" or "java" or "ts" or "go") yield return new("type", m.Value);
            else yield return new("text", m.Value);
        }
        if (at < code.Length) yield return new("text", code[at..]);
    }
}
