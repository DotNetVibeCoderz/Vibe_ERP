using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace BagusAppGen.Views;

/// <summary>Headings, lists, bold, code and code blocks: what a model writes in a chat. Links stay plain text, so nothing can be disguised.</summary>
public sealed partial class Markdown : StackPanel
{
    public static readonly StyledProperty<string> TextProperty = AvaloniaProperty.Register<Markdown, string>(nameof(Text), "");
    public string Text { get => GetValue(TextProperty); set => SetValue(TextProperty, value); }
    [GeneratedRegex(@"\*\*(.+?)\*\*|`([^`]+)`")] private static partial Regex Inline();

    public Markdown() => Spacing = 6;
    static Markdown() => TextProperty.Changed.AddClassHandler<Markdown>((m, _) => m.Render());

    private void Render()
    {
        Children.Clear();
        List<string>? code = null;
        var plain = new List<string>();
        void Flush() { if (plain.Count > 0) Children.Add(Block(string.Join('\n', plain))); plain.Clear(); }
        foreach (var line in Text.Split('\n').Select(l => l.TrimEnd('\r')))
        {
            if (line.TrimStart().StartsWith("```"))
            {
                if (code is null) { Flush(); code = []; } else { Children.Add(Code(string.Join('\n', code))); code = null; }
            }
            else if (code is not null) code.Add(line);
            else if (line.Trim().Length == 0) Flush();
            else if (line.StartsWith('#')) { Flush(); var b = Block(line.TrimStart('#', ' ')); b.FontWeight = FontWeight.Bold; Children.Add(b); }
            else if (line.TrimStart() is ['-' or '*', ' ', ..] item) { Flush(); Children.Add(Block("•  " + item[2..], 12 + (line.Length - line.TrimStart().Length) * 5)); }
            else plain.Add(line);
        }
        Flush();
        if (code is not null) Children.Add(Code(string.Join('\n', code)));
    }

    private static Control Code(string text)
    {
        var b = new Border { CornerRadius = new(6), Padding = new(10, 8), Child = new ScrollViewer { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, Content = new SelectableTextBlock { Text = text, FontFamily = Mono, FontSize = 12 } } };
        b[!Border.BackgroundProperty] = b.GetResourceObservable("CodeBack").ToBinding();
        return b;
    }

    private static SelectableTextBlock Block(string text, double indent = 0)
    {
        var t = new SelectableTextBlock { TextWrapping = TextWrapping.Wrap, Margin = new(indent, 0, 0, 0), LineHeight = 20, Inlines = [] };
        var at = 0;
        foreach (Match m in Inline().Matches(text))
        {
            t.Inlines.Add(new Run(text[at..m.Index]));
            t.Inlines.Add(m.Groups[1].Success ? new Run(m.Groups[1].Value) { FontWeight = FontWeight.Bold } : new Run(m.Groups[2].Value) { FontFamily = Mono });
            at = m.Index + m.Length;
        }
        t.Inlines.Add(new Run(text[at..]));
        return t;
    }

    private static FontFamily Mono => Application.Current!.TryGetResource("Mono", null, out var f) ? (FontFamily)f! : FontFamily.Default;
}
