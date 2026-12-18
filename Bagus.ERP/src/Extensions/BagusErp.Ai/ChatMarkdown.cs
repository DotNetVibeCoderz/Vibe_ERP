using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using Ganss.Xss;
using Markdig;

namespace BagusErp.Ai;

/// <summary>
/// Markdown of the chat as safe HTML. Raw HTML in the text is shown as text, the result is sanitised, and then links open in a new tab,
/// links and pictures of video or audio files become players, code blocks get a language label and a copy button, wide tables scroll.
/// </summary>
public static class ChatMarkdown
{
    private static readonly MarkdownPipeline Pipeline = MakePipeline();

    private static MarkdownPipeline MakePipeline()
    {
        var b = new MarkdownPipelineBuilder().UseAdvancedExtensions().UseSoftlineBreakAsHardlineBreak().DisableHtml();
        // Players are made below, after sanitising; Markdig's own would be stripped (and would embed other sites).
        b.Extensions.RemoveAll(e => e is Markdig.Extensions.MediaLinks.MediaLinkExtension);
        return b.Build();
    }
    private static readonly string[] Video = [".mp4", ".webm", ".ogv", ".mov", ".m4v"];
    private static readonly string[] Audio = [".mp3", ".wav", ".ogg", ".oga", ".m4a", ".aac", ".flac", ".opus"];

    private static readonly HtmlSanitizer Sanitizer = Make();

    private static HtmlSanitizer Make()
    {
        var s = new HtmlSanitizer();
        s.AllowedSchemes.Clear();
        foreach (var scheme in new[] { "http", "https", "mailto", "tel" }) s.AllowedSchemes.Add(scheme);
        s.AllowedAttributes.Add("class");
        s.AllowedAttributes.Add("align");
        s.AllowedTags.Remove("form");
        return s;
    }

    public static string ToHtml(string? markdown, string copyLabel = "Copy")
    {
        if (string.IsNullOrWhiteSpace(markdown)) return "";
        var html = Sanitizer.Sanitize(Markdown.ToHtml(markdown, Pipeline));
        var doc = new HtmlParser().ParseDocument("<!DOCTYPE html><html><body>" + html + "</body></html>");

        foreach (var a in doc.QuerySelectorAll("a[href]").ToArray())
        {
            var href = a.GetAttribute("href")!;
            if (Media(href) is { } kind && a.ParentElement is { LocalName: "p" } p && p.ChildElementCount == 1 && p.TextContent.Trim() == a.TextContent.Trim())
            {
                p.Replace(Player(doc, kind, href, a.TextContent));
                continue;
            }
            if (href.StartsWith("http", StringComparison.OrdinalIgnoreCase)) { a.SetAttribute("target", "_blank"); a.SetAttribute("rel", "noopener noreferrer nofollow"); }
        }
        foreach (var img in doc.QuerySelectorAll("img[src]").ToArray())
        {
            var src = img.GetAttribute("src")!;
            if (Media(src) is { } kind) { img.Replace(Player(doc, kind, src, img.GetAttribute("alt") ?? "")); continue; }
            img.SetAttribute("loading", "lazy");
            img.SetAttribute("referrerpolicy", "no-referrer");
        }
        foreach (var pre in doc.QuerySelectorAll("pre").ToArray())
        {
            var language = pre.QuerySelector("code")?.ClassList.FirstOrDefault(c => c.StartsWith("language-", StringComparison.Ordinal))?["language-".Length..] ?? "";
            var box = doc.CreateElement("div");
            box.ClassName = "md-code";
            var head = doc.CreateElement("div");
            head.ClassName = "md-code-head";
            var label = doc.CreateElement("span");
            label.TextContent = language;
            var button = doc.CreateElement("button");
            button.SetAttribute("type", "button");
            button.ClassName = "md-copy";
            button.TextContent = copyLabel;
            head.AppendChild(label);
            head.AppendChild(button);
            pre.Replace(box);
            box.AppendChild(head);
            box.AppendChild(pre);
        }
        foreach (var table in doc.QuerySelectorAll("table").ToArray())
        {
            var wrap = doc.CreateElement("div");
            wrap.ClassName = "md-table";
            table.Replace(wrap);
            wrap.AppendChild(table);
        }
        return doc.Body!.InnerHtml;
    }

    private static string? Media(string url)
    {
        var path = url.Split('?', '#')[0];
        var ext = Path.GetExtension(path).ToLowerInvariant();
        return Video.Contains(ext) ? "video" : Audio.Contains(ext) ? "audio" : null;
    }

    private static IElement Player(IDocument doc, string kind, string url, string title)
    {
        var e = doc.CreateElement(kind);
        e.SetAttribute("controls", "");
        e.SetAttribute("preload", "metadata");
        e.SetAttribute("src", url);
        if (title.Length > 0) e.SetAttribute("title", title);
        e.ClassName = "md-media";
        return e;
    }
}
