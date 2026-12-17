using System.Globalization;
using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml;
using BagusErp.Abstractions;
using BagusErp.Kernel.Documents;
using BagusErp.Kernel.Security;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BagusErp.Kernel.Api;

/// <summary>
/// A read-only OData v4 feed of every type the caller may read, for Power BI, Excel and other BI tools. It is a thin translation onto
/// <see cref="EntityService"/>: permissions, branch limits and hidden fields apply as everywhere else. Supported: $select, $filter with
/// eq, ne, gt, ge, lt, le, contains, startswith joined by and; $orderby on one field; $top, $skip and $count. Pages hold 1000 rows and
/// carry a next link.
/// </summary>
public static partial class OData
{
    public const int PageSize = 1000;
    private const string Namespace = "BagusErp";

    public static void MapOData(this RouteGroupBuilder api)
    {
        var g = api.MapGroup("/odata").WithTags("OData");
        g.MapGet("", (TypeRegistry types, ErpContext ctx, HttpRequest r) => Results.Json(new JsonObject
        {
            ["@odata.context"] = Root(r) + "$metadata",
            ["value"] = new JsonArray([.. Readable(types, ctx).Select(t => (JsonNode)new JsonObject { ["name"] = Set(t), ["kind"] = "EntitySet", ["url"] = Set(t) })])
        }, contentType: "application/json;odata.metadata=minimal")).WithSummary("Service document of the OData feed");
        g.MapGet("/$metadata", (TypeRegistry types, ErpContext ctx) => Results.Content(Metadata(Readable(types, ctx)), "application/xml")).WithSummary("Types and fields of the OData feed");
        g.MapGet("/{set}", (EntityService entities, TypeRegistry types, ErpContext ctx, HttpRequest r, string set, CancellationToken ct) => FeedAsync(entities, types, ctx, r, set, ct)).WithSummary("Rows of one type in OData form");
    }

    /// <summary>OData names may not contain dashes.</summary>
    public static string Set(ErpTypeDescriptor t) => t.Key.Replace('-', '_');
    private static string Root(HttpRequest r) => $"{r.Scheme}://{r.Host}{r.PathBase}/api/v1/odata/";
    private static IEnumerable<ErpTypeDescriptor> Readable(TypeRegistry types, ErpContext ctx) => types.All.Where(t => !t.Meta.Hidden && ctx.Can(t.Permission("read"))).OrderBy(t => t.Key);
    private static FieldDescriptor[] Columns(ErpTypeDescriptor t, ErpContext ctx) => [.. t.Fields.Where(f => !f.Meta.Hidden && (f.Meta.Permission is null || ctx.Can(f.Meta.Permission)))];

    private static string Edm(FieldDescriptor f) => f.Kind switch
    {
        FieldKind.Bool => "Edm.Boolean",
        FieldKind.Integer => Nullable.GetUnderlyingType(f.Property.PropertyType) == typeof(long) || f.Property.PropertyType == typeof(long) ? "Edm.Int64" : "Edm.Int32",
        FieldKind.Decimal => "Edm.Decimal",
        FieldKind.Date => "Edm.Date",
        FieldKind.DateTime => "Edm.DateTimeOffset",
        FieldKind.Reference => "Edm.Guid",
        _ => (Nullable.GetUnderlyingType(f.Property.PropertyType) ?? f.Property.PropertyType) == typeof(Guid) ? "Edm.Guid" : "Edm.String"
    };

