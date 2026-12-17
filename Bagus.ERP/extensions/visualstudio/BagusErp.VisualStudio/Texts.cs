using System.Globalization;
using System.Text.Json;

namespace BagusErp.VisualStudio;

/// <summary>Texts are English in code; i18n/id.json has the Indonesian ones. Visual Studio's language decides.</summary>
public static class Texts
{
    public static bool Indonesian => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "id";

    public static IReadOnlyDictionary<string, string> Indonesia { get; } = Load();

    private static Dictionary<string, string> Load()
    {
        using var s = typeof(Texts).Assembly.GetManifestResourceStream("i18n.id.json")!;
        return JsonSerializer.Deserialize<Dictionary<string, string>>(s)!;
    }

    public static string Get(string text) => Indonesian && Indonesia.TryGetValue(text, out var t) ? t : text;
    public static string Get(string text, params object[] args) => string.Format(CultureInfo.CurrentCulture, Get(text), args);
}
