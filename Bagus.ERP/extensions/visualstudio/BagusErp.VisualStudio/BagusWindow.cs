using System.Runtime.Serialization;
using System.Text.Json;
using System.Text.Json.Nodes;
using BagusErp.Client;
using Microsoft.VisualStudio.Extensibility;
using Microsoft.VisualStudio.Extensibility.Shell;
using Microsoft.VisualStudio.Extensibility.ToolWindows;
using Microsoft.VisualStudio.Extensibility.UI;
using Microsoft.VisualStudio.RpcContracts.RemoteUI;

namespace BagusErp.VisualStudio;

/// <summary>The Bagus ERP window: the site in use, its data, functions, workflows, events and plugins.</summary>
[VisualStudioContribution]
internal sealed class BagusWindow : ToolWindow
{
    private readonly SiteStore _sites;
    private readonly Designers _designers;

    public BagusWindow(VisualStudioExtensibility extensibility, SiteStore sites, Designers designers) : base(extensibility)
    {
        (_sites, _designers) = (sites, designers);
        Title = "Bagus ERP";
    }

    public override ToolWindowConfiguration ToolWindowConfiguration => new() { Placement = ToolWindowPlacement.DocumentWell, AllowAutoCreation = true };

    public override Task<IRemoteUserControl> GetContentAsync(CancellationToken ct) => Task.FromResult<IRemoteUserControl>(new BagusControl(new BagusModel(Extensibility, _sites, _designers)));
}

internal sealed class BagusControl(BagusModel model) : RemoteUserControl(model);

[DataContract]
public sealed class Row
{
    [DataMember] public string Key { get; init; } = "";
    [DataMember] public string Title { get; init; } = "";
    [DataMember] public string Detail { get; init; } = "";
    [DataMember] public string State { get; init; } = "";
    public JsonObject? Data { get; init; }
}

[DataContract]
public sealed class BagusModel : NotifyPropertyChangedObject
{
    private readonly VisualStudioExtensibility _vs;
    private readonly SiteStore _sites;
    private readonly Designers _designers;
    private string _status = "", _search = "", _functionInput = "{}", _functionResult = "", _error = "";
    private Row? _site, _type, _record, _function, _workflow, _event, _plugin;
    private bool _busy;

    public BagusModel(VisualStudioExtensibility vs, SiteStore sites, Designers designers)
    {
        (_vs, _sites, _designers) = (vs, sites, designers);
        T = Texts.Indonesian ? new(Texts.Indonesia) : [];
        foreach (var k in Labels) T.TryAdd(k, k);
        AddSite = new AsyncCommand((_, ct) => GuardAsync(() => AddSiteAsync(ct)));
        RemoveSite = new AsyncCommand((_, ct) => GuardAsync(async () => { if (SelectedSite is { } s && await _vs.Shell().ShowPromptAsync(Texts.Get("Remove {0}? Its secret is deleted from this computer.", s.Title), PromptOptions.OKCancel, ct)) { _sites.Remove(s.Key); await LoadAsync(ct); } }));
        Refresh = new AsyncCommand((_, ct) => GuardAsync(() => LoadAsync(ct)));
        Search = new AsyncCommand((_, ct) => GuardAsync(() => RecordsAsync(ct)));
        OpenRecord = new AsyncCommand((p, ct) => GuardAsync(() => OpenRecordAsync(p as Row ?? SelectedRecord, ct)));
        RunFunction = new AsyncCommand((_, ct) => GuardAsync(() => RunFunctionAsync(ct)));
        OpenWorkflow = new AsyncCommand((p, ct) => GuardAsync(() => OpenInBrowserAsync("/workflows/" + ((p as Row ?? SelectedWorkflow)?.Key ?? "new"))));
        NewWorkflow = new AsyncCommand((_, ct) => GuardAsync(() => OpenInBrowserAsync("/workflows/new")));
        RetryEvent = new AsyncCommand((p, ct) => GuardAsync(() => RetryEventAsync(p as Row ?? SelectedEvent, ct)));
        RollbackPlugin = new AsyncCommand((p, ct) => GuardAsync(() => PluginAsync(p as Row ?? SelectedPlugin, "rollback", ct)));
        RemovePlugin = new AsyncCommand((p, ct) => GuardAsync(() => PluginAsync(p as Row ?? SelectedPlugin, "remove", ct)));
        OpenSite = new AsyncCommand((_, ct) => GuardAsync(() => OpenInBrowserAsync("")));
        _ = GuardAsync(() => LoadAsync(CancellationToken.None));
    }

