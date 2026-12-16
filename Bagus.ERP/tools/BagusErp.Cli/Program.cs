using System.CommandLine;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using BagusErp.Client;

Console.OutputEncoding = System.Text.Encoding.UTF8;
var indented = new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

var url = new Option<string>("--url") { Description = "Server address. Default: BAGUS_URL or http://localhost:5080", Recursive = true };
var user = new Option<string>("--user") { Description = "User name. The password is read from BAGUS_PASSWORD. Default: BAGUS_CLIENT_ID and BAGUS_CLIENT_SECRET", Recursive = true };
var json = new Option<bool>("--json") { Description = "Print JSON", Recursive = true };
var root = new RootCommand("Bagus ERP command line. Dibuat oleh Gravicode Studios dipimpin oleh Kang Fadhil.") { url, user, json };

static Argument<string> Arg(string name, string text) => new(name) { Description = text };
static Option<T> Opt<T>(string name, string text) => new(name) { Description = text };
string? Env(string name) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } v ? v : null;

BagusClient Connect(ParseResult p)
{
    var name = p.GetValue(user) ?? Env("BAGUS_USER");
    var options = new BagusOptions
    {
        BaseUrl = new Uri(p.GetValue(url) ?? Env("BAGUS_URL") ?? "http://localhost:5080"), Token = Env("BAGUS_TOKEN"),
        ClientId = name is null ? Env("BAGUS_CLIENT_ID") : null, ClientSecret = Env("BAGUS_CLIENT_SECRET"), UserName = name, Password = Env("BAGUS_PASSWORD")
    };
    if (options.Token is null && options.ClientId is null && (options.UserName is null || options.Password is null))
        throw new InvalidOperationException("No credentials. Set BAGUS_CLIENT_ID and BAGUS_CLIENT_SECRET, or use --user with BAGUS_PASSWORD.");
    return new BagusClient(options);
}

Command Add(Command parent, string name, string text, IEnumerable<Symbol> symbols, Func<ParseResult, BagusClient, CancellationToken, Task> run)
{
    var c = new Command(name, text);
    foreach (var s in symbols) { if (s is Argument a) c.Add(a); else c.Add((Option)s); }
    c.SetAction(async (p, ct) =>
    {
        try { using var client = Connect(p); await run(p, client, ct); return 0; }
        catch (Exception e) when (e is BagusException or HttpRequestException or InvalidOperationException or IOException or JsonException or UriFormatException)
        {
            await Console.Error.WriteLineAsync(e is BagusException b ? $"{b.Status} {b.Code}: {b.Message}" : e.Message);
            return 1;
        }
    });
    parent.Add(c);
    return c;
}

void Print(JsonNode? node) => Console.WriteLine(node?.ToJsonString(indented));

void Table(string[] columns, IEnumerable<string[]> rows)
{
    var all = rows.ToList();
    var width = columns.Select((c, i) => Math.Min(44, all.Select(r => r[i].Length).Append(c.Length).Max())).ToArray();
    string Line(string[] cells) => string.Join("  ", cells.Select((c, i) => (c.Length > width[i] ? c[..(width[i] - 1)] + "…" : c).PadRight(width[i]))).TrimEnd();
    Console.WriteLine(Line(columns));
    Console.WriteLine(string.Join("  ", width.Select(w => new string('-', w))));
    foreach (var r in all) Console.WriteLine(Line(r));
}

JsonObject Body(string? data, FileInfo? file) => JsonNode.Parse(data ?? (file is null ? Console.In.ReadToEnd() : File.ReadAllText(file.FullName))) as JsonObject ?? throw new InvalidOperationException("The data must be a JSON object.");

async Task Save(BagusFile f, string? output)
{
    var path = output ?? Path.GetFileName(f.Name);
    await File.WriteAllBytesAsync(path, f.Data);
    Console.WriteLine($"{path} ({f.Data.Length:N0} bytes)");
}

var type = Arg("type", "Record type, for example partners or sales-orders");
var id = Arg("id", "Record id");
var data = Opt<string?>("--data", "JSON text. Without --data or --file, JSON is read from standard input");
var input = Opt<FileInfo?>("--file", "JSON file");
var output = Opt<string?>("--output", "Where to save the file");
output.Aliases.Add("-o");
var format = Opt<string?>("--format", "xlsx, csv or pdf");
var from = Opt<DateOnly?>("--from", "First day, YYYY-MM-DD");
var to = Opt<DateOnly?>("--to", "Last day, YYYY-MM-DD");

Add(root, "whoami", "Show the signed-in account and its permissions", [], async (p, c, ct) => Print(await c.JsonAsync(HttpMethod.Get, "meta/me", null, ct)));

var field = Arg("type", "Show the fields of this type");
field.Arity = ArgumentArity.ZeroOrOne;
Add(root, "types", "List record types, or the fields of one type", [field], async (p, c, ct) =>
{
    var all = (await c.JsonAsync(HttpMethod.Get, "meta/types", null, ct)).AsArray();
    var one = p.GetValue(field);
    if (one is null) { if (p.GetValue(json)) Print(all); else Table(["key", "title"], all.Select(t => new[] { t!["key"]!.ToString(), t["title"]!.ToString() })); return; }
    Print(all.FirstOrDefault(t => t!["key"]!.ToString() == one) ?? throw new InvalidOperationException($"Unknown type '{one}'."));
});

