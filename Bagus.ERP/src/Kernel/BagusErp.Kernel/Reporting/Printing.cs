using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using BagusErp.Abstractions;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Documents;
using BagusErp.Kernel.Localization;
using BagusErp.Kernel.Metadata;
using BagusErp.Kernel.Platform;
using Microsoft.EntityFrameworkCore;
using Scriban;
using Scriban.Runtime;
using ValidationException = BagusErp.Abstractions.ValidationException;

namespace BagusErp.Kernel.Reporting;

public enum PaperSize { A4, A5, Letter, Receipt80mm }

/// <summary>How a document looks on paper: HTML with Scriban placeholders.</summary>
[ErpType("print-templates", "Print templates", Icon = "Print")]
public sealed class PrintTemplate : MasterEntity
{
    [Field("Document type", Order = 1, List = true, Required = true), MaxLength(64)] public string TypeKey { get; set; } = "";
    [Field("Paper", Order = 2, List = true)] public PaperSize Paper { get; set; }
    /// <summary>Used when somebody prints without choosing. There is one per document type.</summary>
    [Field("Standard", Order = 3, List = true)] public bool IsDefault { get; set; }
    [Field("Content (HTML)", Order = 10, Required = true, Multiline = true)] public string Content { get; set; } = "";
}

public sealed class PrintTemplateRule(ErpDbContext db, TypeRegistry types) : IRecordRule
{
    public async Task CheckAsync(AuditableEntity record, CancellationToken ct)
    {
        var t = (PrintTemplate)record;
        if (types.Find(t.TypeKey) is null) throw new ValidationException($"Unknown document type '{t.TypeKey}'.");
        PrintService.Parse(t.Content);
        if (!t.IsDefault || !t.Active) return;
        var (id, key) = (t.Id, t.TypeKey);
        foreach (var other in await db.Set<PrintTemplate>().Where(x => x.Id != id && x.TypeKey == key && x.IsDefault).ToListAsync(ct)) other.IsDefault = false;
    }
}

/// <summary>A document as text, ready to put on paper.</summary>
public sealed record PrintModel(string Title, string Number, Company Company, (string Label, string Text)[] Fields, TableColumn[] Columns, string[][] Rows, (string Label, string Text)[] Totals);

/// <summary>Prints a document with a template of the company, or as a PDF in the standard layout. Both show only what the user may see.</summary>
public sealed class PrintService(ErpDbContext db, ErpContext ctx, EntityService entities, TypeRegistry types, Localizer l, Exporter exporter)
{
    private sealed record Source(ErpTypeDescriptor Type, JsonObject Data, Company Company, Dictionary<Guid, LookupItem> Names);

    private async Task<Source> LoadAsync(string key, Guid id, CancellationToken ct)
    {
        var type = types.Get(key);
        var data = await entities.GetAsync(key, id, ct);
        var company = ctx.CompanyId;
        var names = new Dictionary<Guid, LookupItem>();
        var refs = Refs(type.Fields, data).Concat((data["lines"] as JsonArray ?? []).SelectMany(x => Refs(type.LineFields, x!.AsObject())));
        foreach (var g in refs.Distinct().GroupBy(r => r.Type)) foreach (var (_, n) in await entities.ResolveAsync(g.Key, [.. g.Select(x => x.Id)], ct)) names[n.Id] = n;
        return new(type, data, await db.Set<Company>().AsNoTracking().FirstAsync(c => c.Id == company, ct), names);
    }

    private static IEnumerable<(string Type, Guid Id)> Refs(FieldDescriptor[] fields, JsonObject o) =>
        fields.Where(f => f.Meta is { Ref: not null, RefByCode: false }).Select(f => (f.Meta.Ref!, Guid.TryParse(o[f.Name]?.ToString(), out var id) ? id : Guid.Empty)).Where(x => x.Item2 != Guid.Empty);

    private bool Visible(FieldDescriptor f) => f.Meta.Permission is null || ctx.Can(f.Meta.Permission);