    /// <summary>Texts of the window, in the language of Visual Studio.</summary>
    [DataMember] public Dictionary<string, string> T { get; }
    private static readonly string[] Labels = ["Site", "Add site", "Remove", "Refresh", "Open in browser", "Overview", "Data", "Functions", "Workflows", "Events", "Plugins", "Search", "Open", "Run", "Input (JSON)", "Result", "New workflow", "Deliver again", "Roll back", "Number, code or name", "Records open as JSON files. Change one, then use Extensions > Bagus ERP > Send record to the site.", "Workflow files (.workflow.json) open in the designer with Extensions > Bagus ERP > Open in workflow designer."];

    [DataMember] public ObservableList<Row> Sites { get; } = [];
    [DataMember] public ObservableList<Row> Overview { get; } = [];
    [DataMember] public ObservableList<Row> Types { get; } = [];
    [DataMember] public ObservableList<Row> Records { get; } = [];
    [DataMember] public ObservableList<Row> Functions { get; } = [];
    [DataMember] public ObservableList<Row> Workflows { get; } = [];
    [DataMember] public ObservableList<Row> Events { get; } = [];
    [DataMember] public ObservableList<Row> Plugins { get; } = [];

    [DataMember] public string Status { get => _status; set => SetProperty(ref _status, value); }
    [DataMember] public string Error { get => _error; set => SetProperty(ref _error, value); }
    [DataMember] public bool Busy { get => _busy; set => SetProperty(ref _busy, value); }
    [DataMember] public string SearchText { get => _search; set => SetProperty(ref _search, value); }
    [DataMember] public string FunctionInput { get => _functionInput; set => SetProperty(ref _functionInput, value); }
    [DataMember] public string FunctionResult { get => _functionResult; set => SetProperty(ref _functionResult, value); }

    [DataMember] public Row? SelectedSite { get => _site; set { if (SetProperty(ref _site, value) && value is not null && value.Key != _sites.Active?.Id) { _sites.Use(value.Key); _ = GuardAsync(() => LoadAsync(CancellationToken.None)); } } }
    [DataMember] public Row? SelectedType { get => _type; set { if (SetProperty(ref _type, value)) _ = GuardAsync(() => RecordsAsync(CancellationToken.None)); } }
    [DataMember] public Row? SelectedRecord { get => _record; set => SetProperty(ref _record, value); }
    [DataMember] public Row? SelectedFunction { get => _function; set { if (SetProperty(ref _function, value) && value?.Data is { } f) FunctionInput = Example(f); } }
    [DataMember] public Row? SelectedWorkflow { get => _workflow; set => SetProperty(ref _workflow, value); }
    [DataMember] public Row? SelectedEvent { get => _event; set => SetProperty(ref _event, value); }
    [DataMember] public Row? SelectedPlugin { get => _plugin; set => SetProperty(ref _plugin, value); }

    [DataMember] public AsyncCommand AddSite { get; }
    [DataMember] public AsyncCommand RemoveSite { get; }
    [DataMember] public AsyncCommand Refresh { get; }
    [DataMember] public AsyncCommand Search { get; }
    [DataMember] public AsyncCommand OpenRecord { get; }
    [DataMember] public AsyncCommand RunFunction { get; }
    [DataMember] public AsyncCommand OpenWorkflow { get; }
    [DataMember] public AsyncCommand NewWorkflow { get; }
    [DataMember] public AsyncCommand RetryEvent { get; }
    [DataMember] public AsyncCommand RollbackPlugin { get; }
    [DataMember] public AsyncCommand RemovePlugin { get; }
    [DataMember] public AsyncCommand OpenSite { get; }

