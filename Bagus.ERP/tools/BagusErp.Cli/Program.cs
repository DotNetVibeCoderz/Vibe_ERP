using System.CommandLine;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using BagusErp.Client;
using BagusErp.DevKit;

Console.OutputEncoding = System.Text.Encoding.UTF8;
var indented = new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

var url = new Option<string>("--url") { Description = "Server address. Default: BAGUS_URL or http://localhost:5080", Recursive = true };
var user = new Option<string>("--user") { Description = "User name. The password is read from BAGUS_PASSWORD. Default: BAGUS_CLIENT_ID and BAGUS_CLIENT_SECRET", Recursive = true };
var json = new Option<bool>("--json") { Description = "Print JSON", Recursive = true };
var root = new RootCommand("Bagus ERP command line. Dibuat oleh Gravicode Studios dipimpin oleh Kang Fadhil.") { url, user, json };

static Argument<string> Arg(string name, string text) => new(name) { Description = text };
static Option<T> Opt<T>(string name, string text) => new(name) { Description = text };
string? Env(string name) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } v ? v : null;

BagusClient Connect(ParseResult p, HttpClient? http = null)
{
    var name = p.GetValue(user) ?? Env("BAGUS_USER");
    var options = new BagusOptions
    {
        BaseUrl = new Uri(p.GetValue(url) ?? Env("BAGUS_URL") ?? "http://localhost:5080"), Token = Env("BAGUS_TOKEN"),
        ClientId = name is null ? Env("BAGUS_CLIENT_ID") : null, ClientSecret = Env("BAGUS_CLIENT_SECRET"), UserName = name, Password = Env("BAGUS_PASSWORD")
    };
    if (options.Token is null && options.ClientId is null && (options.UserName is null || options.Password is null))
        throw new InvalidOperationException("No credentials. Set BAGUS_CLIENT_ID and BAGUS_CLIENT_SECRET, or use --user with BAGUS_PASSWORD.");
    return new BagusClient(options, http);
}

Command Add(Command parent, string name, string text, IEnumerable<Symbol> symbols, Func<ParseResult, BagusClient, CancellationToken, Task> run) =>
    Local(parent, name, text, symbols, async (p, ct) => { using var client = Connect(p); await run(p, client, ct); return 0; });