    private string Text(Source s, FieldDescriptor f, JsonObject o)
    {
        var v = o[f.Name]?.ToString() ?? "";
        return f.Kind switch
        {
            _ when v.Length == 0 => "",
            FieldKind.Decimal or FieldKind.Integer => Number(decimal.Parse(v, NumberStyles.Float, CultureInfo.InvariantCulture)),
            FieldKind.Date => DateOnly.Parse(v, CultureInfo.InvariantCulture).ToString("dd MMMM yyyy", CultureInfo.CurrentCulture),
            FieldKind.DateTime => ErpClock.Show(DateTime.Parse(v, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal), ctx.TimeZone),
            FieldKind.Bool => v == "true" ? "✓" : "",
            FieldKind.Choice => l[v],
            FieldKind.Reference when !f.Meta.RefByCode => Guid.TryParse(v, out var id) && s.Names.TryGetValue(id, out var n) ? n.Name : "",
            _ => v
        };
    }

    private static string Number(decimal d) => d.ToString(decimal.Truncate(d) == d ? "N0" : "#,##0.####", CultureInfo.CurrentCulture);

    public async Task<PrintModel> ModelAsync(string key, Guid id, CancellationToken ct = default)
    {
        var s = await LoadAsync(key, id, ct);
        var lines = (s.Data["lines"] as JsonArray ?? []).Select(x => x!.AsObject()).ToList();
        var columns = s.Type.LineFields.Where(f => !f.Meta.Hidden && Visible(f) && f.Name is not ("fulfilledQty" or "invoicedQty" or "returnedQty") && lines.Any(x => Text(s, f, x) is not ("" or "0"))).ToArray();
        // A description that only repeats the item is noise.
        if (Array.Find(columns, f => f.Name == "itemId") is { } item && Array.Find(columns, f => f.Name == "description") is { } about && lines.TrueForAll(x => Text(s, about, x) == Text(s, item, x))) columns = [.. columns.Where(f => f != about)];
        var fields = s.Type.Fields.Where(f => !f.Meta.Hidden && Visible(f)).ToArray();
        bool IsTotal(FieldDescriptor f) => f.Meta is { ReadOnly: true, Order: >= 100 and < 900 } && f.Kind == FieldKind.Decimal;
        return new(l[s.Type.Meta.Title], s.Data["docNo"]?.ToString() ?? s.Data["code"]?.ToString() ?? "", s.Company,
            [.. fields.Where(f => !IsTotal(f) && f.Name is not ("docNo" or "active") && !(f.Name == "exchangeRate" && Text(s, f, s.Data) == "1")).Select(f => (l[f.Meta.Label].Value, Text(s, f, s.Data))).Where(x => x.Item2.Length > 0)],
            [.. columns.Select(f => new TableColumn(f.Name, f.Meta.Label, f.Kind is FieldKind.Decimal or FieldKind.Integer))],
            [.. lines.Select(x => columns.Select(f => Text(s, f, x)).ToArray())],
            [.. fields.Where(IsTotal).Select(f => (l[f.Meta.Label].Value, Text(s, f, s.Data)))]);
    }

    public async Task<ExportFile> PdfAsync(string key, Guid id, CancellationToken ct = default) => exporter.Document(await ModelAsync(key, id, ct));

    public Task<List<PrintTemplate>> TemplatesAsync(string key, CancellationToken ct = default) => db.Set<PrintTemplate>().AsNoTracking().Where(t => t.Active && t.TypeKey == key).OrderByDescending(t => t.IsDefault).ThenBy(t => t.Name).ToListAsync(ct);

    /// <summary>The page to print, or null when there is no template for this type.</summary>
    public async Task<string?> HtmlAsync(string key, Guid id, Guid? template = null, CancellationToken ct = default) =>
        (await TemplatesAsync(key, ct)).FirstOrDefault(x => template == null ? x.IsDefault : x.Id == template) is { } t ? await HtmlAsync(key, id, t.Content, t.Paper, ct) : null;