    public static string Metadata(IEnumerable<ErpTypeDescriptor> types)
    {
        var sb = new StringBuilder();
        using (var x = XmlWriter.Create(sb, new XmlWriterSettings { Indent = true, OmitXmlDeclaration = false }))
        {
            const string edmx = "http://docs.oasis-open.org/odata/ns/edmx", edm = "http://docs.oasis-open.org/odata/ns/edm";
            x.WriteStartElement("edmx", "Edmx", edmx); x.WriteAttributeString("Version", "4.0");
            x.WriteStartElement("edmx", "DataServices", edmx);
            x.WriteStartElement("Schema", edm); x.WriteAttributeString("Namespace", Namespace);
            var list = types.ToList();
            foreach (var t in list)
            {
                x.WriteStartElement("EntityType", edm); x.WriteAttributeString("Name", Set(t));
                x.WriteStartElement("Key", edm); x.WriteStartElement("PropertyRef", edm); x.WriteAttributeString("Name", "id"); x.WriteEndElement(); x.WriteEndElement();
                x.WriteStartElement("Property", edm); x.WriteAttributeString("Name", "id"); x.WriteAttributeString("Type", "Edm.Guid"); x.WriteAttributeString("Nullable", "false"); x.WriteEndElement();
                foreach (var f in t.Fields.Where(f => !f.Meta.Hidden))
                {
                    x.WriteStartElement("Property", edm); x.WriteAttributeString("Name", f.Name); x.WriteAttributeString("Type", Edm(f));
                    if (f.Kind == FieldKind.Decimal) x.WriteAttributeString("Scale", "variable");
                    x.WriteEndElement();
                }
                x.WriteEndElement();
            }
            x.WriteStartElement("EntityContainer", edm); x.WriteAttributeString("Name", "Container");
            foreach (var t in list) { x.WriteStartElement("EntitySet", edm); x.WriteAttributeString("Name", Set(t)); x.WriteAttributeString("EntityType", $"{Namespace}.{Set(t)}"); x.WriteEndElement(); }
            x.WriteEndElement(); x.WriteEndElement(); x.WriteEndElement(); x.WriteEndElement();
        }
        return sb.ToString().Replace("encoding=\"utf-16\"", "encoding=\"utf-8\"");
    }

    [GeneratedRegex(@"^\s*(?:(?<fn>contains|startswith)\(\s*(?<f>\w+)\s*,\s*(?<v>'(?:[^']|'')*')\s*\)|(?<f>\w+)\s+(?<op>eq|ne|gt|ge|lt|le)\s+(?<v>'(?:[^']|'')*'|[^\s()]+))\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex Condition();
    [GeneratedRegex(@"\s+and\s+(?=(?:[^']*'[^']*')*[^']*$)", RegexOptions.IgnoreCase)]
    private static partial Regex And();

    /// <summary>An OData $filter as the filters of a list: field → condition, several on one field joined with " &amp;&amp; ".</summary>
    public static Dictionary<string, string> Filters(string? filter, ErpTypeDescriptor t)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(filter)) return result;
        foreach (var part in And().Split(filter.Trim()))
        {
            var p = part.Trim();
            while (p.StartsWith('(') && p.EndsWith(')')) p = p[1..^1].Trim();
            var m = Condition().Match(p);
            if (!m.Success) throw new ValidationException($"This filter is not supported: {part.Trim()}. Use eq, ne, gt, ge, lt, le, contains or startswith, joined by and.");
            var f = Array.Find(t.Fields, x => x.Name.Equals(m.Groups["f"].Value, StringComparison.OrdinalIgnoreCase)) ?? throw new ValidationException($"Unknown field '{m.Groups["f"].Value}'.");
            var raw = m.Groups["v"].Value;
            var value = raw.StartsWith('\'') ? raw[1..^1].Replace("''", "'") : raw.Equals("null", StringComparison.OrdinalIgnoreCase) ? "" : raw;
            if (f.Kind == FieldKind.Date && value.Length > 10) value = value[..10];
            var op = m.Groups["fn"].Success ? m.Groups["fn"].Value.ToLowerInvariant() : m.Groups["op"].Value.ToLowerInvariant();
            if (value.Contains("&&")) throw new ValidationException("A filter value cannot contain &&.");
            var condition = op switch
            {
                "eq" => "=" + value,
                "gt" => ">" + value, "ge" => ">=" + value, "lt" => "<" + value, "le" => "<=" + value,
                "contains" when f.Kind == FieldKind.Text => value,
                "startswith" when f.Kind == FieldKind.Text => value,
                _ => throw new ValidationException($"'{op}' is not supported on {f.Name}.")
            };
            result[f.Name] = result.TryGetValue(f.Name, out var before) ? before + " && " + condition : condition;
        }
        return result;
    }

