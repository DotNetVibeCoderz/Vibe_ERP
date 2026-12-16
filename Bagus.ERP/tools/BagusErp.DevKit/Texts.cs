using System.Globalization;
using System.Reflection;
using System.Text.Json;

namespace BagusErp.DevKit;

/// <summary>Texts of a desktop tool. English is the key; other languages come from embedded i18n files.</summary>
public sealed class Texts(Assembly assembly)
{
    private Dictionary<string, string> _map = [];
    public string Language { get; private set; } = "en";

    /// <param name="language">"en", "id" or empty for the language of the system.</param>
    public void Use(string? language)
    {
        Language = string.IsNullOrEmpty(language) ? CultureInfo.CurrentUICulture.TwoLetterISOLanguageName : language;
        using var s = assembly.GetManifestResourceStream($"i18n.{Language}.json");
        _map = s is null ? [] : JsonSerializer.Deserialize<Dictionary<string, string>>(s)!;
    }

    public string this[string text] => _map.GetValueOrDefault(text, text);
    public string this[string text, params object?[] values] => string.Format(CultureInfo.CurrentCulture, this[text], values);
}