    internal static Template Parse(string content)
    {
        if (content.Length > 200_000) throw new ValidationException("The template is too long.");
        var t = Template.Parse(content);
        return t.HasErrors ? throw new ValidationException($"The template has an error: {t.Messages[0].Message} (line {t.Messages[0].Span.Start.Line + 1})") : t;
    }

    /// <summary>
    /// Fills a template. Values are encoded for HTML first, and the page allows no scripts and no addresses outside, so neither a template nor a
    /// customer's name can do more than show text.
    /// </summary>
    public async Task<string> HtmlAsync(string key, Guid id, string content, PaperSize paper, CancellationToken ct = default)
    {
        var parsed = Parse(content);
        var s = await LoadAsync(key, id, ct);
        static string H(string? v) => WebUtility.HtmlEncode(v ?? "");
        ScriptObject Values(FieldDescriptor[] fields, JsonObject o)
        {
            var r = new ScriptObject();
            foreach (var f in fields.Where(Visible)) r[f.Name] = H(Text(s, f, o));
            if (o["custom"] is JsonObject custom) foreach (var (k, v) in custom) r[k] = H(v?.ToString());
            return r;
        }
        static ScriptObject Raw(FieldDescriptor[] fields, JsonObject o) => fields.Where(f => f.Kind is FieldKind.Decimal or FieldKind.Integer).Aggregate(new ScriptObject(), (r, f) => { r[f.Name] = decimal.TryParse(o[f.Name]?.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : 0m; return r; });
        var labels = new ScriptObject();
        foreach (var f in s.Type.Fields.Concat(s.Type.LineFields)) labels[f.Name] = H(l[f.Meta.Label]);
        var visible = s.Type.Fields.Where(Visible).ToArray();
        var globals = new ScriptObject
        {
            ["title"] = H(l[s.Type.Meta.Title]), ["doc"] = Values(s.Type.Fields, s.Data), ["raw"] = Raw(visible, s.Data), ["label"] = labels,
            ["lines"] = new ScriptArray((s.Data["lines"] as JsonArray ?? []).Select((x, i) => { var v = Values(s.Type.LineFields, x!.AsObject()); v["no"] = i + 1; v["raw"] = Raw([.. s.Type.LineFields.Where(Visible)], x.AsObject()); return v; })),
            ["company"] = new ScriptObject { ["name"] = H(s.Company.Name), ["address"] = H(s.Company.Address), ["city"] = H(s.Company.City), ["phone"] = H(s.Company.Phone), ["email"] = H(s.Company.Email), ["taxId"] = H(s.Company.TaxId), ["currency"] = H(s.Company.Currency) },
            ["partner"] = await PartnerAsync(s, ct), ["today"] = ctx.Today.ToString("dd MMMM yyyy", CultureInfo.CurrentCulture), ["user"] = H(ctx.DisplayName)
        };
        globals.Import("number", new Func<decimal, string>(Number));
        globals.Import("words", new Func<decimal, string>(d => AmountInWords.Of(d, CultureInfo.CurrentUICulture.TwoLetterISOLanguageName)));
        globals.Import("t", new Func<string, string>(x => H(l[x])));
        var context = new TemplateContext { LoopLimit = 20_000, RecursiveLimit = 50, LimitToString = 2_000_000, RegexTimeOut = TimeSpan.FromSeconds(1), MemberRenamer = m => m.Name, StrictVariables = false, CancellationToken = ct };
        context.PushGlobal(globals);
        string body;
        try { body = await parsed.RenderAsync(context); }
        catch (Scriban.Syntax.ScriptRuntimeException e) { throw new ValidationException($"The template has an error: {e.OriginalMessage} (line {e.Span.Start.Line + 1})"); }
        var size = paper switch { PaperSize.A5 => "A5", PaperSize.Letter => "letter", PaperSize.Receipt80mm => "80mm 297mm", _ => "A4" };
        return $$"""
            <!doctype html><html lang="{{CultureInfo.CurrentUICulture.TwoLetterISOLanguageName}}"><head><meta charset="utf-8"><meta http-equiv="Content-Security-Policy" content="default-src 'none'; img-src data:; style-src 'unsafe-inline'"><title>{{H(s.Data["docNo"]?.ToString())}}</title>
            <style>@page { size: {{size}}; margin: {{(paper == PaperSize.Receipt80mm ? "3mm" : "14mm")}}; } body { margin: 0; font: {{(paper == PaperSize.Receipt80mm ? "12px" : "13px")}}/1.5 "Plus Jakarta Sans", "Segoe UI", Arial, sans-serif; color: #16203a; } table { width: 100%; border-collapse: collapse; } th { text-align: left; } .n { text-align: right; } @media screen { body { padding: 14mm; {{(paper == PaperSize.Receipt80mm ? "max-width: 74mm; padding: 4mm;" : "")}} } }</style></head><body>
            {{body}}
            </body></html>
            """;
    }

    private async Task<ScriptObject> PartnerAsync(Source s, CancellationToken ct)
    {
        var r = new ScriptObject();
        if (!Guid.TryParse(s.Data["partnerId"]?.ToString(), out var id) || await db.Set<Partner>().AsNoTracking().FirstOrDefaultAsync(p => p.Id == id, ct) is not { } p) return r;
        foreach (var (k, v) in new[] { ("code", p.Code), ("name", p.Name), ("address", p.Address), ("city", p.City), ("phone", p.Phone), ("email", p.Email), ("taxId", p.TaxId) }) r[k] = WebUtility.HtmlEncode(v ?? "");
        return r;
    }

    /// <summary>A template to start from: the fields, lines and totals of the type.</summary>
    public string Starter(string key)
    {
        var type = types.Get(key);
        string[] Names(IEnumerable<FieldDescriptor> f) => [.. f.Select(x => x.Name)];
        var head = Names(type.Fields.Where(f => !f.Meta.Hidden && f.Meta.Order is > 0 and < 100 && f.Name is not ("exchangeRate" or "warehouseId" or "partnerId") && f.Meta.Permission is null)).Take(8);
        var totals = Names(type.Fields.Where(f => f.Meta is { ReadOnly: true, Order: >= 100 and < 900 } && f.Kind == FieldKind.Decimal && f.Meta.Permission is null));
        var columns = type.LineFields.Where(f => !f.Meta.Hidden && f.Meta.Permission is null && f.Name is "itemId" or "description" or "qty" or "unitPrice" or "lineTotal" or "amount" or "accountId" or "debit" or "credit").ToArray();
        static string Cell(FieldDescriptor f, string tag, string text) => f.Kind is FieldKind.Decimal or FieldKind.Integer ? $"<{tag} class=\"n\">{text}</{tag}>" : $"<{tag}>{text}</{tag}>";
        var partner = type.Fields.Any(f => f.Name == "partnerId") ? "\n<p><b>{{ partner.name }}</b><br>{{ partner.address }} {{ partner.city }}<br>NPWP {{ partner.taxId }}</p>" : "";
        var table = columns.Length == 0 ? "" : $$$"""

            <table>
              <tr><th>No</th>{{{string.Concat(columns.Select(f => Cell(f, "th", $"{{{{ label.{f.Name} }}}}")))}}}</tr>
              {{ for line in lines }}
              <tr><td>{{ line.no }}</td>{{{string.Concat(columns.Select(f => Cell(f, "td", $"{{{{ line.{f.Name} }}}}")))}}}</tr>
              {{ end }}
            </table>
            """;
        return $$$"""
            <style>
              h1 { font-size: 22px; margin: 0; } header { display: flex; justify-content: space-between; border-bottom: 3px solid #16254a; padding-bottom: 10px; }
              td, th { padding: 6px 4px; border-bottom: 1px solid #dde3ef; } .totals { width: 45%; margin-left: auto; } .sign { margin-top: 60px; display: flex; justify-content: space-between; }
            </style>
            <header>
              <div><b>{{ company.name }}</b><br>{{ company.address }}<br>NPWP {{ company.taxId }}</div>
              <div class="n"><h1>{{ title }}</h1>{{ doc.docNo }}<br>{{ doc.date }}</div>
            </header>{{{partner}}}
            <p>{{{string.Join("<br>", head.Select(n => $"{{{{ if doc.{n} != \"\" }}}}{{{{ label.{n} }}}}: {{{{ doc.{n} }}}}{{{{ end }}}}"))}}}</p>{{{table}}}
            <table class="totals">{{{string.Concat(totals.Select(n => $"\n  <tr><td>{{{{ label.{n} }}}}</td><td class=\"n\">{{{{ doc.{n} }}}}</td></tr>"))}}}
            </table>{{{(totals.Contains("total") ? "\n<p><i>{{ words raw.total }}</i></p>" : "")}}}
            <div class="sign"><span>{{ t "Prepared by" }}<br><br><br>{{ user }}</span><span>{{ t "Received by" }}<br><br><br>____________________</span></div>
            """;
    }
}

/// <summary>Amounts written out, as receipts in Indonesia need them (terbilang).</summary>
public static class AmountInWords
{
    private static readonly string[] Id = ["", "satu", "dua", "tiga", "empat", "lima", "enam", "tujuh", "delapan", "sembilan", "sepuluh", "sebelas"];
    private static readonly string[] En = ["", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve", "thirteen", "fourteen", "fifteen", "sixteen", "seventeen", "eighteen", "nineteen"];
    private static readonly string[] Tens = ["", "", "twenty", "thirty", "forty", "fifty", "sixty", "seventy", "eighty", "ninety"];

    public static string Of(decimal amount, string language)
    {
        var id = language == "id";
        var whole = decimal.Truncate(Math.Abs(amount));
        if (whole >= 1_000_000_000_000_000m) return amount.ToString("N0", CultureInfo.CurrentCulture);
        var cents = (int)decimal.Truncate((Math.Abs(amount) - whole) * 100);
        var n = (long)whole;
        var text = n == 0 ? id ? "nol" : "zero" : id ? Indonesian(n) : English(n);
        if (cents > 0) text += id ? $" koma {(cents < 10 ? "nol " : "")}{Indonesian(cents % 10 == 0 ? cents / 10 : cents)}" : $" and {cents}/100";
        return (amount < 0 ? "minus " : "") + text;
    }

    private static string Join(string a, string b) => b.Length == 0 ? a : $"{a} {b}";

    private static string Indonesian(long n) => n switch
    {
        < 12 => Id[n],
        < 20 => Id[n - 10] + " belas",
        < 100 => Join(Id[n / 10] + " puluh", Indonesian(n % 10)),
        < 200 => Join("seratus", Indonesian(n - 100)),
        < 1000 => Join(Id[n / 100] + " ratus", Indonesian(n % 100)),
        < 2000 => Join("seribu", Indonesian(n - 1000)),
        < 1_000_000 => Join(Indonesian(n / 1000) + " ribu", Indonesian(n % 1000)),
        < 1_000_000_000 => Join(Indonesian(n / 1_000_000) + " juta", Indonesian(n % 1_000_000)),
        < 1_000_000_000_000 => Join(Indonesian(n / 1_000_000_000) + " miliar", Indonesian(n % 1_000_000_000)),
        _ => Join(Indonesian(n / 1_000_000_000_000) + " triliun", Indonesian(n % 1_000_000_000_000))
    };

    private static string English(long n) => n switch
    {
        < 20 => En[n],
        < 100 => n % 10 == 0 ? Tens[n / 10] : $"{Tens[n / 10]}-{En[n % 10]}",
        < 1000 => Join(En[n / 100] + " hundred", English(n % 100)),
        < 1_000_000 => Join(English(n / 1000) + " thousand", English(n % 1000)),
        < 1_000_000_000 => Join(English(n / 1_000_000) + " million", English(n % 1_000_000)),
        < 1_000_000_000_000 => Join(English(n / 1_000_000_000) + " billion", English(n % 1_000_000_000)),
        _ => Join(English(n / 1_000_000_000_000) + " trillion", English(n % 1_000_000_000_000))
    };
}
