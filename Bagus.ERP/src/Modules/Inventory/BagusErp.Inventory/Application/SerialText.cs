using System.Globalization;
using System.Text.RegularExpressions;
using BagusErp.Abstractions;

namespace BagusErp.Inventory.Application;

/// <summary>Reads serial numbers as people type or scan them: separated by commas, semicolons or new lines, with ranges such as SN001..SN020.
/// Always upper case, so a scanner and a person mean the same unit on every database.</summary>
public static partial class SerialText
{
    private const int Max = 5000;

    [GeneratedRegex(@"^(.*?)(\d+)$")] private static partial Regex Numbered();

    public static List<string> Parse(string? text)
    {
        var result = new List<string>();
        foreach (var part in (text ?? "").ToUpperInvariant().Split([',', ';', '\n', '\r', '\t'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var ends = part.Split("..", 2, StringSplitOptions.TrimEntries);
            if (ends.Length == 1) { result.Add(part); continue; }
            Match a = Numbered().Match(ends[0]), b = Numbered().Match(ends[1]);
            if (!a.Success || !b.Success || a.Groups[1].Value != b.Groups[1].Value || a.Groups[2].Length > 18 || b.Groups[2].Length > 18) throw new ValidationException($"'{part}' is not a range of serial numbers. Write for example SN001..SN020.");
            long first = long.Parse(a.Groups[2].Value, CultureInfo.InvariantCulture), last = long.Parse(b.Groups[2].Value, CultureInfo.InvariantCulture);
            if (last < first || last - first >= Max) throw new ValidationException($"'{part}' is not a range of serial numbers. Write for example SN001..SN020.");
            for (var n = first; n <= last; n++) result.Add(a.Groups[1].Value + n.ToString(CultureInfo.InvariantCulture).PadLeft(a.Groups[2].Length, '0'));
        }
        if (result.Count > Max) throw new ValidationException($"One line can have at most {Max} serial numbers.");
        if (result.GroupBy(s => s).FirstOrDefault(g => g.Count() > 1) is { } twice) throw new ValidationException($"The serial number {twice.Key} appears twice.");
        return result;
    }
}