var search = Opt<string?>("--search", "Search text");
var take = Opt<int>("--take", "Number of records");
take.DefaultValueFactory = _ => 20;
var filter = Opt<string[]>("--filter", "field=value, may be repeated");
Add(root, "list", "List records", [type, search, take, filter, from, to], async (p, c, ct) =>
{
    var filters = (p.GetValue(filter) ?? []).Select(f => f.Split('=', 2)).ToDictionary(f => f[0], f => f.Length == 2 ? f[1] : throw new InvalidOperationException("Write filters as field=value."));
    var page = await c.ListAsync(p.GetValue(type)!, new() { Search = p.GetValue(search), Take = p.GetValue(take), From = p.GetValue(from), To = p.GetValue(to), Filters = filters }, ct);
    if (p.GetValue(json)) { Print(new JsonArray([.. page.Items.Select(i => i.DeepClone())])); return; }
    if (page.Items.Count == 0) { Console.WriteLine("No records."); return; }
    var columns = page.Items[0].Select(x => x.Key).Where(k => k is not ("version" or "custom") && !(k.EndsWith("Id") && k != "id")).ToArray();
    Table(columns, page.Items.Select(i => columns.Select(k => i[k]?.ToString() ?? "").ToArray()));
});

Add(root, "get", "Show one record", [type, id], async (p, c, ct) => Print(await c.GetAsync(p.GetValue(type)!, p.GetValue(id)!, ct)));
Add(root, "create", "Create a record or a draft document", [type, data, input], async (p, c, ct) => Print(await c.CreateAsync(p.GetValue(type)!, Body(p.GetValue(data), p.GetValue(input)), ct: ct)));
Add(root, "update", "Update a record", [type, id, data, input], async (p, c, ct) => Print(await c.UpdateAsync(p.GetValue(type)!, p.GetValue(id)!, Body(p.GetValue(data), p.GetValue(input)), ct)));

var action = Arg("action", "submit, approve, reject, post or cancel");
action.AcceptOnlyFromAmong("submit", "approve", "reject", "post", "cancel");
var reason = Opt<string?>("--reason", "Needed for reject and cancel");
Add(root, "act", "Move a document to its next status", [type, id, action, reason], async (p, c, ct) =>
{
    var r = await c.ActAsync(p.GetValue(type)!, p.GetValue(id)!, p.GetValue(action)!, p.GetValue(reason), ct);
    if (p.GetValue(json)) Print(r); else Console.WriteLine($"{r["docNo"]}: {r["status"]}");
});
var target = Arg("target", "Type of the next document, for example deliveries");
Add(root, "convert", "Create the next document as a draft", [type, id, target], async (p, c, ct) => Print(await c.ConvertAsync(p.GetValue(type)!, p.GetValue(id)!, p.GetValue(target)!, ct)));

Add(root, "export", "Save master data as Excel or CSV", [type, format, output], async (p, c, ct) => await Save(await c.ExportAsync(p.GetValue(type)!, p.GetValue(format) ?? "xlsx", ct), p.GetValue(output)));
var file = new Argument<FileInfo>("file") { Description = ".xlsx or .csv file" };
var dry = Opt<bool>("--dry-run", "Check the file without saving");
Add(root, "import", "Import master data from Excel or CSV", [type, file, dry], async (p, c, ct) =>
{
    var f = p.GetValue(file)!;
    var r = await c.ImportAsync(p.GetValue(type)!, f.Name, await File.ReadAllBytesAsync(f.FullName, ct), p.GetValue(dry), ct);
    var errors = r["errors"]!.AsArray();
    foreach (var e in errors) await Console.Error.WriteLineAsync($"row {e!["row"]}: {e["message"]}");
    if (errors.Count > 0) throw new InvalidOperationException("Nothing was saved. Correct the file and try again.");
    Console.WriteLine($"{r["created"]} new, {r["updated"]} updated{((bool)r["applied"]! ? "" : " (not saved: dry run)")}");
});

var key = Arg("key", "Key of the report or dashboard");
key.Arity = ArgumentArity.ZeroOrOne;
foreach (var (name, path, fallback) in new[] { ("report", "reports", "xlsx"), ("dashboard", "dashboards", "pdf") })
    Add(root, name, $"List {path}, or save one as a file", [key, format, from, to, output], async (p, c, ct) =>
    {
        if (p.GetValue(key) is not { } k) { Table(["key", "title"], (await c.JsonAsync(HttpMethod.Get, path, null, ct)).AsArray().Select(x => new[] { x!["key"]!.ToString(), x["title"]!.ToString() })); return; }
        var f = p.GetValue(format) ?? fallback;
        if (p.GetValue(json)) Print(name == "report" ? await c.ReportAsync(k, p.GetValue(from), p.GetValue(to), ct) : await c.DashboardAsync(k, p.GetValue(from), p.GetValue(to), ct));
        else await Save(name == "report" ? await c.ExportReportAsync(k, f, p.GetValue(from), p.GetValue(to), ct) : await c.ExportDashboardAsync(k, f, p.GetValue(from), p.GetValue(to), ct), p.GetValue(output));
    });

var question = Arg("question", "Question about your data");
Add(root, "ask", "Ask the assistant", [question], async (p, c, ct) =>
{
    var r = await c.JsonAsync(HttpMethod.Post, "ai/ask", new { turns = new[] { new { fromUser = true, text = p.GetValue(question) } } }, ct);
    if (p.GetValue(json)) { Print(r); return; }
    Console.WriteLine(r["text"]);
    if (r["proposal"] is JsonObject proposal) Console.WriteLine($"\nProposed draft (not saved): {proposal["summary"]}");
});

return await root.Parse(args).InvokeAsync();