    private async Task GuardAsync(Func<Task> work)
    {
        Busy = true; Error = "";
        try { await work(); }
        catch (Exception e) when (e is BagusException or HttpRequestException or InvalidOperationException or JsonException or IOException or UriFormatException or TaskCanceledException) { Error = e is BagusException b ? $"{b.Message} ({(int)b.Status})" : e.Message; }
        finally { Busy = false; }
    }

    // A materialised list: AddRange of an enumerable counts and copies separately, which failed for long lists.
    private static void Fill(ObservableList<Row> list, IEnumerable<Row> rows) { var all = rows.ToList(); list.Clear(); foreach (var r in all) list.Add(r); }

    // The window loads when it opens, and Refresh can start another load meanwhile; both fill the same lists.
    private readonly SemaphoreSlim _loading = new(1, 1);

    public async Task LoadAsync(CancellationToken ct)
    {
        await _loading.WaitAsync(ct);
        try { await LoadOnceAsync(ct); }
        finally { _loading.Release(); }
    }

    private async Task LoadOnceAsync(CancellationToken ct)
    {
        var active = _sites.Active;
        Fill(Sites, _sites.All.Select(s => new Row { Key = s.Id, Title = s.Name, Detail = s.Url }));
        _site = Sites.FirstOrDefault(s => s.Key == active?.Id); RaiseNotifyPropertyChangedEvent(nameof(SelectedSite));
        foreach (var l in new[] { Overview, Types, Records, Functions, Workflows, Events, Plugins }) l.Clear();
        if (active is null) { Status = Texts.Get("Connect a site first: Extensions > Bagus ERP > Add site."); return; }
        using var c = _sites.Client(active);
        var me = (await c.JsonAsync(HttpMethod.Get, "meta/me", null, ct)).AsObject();
        Status = Texts.Get("Signed in to {0} as {1}", active.Url, me["displayName"]?.ToString() ?? "");
        var types = (await c.JsonAsync(HttpMethod.Get, "meta/types", null, ct)).AsArray();
        Fill(Types, types.Select(t => new Row { Key = t!["key"]!.ToString(), Title = t["title"]!.ToString(), Detail = t["module"]!.ToString(), State = (bool)t["document"]! ? "document" : "", Data = t.AsObject() }).OrderBy(r => r.Detail).ThenBy(r => r.Title));
        Fill(Functions, (await c.JsonAsync(HttpMethod.Get, "functions", null, ct)).AsArray().Select(f => new Row { Key = f!["key"]!.ToString(), Title = f["title"]!.ToString(), Detail = f["description"]?.ToString() ?? "", Data = f.AsObject() }));
        var perms = me["permissions"]!.AsArray().Select(p => p!.ToString()).ToArray();
        bool Can(string p) => perms.Any(x => x == "*" || x == p || x.EndsWith('*') && p.StartsWith(x[..^1], StringComparison.Ordinal));
        if (Can("platform.development.read"))
        {
            var site = (await c.JsonAsync(HttpMethod.Get, "development/site", null, ct)).AsObject();
            var h = site["health"]!;
            Fill(Overview, [
                new() { Title = Texts.Get("Version"), Detail = site["version"]!.ToString() }, new() { Title = Texts.Get("Company"), Detail = site["company"]!.ToString() },
                new() { Title = Texts.Get("Environment"), Detail = $"{site["environment"]} · {site["database"]}" },
                new() { Title = Texts.Get("Health"), Detail = Texts.Get("{0} events waiting, {1} failed, {2} failed workflows today", h["pending"]!, h["deadLetters"]!, h["failedWorkflows"]!), State = (int)h["deadLetters"]! + (int)h["failedWorkflows"]! > 0 ? "bad" : "good" },
                new() { Title = Texts.Get("Users"), Detail = site["users"]!.ToString() }, new() { Title = Texts.Get("Modules"), Detail = string.Join(", ", site["modules"]!.AsArray().Select(m => m!["name"]!.ToString())) }]);
            Fill(Events, (await c.JsonAsync(HttpMethod.Get, "development/events?take=100", null, ct)).AsArray().Select(e => new Row { Key = e!["id"]!.ToString(), Title = e["type"]!.ToString(), Detail = $"{e["occurredAt"]:g} {e["error"]}", State = e["status"]!.ToString() }));
            var ext = (await c.JsonAsync(HttpMethod.Get, "development/extensions", null, ct)).AsArray();
            Fill(Workflows, ext.Where(x => x!["kind"]!.ToString() == "workflow").Select(x => new Row { Key = x!["key"]!.ToString(), Title = x["title"]!.ToString(), Detail = x["detail"]?.ToString() ?? "" }));
        }
        if (Can("platform.plugins.read") || Can("platform.development.read"))
            try { Fill(Plugins, (await c.JsonAsync(HttpMethod.Get, "plugins", null, ct)).AsArray().Select(p => new Row { Key = p!["name"]!.ToString(), Title = p["name"]!.ToString(), Detail = $"{((bool)p["live"]! ? Texts.Get("active") : "")} {((bool)p["staged"]! ? Texts.Get("waits for a restart") : "")}".Trim(), State = (bool)p["hasPrevious"]! ? "previous" : "" })); }
            catch (BagusException) { /* no right to see plugins */ }
    }

