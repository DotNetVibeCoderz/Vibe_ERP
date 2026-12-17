using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using BagusErp.Abstractions;
using BagusErp.Kernel.Data;
using Microsoft.EntityFrameworkCore;

namespace BagusErp.Kernel.Platform;

public enum ArticleAudience { Staff, Customers, Everyone }

/// <summary>A how-to or an answer. Articles for customers or everyone are on the public knowledge base page once published.</summary>
[ErpType("articles", "Articles", Icon = "MenuBook")]
public sealed class Article : MasterEntity
{
    [Field("Category", Order = 1, List = true), MaxLength(128)] public string? Category { get; set; }
    [Field("Audience", Order = 2, List = true)] public ArticleAudience Audience { get; set; }
    [Field("Published", Order = 3, List = true)] public bool Published { get; set; }
    /// <summary>Plain text with simple marks: # heading, - list, **bold**, blank lines between paragraphs.</summary>
    [Field("Text", Order = 4, Required = true, Multiline = true)] public string Body { get; set; } = "";
    [Field("Tags", Order = 5), MaxLength(256)] public string? Tags { get; set; }
}

/// <summary>A document kept with its versions: a contract, a certificate, a procedure. Files are the attachments of the record; the newest is the current version.</summary>
[ErpType("documents", "Documents", Icon = "FolderOpen")]
public sealed class StoredDocument : MasterEntity
{
    [Field("Folder", Order = 1, List = true), MaxLength(256)] public string? Folder { get; set; }
    [Field("Tags", Order = 2, List = true), MaxLength(256)] public string? Tags { get; set; }
    [Field("Partner", Order = 3, List = true, Ref = "partners")] public Guid? PartnerId { get; set; }
    [Field("Valid until", Order = 4, List = true)] public DateOnly? ValidUntil { get; set; }
    [Field("Owner", Order = 5), MaxLength(128)] public string? Owner { get; set; }
    [Field("Notes", Order = 6, Multiline = true)] public string? Notes { get; set; }
}

public sealed record ArticleView(Guid Id, string Code, string Title, string? Category, string Html, string Excerpt);

public sealed partial class KnowledgeService(ErpDbContext db, ErpContext ctx)
{
    [GeneratedRegex(@"\*\*(.+?)\*\*")] private static partial Regex Bold();

    /// <summary>The small markup of articles as HTML. Text is encoded first, so an article cannot carry markup of its own.</summary>
    public static string Html(string body)
    {
        var sb = new StringBuilder();
        var list = false;
        foreach (var block in body.Replace("\r", "").Split("\n\n"))
            foreach (var raw in block.Split('\n'))
            {
                var line = Bold().Replace(WebUtility.HtmlEncode(raw.TrimEnd()), "<b>$1</b>");
                if (line.StartsWith("- ")) { if (!list) { sb.Append("<ul>"); list = true; } sb.Append($"<li>{line[2..]}</li>"); continue; }
                if (list) { sb.Append("</ul>"); list = false; }
                if (line.Length == 0) continue;
                sb.Append(line.StartsWith("## ") ? $"<h3>{line[3..]}</h3>" : line.StartsWith("# ") ? $"<h2>{line[2..]}</h2>" : $"<p>{line}</p>");
            }
        if (list) sb.Append("</ul>");
        return sb.ToString();
    }

    private static ArticleView View(Article a)
    {
        var plain = string.Join(' ', a.Body.Replace("\r", "").Split('\n').Select(l => l.TrimStart('#', '-', ' ').Replace("**", "")).Where(l => l.Length > 0));
        return new(a.Id, a.Code, a.Name, a.Category, Html(a.Body), plain.Length > 160 ? plain[..160] + "…" : plain);
    }

    /// <summary>Published articles matching every word, title matches first. Staff see staff articles too; outside readers only theirs.</summary>
    public async Task<List<ArticleView>> SearchAsync(string? text, bool outside, CancellationToken ct = default)
    {
        if (!outside) ctx.Require("platform.articles.read");
        var q = db.Set<Article>().AsNoTracking().Where(a => a.Active && a.Published);
        if (outside) q = q.Where(a => a.Audience != ArticleAudience.Staff);
        foreach (var word in (text ?? "").ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(6))
            q = q.Where(a => a.Name.ToLower().Contains(word) || a.Body.ToLower().Contains(word) || (a.Tags != null && a.Tags.ToLower().Contains(word)));
        var words = (text ?? "").ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return [.. (await q.Take(200).ToListAsync(ct)).OrderByDescending(a => words.Count(w => a.Name.ToLowerInvariant().Contains(w))).ThenBy(a => a.Category).ThenBy(a => a.Name).Take(50).Select(View)];
    }
}