    private static async Task<IResult> FeedAsync(EntityService entities, TypeRegistry types, ErpContext ctx, HttpRequest r, string set, CancellationToken ct)
    {
        var t = types.All.FirstOrDefault(x => Set(x) == set) ?? throw new NotFoundException($"Unknown set '{set}'.");
        var q = r.Query;
        var columns = Columns(t, ctx);
        if (q["$select"].ToString() is { Length: > 0 } select)
        {
            var names = select.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Where(n => n != "id").ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (names.FirstOrDefault(n => !columns.Any(c => c.Name.Equals(n, StringComparison.OrdinalIgnoreCase))) is { } unknown) throw new ValidationException($"Unknown field '{unknown}'.");
            columns = [.. columns.Where(c => names.Contains(c.Name))];
        }
        static int Int(string? s, int fallback) => int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out var v) ? v : fallback;
        int skip = Math.Max(0, Int(q["$skip"], 0)), top = Int(q["$top"], int.MaxValue), take = Math.Clamp(top, 0, PageSize);
        string? sort = null; var desc = false;
        if (q["$orderby"].ToString() is { Length: > 0 } order)
        {
            var parts = order.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (order.Contains(',') || parts.Length > 2) throw new ValidationException("Order by one field.");
            (sort, desc) = (parts[0], parts.Length == 2 && parts[1].Equals("desc", StringComparison.OrdinalIgnoreCase));
        }
        var count = q["$count"].ToString().Equals("true", StringComparison.OrdinalIgnoreCase);
        var page = take == 0 && !count ? new ListResult([], null, null) : await entities.ProjectAsync(t, columns, new ListQuery { Filters = Filters(q["$filter"], t), Sort = sort, Desc = desc, Skip = skip, Take = Math.Max(1, take), WithTotal = count }, ct);
        var rows = take == 0 ? [] : page.Items;
        var body = new JsonObject { ["@odata.context"] = $"{Root(r)}$metadata#{set}" };
        if (count) body["@odata.count"] = page.Total;
        body["value"] = new JsonArray([.. rows.Select(row =>
        {
            var o = new JsonObject { ["id"] = row["id"]?.ToString() };
            foreach (var c in columns) o[c.Name] = Value(row.GetValueOrDefault(c.Name));
            return (JsonNode)o;
        })]);
        if (rows.Count == take && top > take)
        {
            var next = new Dictionary<string, string?>(q.Where(p => p.Key is not ("$skip" or "$top")).Select(p => KeyValuePair.Create(p.Key, (string?)p.Value.ToString()))) { ["$skip"] = (skip + take).ToString(CultureInfo.InvariantCulture) };
            if (top != int.MaxValue) next["$top"] = (top - take).ToString(CultureInfo.InvariantCulture);
            body["@odata.nextLink"] = Root(r) + set + QueryString.Create(next);
        }
        return Results.Json(body, contentType: "application/json;odata.metadata=minimal");
    }

    private static JsonNode? Value(object? v) => v switch
    {
        null => null,
        DateOnly d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        DateTime t => new DateTimeOffset(DateTime.SpecifyKind(t, DateTimeKind.Utc)).ToString("O", CultureInfo.InvariantCulture),
        Guid g => g.ToString(),
        Enum e => e.ToString(),
        decimal m => m, int i => i, long l => l, bool b => b, double d => d,
        _ => v.ToString()
    };
}

/// <summary>Basic sign-in with the id and secret of an API client, for the OData feed only: BI tools know Basic but not bearer tokens.</summary>
public sealed class ODataBasicHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder, AuthService auth)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string Name = "odata-basic";

    public static bool Applies(HttpContext c) => c.Request.Path.StartsWithSegments("/api/v1/odata") && c.Request.Headers.Authorization.ToString().StartsWith("Basic ", StringComparison.OrdinalIgnoreCase);

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Applies(Context)) return AuthenticateResult.NoResult();
        string text;
        try { text = Encoding.UTF8.GetString(Convert.FromBase64String(Request.Headers.Authorization.ToString()[6..].Trim())); }
        catch (FormatException) { return AuthenticateResult.Fail("Malformed credentials."); }
        var colon = text.IndexOf(':');
        if (colon < 1) return AuthenticateResult.Fail("Malformed credentials.");
        var principal = await auth.SignInClientAsync(text[..colon], text[(colon + 1)..], Name, Context.RequestAborted);
        return principal is null ? AuthenticateResult.Fail("Wrong client id or secret.") : AuthenticateResult.Success(new AuthenticationTicket(principal, Name));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = (int)HttpStatusCode.Unauthorized;
        Response.Headers.WWWAuthenticate = "Basic realm=\"Bagus ERP OData\", charset=\"UTF-8\"";
        return Task.CompletedTask;
    }
}