// A command that works without a server.
Command Local(Command parent, string name, string text, IEnumerable<Symbol> symbols, Func<ParseResult, CancellationToken, Task<int>> run)
{
    var c = new Command(name, text);
    foreach (var s in symbols) { if (s is Argument a) c.Add(a); else c.Add((Option)s); }
    c.SetAction(async (p, ct) =>
    {
        try { return await run(p, ct); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { return 130; }
        catch (Exception e) when (e is BagusException or HttpRequestException or InvalidOperationException or IOException or UnauthorizedAccessException or JsonException or UriFormatException)
        {
            Spectre.Console.AnsiConsole.MarkupLineInterpolated($"[red bold]Error:[/] {(e is BagusException b ? $"{b.Status} {b.Code}: {b.Message}" : e.Message)}");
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
    // On a terminal a drawn table; into a file or a pipe plain columns, which scripts can cut.
    if (!Console.IsOutputRedirected)
    {
        var t = new Spectre.Console.Table { Border = Spectre.Console.TableBorder.Rounded };
        foreach (var c in columns) t.AddColumn(new Spectre.Console.TableColumn($"[bold]{Spectre.Console.Markup.Escape(c)}[/]"));
        foreach (var r in all) t.Rows.Add([.. r.Select(c => (Spectre.Console.Rendering.IRenderable)new Spectre.Console.Markup(Spectre.Console.Markup.Escape(c.Length > 60 ? c[..59] + "…" : c)))]);
        Spectre.Console.AnsiConsole.Write(t);
        return;
    }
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

// Development
var template = Arg("template", "Short name, for example web, job, plugin or type. Without it, the templates are listed");
template.Arity = ArgumentArity.ZeroOrOne;
var newName = Arg("name", "Name of the project or class");
newName.Arity = ArgumentArity.ZeroOrOne;
var language = Opt<string?>("--language", "C# (default), TypeScript, Python, Go or Java");
language.Aliases.Add("-l");
var module = Opt<string?>("--module", "For files in a plugin: its namespace. Default: the plugin in this folder");
Local(root, "new", "Create a project, or add a file to a plugin", [template, newName, language, module, output], (p, ct) =>
{
    if (p.GetValue(template) is not { } k)
    {
        Table(["template", "language", "description"], Templates.All.OrderBy(t => t.Item).ThenBy(t => t.Key).Select(t => new[] { t.Key["bagus-".Length..], t.Language, t.Description }));
        return Task.FromResult(0);
    }
    var t = Templates.Get(k, p.GetValue(language));
    var n = p.GetValue(newName) ?? throw new InvalidOperationException("Add a name, for example: bagus new " + k + " MyApp");
    var folder = p.GetValue(output);
    string? ns = null;
    if (t.Item)
    {
        ns = p.GetValue(module);
        if (ns is null || folder is null) { var project = ErpProject.Find("."); ns ??= project.Plugin; folder ??= project.Plugin is { } plugin && Directory.Exists(Path.Combine(project.Folder, plugin)) ? Path.Combine(project.Folder, plugin) : "."; }
    }
    folder ??= n;
    foreach (var f in Templates.Create(t, n, folder, ns)) Console.WriteLine(Path.Combine(folder, f));
    if (!t.Item) Console.WriteLine($"\nNext: cd {folder}, then read README.md");
    return Task.FromResult(0);
});

foreach (var (command, text, line) in new (string, string, Func<ErpProject, string?>)[] { ("build", "Build the project in this folder", x => x.Build), ("test", "Test the project in this folder", x => x.Test), ("run", "Run the project in this folder", x => x.Run) })
    Local(root, command, text, [], async (_, ct) =>
    {
        var project = ErpProject.Find(".");
        var c = line(project) ?? throw new InvalidOperationException($"bagus.json has no \"{command}\" command.");
        if (c == "bagus dev") return await DevAsync(project, "http://localhost:5080", true, ct);
        if (command == "build" && project.Setup is { } setup && await Shell.RunAsync(setup, project.Folder, Console.WriteLine, ct: ct) is not 0 and var code) return code;
        return await Shell.RunAsync(c, project.Folder, Console.WriteLine, ct: ct);
    });

async Task<int> DevAsync(ErpProject? project, string address, bool sample, CancellationToken ct)
{
    var folder = project?.Folder ?? Directory.GetCurrentDirectory();
    if (project?.Plugin is not null) await Plugins.PublishAsync(project, Path.Combine(folder, ".bagus", "plugins"), Console.WriteLine, "Debug", ct);
    Console.WriteLine($"Bagus ERP at {address}, user admin, password Demo12345! (Ctrl+C to stop)");
    return await DevHost.RunAsync(folder, address, Console.WriteLine, sample, ct);
}
var empty = Opt<bool>("--empty", "Start without sample data");
var profile = Opt<bool>("--launch-profile", "Instead of running, add a launch profile to the plugin, for F5 in Visual Studio or dotnet run");
Local(root, "dev", "Run a local ERP with sample data and the plugin in this folder", [empty, profile], async (p, ct) =>
{
    if (p.GetValue(profile))
    {
        var file = await DevHost.WriteLaunchProfileAsync(ErpProject.Find("."), p.GetValue(url) ?? "http://localhost:5080", Console.WriteLine, ct);
        Console.WriteLine($"Added the profile \"Bagus ERP (local)\" to {file}. Choose it and press F5.");
        return 0;
    }
    ErpProject? project = null;
    try { project = ErpProject.Find("."); } catch (InvalidOperationException) { /* an ERP without a plugin is fine too */ }
    return await DevAsync(project, p.GetValue(url) ?? "http://localhost:5080", !p.GetValue(empty), ct);
});

var plugin = new Command("plugin", "Install plugins on a server");
root.Add(plugin);
var restart = Opt<bool>("--restart", "Restart the server afterwards, so that the plugin becomes active");
Add(plugin, "deploy", "Build the plugin in this folder and send it to the server", [restart], (p, c, ct) => Plugins.DeployAsync(ErpProject.Find("."), c, p.GetValue(restart), Console.WriteLine, ct));
Add(plugin, "list", "Installed and staged plugins", [], async (p, c, ct) =>
{
    var all = (await c.JsonAsync(HttpMethod.Get, "plugins", null, ct)).AsArray();
    if (p.GetValue(json)) Print(all);
    else Table(["name", "active", "staged", "previous", "sha256"], all.Select(x => new[] { x!["name"]!.ToString(), x["live"]!.ToString(), (bool)x["removing"]! ? "remove" : x["staged"]!.ToString(), x["hasPrevious"]!.ToString(), x["sha256"]?.ToString()[..12] ?? "" }));
});
var pluginName = Arg("name", "Name of the plugin or client");
Add(plugin, "rollback", "Put the previous version back at the next start", [pluginName], (p, c, ct) => c.JsonAsync(HttpMethod.Post, $"plugins/{p.GetValue(pluginName)}/rollback", null, ct));
Add(plugin, "remove", "Take a plugin out at the next start. Its tables stay", [pluginName], (p, c, ct) => c.JsonAsync(HttpMethod.Delete, $"plugins/{p.GetValue(pluginName)}", null, ct));
Add(plugin, "restart", "Restart the server", [], (_, c, ct) => c.JsonAsync(HttpMethod.Post, "plugins/restart", null, ct));

var workflow = new Command("workflow", "Keep workflows as files");
root.Add(workflow);
var files = new Argument<FileInfo[]>("files") { Description = "Workflow files", Arity = ArgumentArity.OneOrMore };
Add(workflow, "push", "Create or update workflows from files", [files], async (p, c, ct) =>
{
    foreach (var f in p.GetValue(files)!) { var (r, created) = await WorkflowFiles.PushAsync(c, await File.ReadAllTextAsync(f.FullName, ct), ct); Console.WriteLine($"{r["code"]}: {(created ? "created" : "updated")}"); }
});
Add(workflow, "pull", "Save the workflows of the server as files", [output], async (p, c, ct) =>
{
    var folder = Directory.CreateDirectory(p.GetValue(output) ?? "workflows").FullName;
    await foreach (var w in c.AllAsync("workflows", ct: ct))
    {
        var path = Path.Combine(folder, string.Concat(w["code"]!.ToString().Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch)) + ".workflow.json");
        await File.WriteAllTextAsync(path, WorkflowFiles.ToFile(await c.GetAsync("workflows", w["id"]!.ToString(), ct)), ct);
        Console.WriteLine(path);
    }
});
var workflowFile = Arg("file", "Workflow file. It is created when it does not exist");
var noBrowser = Opt<bool>("--no-browser", "Only print the address");
Local(workflow, "design", "Draw a workflow in the browser and save it in the file", [workflowFile, noBrowser], async (p, ct) =>
{
    using var http = new HttpClient();
    http.DefaultRequestHeaders.AcceptLanguage.ParseAdd(System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "id" ? "id" : "en");
    using var c = Connect(p, http);
    await c.JsonAsync(HttpMethod.Get, "meta/me", null, ct); // a wrong address or password shows here and not in the browser
    using var designer = new WorkflowDesigner(c, p.GetValue(workflowFile)!);
    Console.WriteLine(designer.Url);
    if (!p.GetValue(noBrowser)) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(designer.Url) { UseShellExecute = true })?.Dispose();
    Console.WriteLine("Press Ctrl+C when you are done.");
    await designer.RunAsync(f => Console.WriteLine($"Saved {f}"), ct);
    return 0;
});
var record = Opt<string?>("--record", "Id of the record to run it for");
var workflowCode = Arg("code", "Code of the workflow");
Add(workflow, "try", "Run a workflow and roll everything back", [workflowCode, record, data], async (p, c, ct) =>
{
    var found = (await c.ListAsync("workflows", new() { Filters = new Dictionary<string, string> { ["code"] = "=" + p.GetValue(workflowCode) } }, ct)).Items.FirstOrDefault() ?? throw new InvalidOperationException("There is no workflow with this code.");
    Print(await c.JsonAsync(HttpMethod.Post, $"workflows/{found["id"]}/try", new { recordId = p.GetValue(record), input = p.GetValue(data) is { } d ? JsonNode.Parse(d) : null }, ct));
});

var roleName = Opt<string?>("--role", "Role of the client. Default: its name");
var permission = Opt<string[]>("--permission", "Creates the role with this permission, for example sales.sales-orders.read. May be repeated");
Add(root, "client", "Create an API client and print its settings. The secret is shown once", [pluginName, roleName, permission], async (p, c, ct) =>
{
    var n = p.GetValue(pluginName)!;
    var r = await c.JsonAsync(HttpMethod.Post, "api-clients", new { name = n, role = p.GetValue(roleName) ?? n, permissions = p.GetValue(permission) }, ct);
    if (p.GetValue(json)) Print(r); else Console.WriteLine($"BAGUS_URL={p.GetValue(url) ?? Env("BAGUS_URL") ?? "http://localhost:5080"}\nBAGUS_CLIENT_ID={r["clientId"]}\nBAGUS_CLIENT_SECRET={r["clientSecret"]}");
});

var function = Arg("key", "Function key. Without it, the functions are listed");
function.Arity = ArgumentArity.ZeroOrOne;
Add(root, "call", "Call a function", [function, data, input], async (p, c, ct) =>
{
    if (p.GetValue(function) is { } k) { Print(await c.CallAsync(k, p.GetValue(data) is null && p.GetValue(input) is null ? new JsonObject() : Body(p.GetValue(data), p.GetValue(input)), ct)); return; }
    var all = (await c.JsonAsync(HttpMethod.Get, "functions", null, ct)).AsArray();
    if (p.GetValue(json)) Print(all); else Table(["key", "title", "description"], all.Select(x => new[] { x!["key"]!.ToString(), x["title"]!.ToString(), x["description"]?.ToString() ?? "" }));
});
Add(root, "status", "Version, modules and health of the server", [], async (p, c, ct) =>
{
    var s = await c.JsonAsync(HttpMethod.Get, "development/site", null, ct);
    if (p.GetValue(json)) { Print(s); return; }
    var h = s["health"]!;
    Console.WriteLine($"{s["product"]} {s["version"]}, {s["company"]} ({s["environment"]}, {s["database"]})");
    Console.WriteLine($"Events waiting: {h["pending"]}, failed: {h["deadLetters"]}; failed workflows today: {h["failedWorkflows"]}");
    Table(["module", "version", "plugin"], s["modules"]!.AsArray().Select(m => new[] { m!["id"]!.ToString(), m["version"]!.ToString(), (bool)m["plugin"]! ? "yes" : "" }));
});
var status = Opt<string?>("--status", "pending, done or deadletter");
var retry = Opt<string?>("--retry", "Id of a failed event to deliver again");
Add(root, "events", "Latest events, for webhooks and handlers", [status, take, retry], async (p, c, ct) =>
{
    if (p.GetValue(retry) is { } one) { await c.JsonAsync(HttpMethod.Post, $"development/events/{one}/retry", null, ct); Console.WriteLine("Queued again."); return; }
    var all = (await c.JsonAsync(HttpMethod.Get, $"development/events?take={p.GetValue(take)}&status={Uri.EscapeDataString(p.GetValue(status) ?? "")}", null, ct)).AsArray();
    if (p.GetValue(json)) Print(all); else Table(["id", "type", "at", "status", "error"], all.Select(x => new[] { x!["id"]!.ToString(), x["type"]!.ToString(), x["occurredAt"]!.ToString(), x["status"]!.ToString(), x["error"]?.ToString() ?? "" }));
});

BagusErp.Cli.ToolboxCommands.Add(root);

return await root.Parse(args).InvokeAsync();