    private async Task RecordsAsync(CancellationToken ct)
    {
        Records.Clear();
        if (SelectedType is not { } type) return;
        using var c = _sites.Client();
        var page = await c.ListAsync(type.Key, new ListOptions { Take = 100, Search = SearchText.Length > 0 ? SearchText : null }, ct);
        Fill(Records, page.Items.Select(r => new Row { Key = r["id"]!.ToString(), Title = (r["docNo"] ?? r["code"] ?? r["name"] ?? r["id"])!.ToString(), Detail = string.Join(" · ", new[] { r["name"], r["status"], r["date"] }.Where(x => x is not null).Select(x => x!.ToString())), Data = r }));
    }

    private async Task OpenRecordAsync(Row? row, CancellationToken ct)
    {
        if (row is null || SelectedType is not { } type) return;
        using var c = _sites.Client();
        var path = RecordFiles.Path(_sites.Active!, type.Key, row.Key);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, (await c.GetAsync(type.Key, row.Key, ct)).ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n", ct);
        await _vs.Documents().OpenDocumentAsync(new Uri(path), ct);
    }

    private static string Example(JsonObject f) =>
        new JsonObject((f["input"]?["properties"] as JsonObject ?? []).Select(p => KeyValuePair.Create(p.Key, (JsonNode?)(p.Value?["type"]?.ToJsonString().Contains("number") == true ? JsonValue.Create(0) : p.Value?["type"]?.ToJsonString().Contains("boolean") == true ? JsonValue.Create(false) : JsonValue.Create(""))))).ToJsonString();

    private async Task RunFunctionAsync(CancellationToken ct)
    {
        if (SelectedFunction is not { } f) return;
        if (f.Data?["readOnly"]?.GetValue<bool>() == false && !await _vs.Shell().ShowPromptAsync(Texts.Get("{0} changes data. Run it?", f.Title), PromptOptions.OKCancel, ct)) return;
        using var c = _sites.Client();
        var result = await c.JsonAsync(HttpMethod.Post, "functions/" + Uri.EscapeDataString(f.Key), JsonNode.Parse(FunctionInput), ct);
        FunctionResult = result?.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) ?? "";
    }

    private async Task RetryEventAsync(Row? e, CancellationToken ct)
    {
        if (e is null || e.State != "DeadLetter") return;
        if (!await _vs.Shell().ShowPromptAsync(Texts.Get("Deliver {0} again? Handlers that already ran for it run again.", e.Title), PromptOptions.OKCancel, ct)) return;
        using var c = _sites.Client();
        await c.JsonAsync(HttpMethod.Post, $"development/events/{e.Key}/retry", null, ct);
        await LoadAsync(ct);
    }

    private async Task PluginAsync(Row? p, string action, CancellationToken ct)
    {
        if (p is null) return;
        var question = action == "rollback" ? Texts.Get("Put the previous version of {0} back at the next start?", p.Title) : Texts.Get("Take {0} out at the next start? Its tables and data stay.", p.Title);
        if (!await _vs.Shell().ShowPromptAsync(question, PromptOptions.OKCancel, ct)) return;
        using var c = _sites.Client();
        if (action == "rollback") await c.JsonAsync(HttpMethod.Post, $"plugins/{Uri.EscapeDataString(p.Key)}/rollback", null, ct);
        else await c.JsonAsync(HttpMethod.Delete, $"plugins/{Uri.EscapeDataString(p.Key)}", null, ct);
        await LoadAsync(ct);
    }

    private Task OpenInBrowserAsync(string path)
    {
        var site = _sites.Active ?? throw new InvalidOperationException(Texts.Get("Connect a site first: Extensions > Bagus ERP > Add site."));
        Designers.Browse(site.Url + path);
        return Task.CompletedTask;
    }

    private async Task AddSiteAsync(CancellationToken ct)
    {
        var url = await _vs.Shell().ShowPromptAsync(Texts.Get("Address of the ERP"), InputPromptOptions.Default with { DefaultText = "http://localhost:5080" }, ct);
        if (string.IsNullOrWhiteSpace(url)) return;
        var kind = await _vs.Shell().ShowPromptAsync(Texts.Get("How do you sign in?"), new PromptOptions<int> { Choices = { { Texts.Get("API client (recommended)"), 1 }, { Texts.Get("User name and password"), 0 } }, DismissedReturns = -1 }, ct);
        if (kind < 0) return;
        bool? client = kind == 1;
        var user = await _vs.Shell().ShowPromptAsync(client.Value ? Texts.Get("Client id") : Texts.Get("User name"), InputPromptOptions.Default with { DefaultText = client.Value ? "" : "admin" }, ct);
        if (string.IsNullOrWhiteSpace(user)) return;
        var secret = await _vs.Shell().ShowPromptAsync(client.Value ? Texts.Get("Client secret") : Texts.Get("Password"), InputPromptOptions.Default, ct);
        if (string.IsNullOrEmpty(secret)) return;
        await _sites.AddAsync(url, client.Value, user.Trim(), secret, ct);
        await LoadAsync(ct);
    }
}

/// <summary>Records are edited as files below %TEMP%\BagusErp\records\{site}\{type}\{id}.json.</summary>
public static class RecordFiles
{
    public static string Root => System.IO.Path.Combine(System.IO.Path.GetTempPath(), "BagusErp", "records");
    public static string Path(Site site, string type, string id) => System.IO.Path.Combine(Root, site.Id, type.Replace('/', '~'), id + ".json");

    /// <summary>The site, type and id of a record file, or null for any other file.</summary>
    public static (string Site, string Type, string Id)? Parse(string file)
    {
        var full = System.IO.Path.GetFullPath(file);
        if (!full.StartsWith(Root + System.IO.Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return null;
        var parts = full[(Root.Length + 1)..].Split(System.IO.Path.DirectorySeparatorChar);
        return parts.Length == 3 && parts[2].EndsWith(".json", StringComparison.OrdinalIgnoreCase) && Guid.TryParse(parts[2][..^5], out _) ? (parts[0], parts[1].Replace('~', '/'), parts[2][..^5]) : null;
    }
}
