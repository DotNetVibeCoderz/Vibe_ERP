using System.Diagnostics;
using System.Text.Json.Nodes;
using BagusErp.Client;
using BagusErp.DevKit;
using Microsoft.VisualStudio.Extensibility;
using Microsoft.VisualStudio.Extensibility.Commands;
using Microsoft.VisualStudio.Extensibility.Shell;
using Microsoft.VisualStudio.Extensibility.Shell.FileDialog;

namespace BagusErp.VisualStudio;

/// <summary>Local workflow designers that are open, one per file. They stop when Visual Studio closes the extension.</summary>
public sealed class Designers : IDisposable
{
    private readonly Dictionary<string, (WorkflowDesigner Designer, CancellationTokenSource Stop)> _open = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lock _gate = new();

    public string Open(BagusClient erp, string file)
    {
        lock (_gate)
        {
            if (_open.TryGetValue(file, out var known)) { erp.Dispose(); return known.Designer.Url; }
            var designer = new WorkflowDesigner(erp, file);
            var stop = new CancellationTokenSource();
            _open[file] = (designer, stop);
            _ = designer.RunAsync(_ => { }, stop.Token).ContinueWith(_ => { lock (_gate) _open.Remove(file); designer.Dispose(); erp.Dispose(); }, TaskScheduler.Default);
            return designer.Url;
        }
    }

    public static void Browse(string url) => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();

    public void Dispose() { lock (_gate) foreach (var (_, s) in _open.Values) s.Cancel(); }
}

internal static class Run
{
    /// <summary>Errors become a message box with a sentence for people, never an unhandled exception in Visual Studio.</summary>
    public static async Task GuardAsync(VisualStudioExtensibility vs, Func<Task> work, CancellationToken ct)
    {
        try { await work(); }
        catch (Exception e) when (e is BagusException or HttpRequestException or InvalidOperationException or IOException or System.Text.Json.JsonException or UriFormatException or UnauthorizedAccessException)
        {
            await vs.Shell().ShowPromptAsync((e is BagusException b ? $"{b.Message} ({(int)b.Status})" : e.Message) + (File.Exists(Log.File) && File.GetLastWriteTime(Log.File) > DateTime.Now.AddMinutes(-10) ? "\n\n" + Texts.Get("Details: {0}", Log.File) : ""), PromptOptions.OK, ct);
        }
    }

    public static async Task<string?> ActiveFileAsync(IClientContext context, CancellationToken ct) => (await context.GetActiveTextViewAsync(ct))?.Document.Uri.LocalPath;

    public static async Task<ErpProject> ProjectAsync(IClientContext context, CancellationToken ct)
    {
        var file = await ActiveFileAsync(context, ct) ?? throw new InvalidOperationException(Texts.Get("Open a file of the project first."));
        return ErpProject.Find(Path.GetDirectoryName(file)!);
    }

    public static Log Output() => new();
}

/// <summary>What builds and deployments write, in %LOCALAPPDATA%\BagusErp\visualstudio.log. Messages name the file when something fails.</summary>
internal sealed class Log
{
    public static string File { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BagusErp", "visualstudio.log");
    private readonly Lock _gate = new();
    public Log() { Directory.CreateDirectory(Path.GetDirectoryName(File)!); System.IO.File.WriteAllText(File, $"{DateTime.Now:G}\n"); }
    public void Line(string text) { lock (_gate) System.IO.File.AppendAllText(File, text + "\n"); }
}

[VisualStudioContribution]
internal sealed class ShowWindow : Command
{
    public override CommandConfiguration CommandConfiguration => new("%BagusErp.ShowWindow%") { Placements = [CommandPlacement.KnownPlacements.ExtensionsMenu, CommandPlacement.KnownPlacements.ViewOtherWindowsMenu], Icon = new(ImageMoniker.KnownValues.Database, IconSettings.IconAndText) };
    public override Task ExecuteCommandAsync(IClientContext context, CancellationToken ct) => Extensibility.Shell().ShowToolWindowAsync<BagusWindow>(activate: true, ct);
}

[VisualStudioContribution]
internal sealed class DesignWorkflow(Designers designers, SiteStore sites) : Command
{
    public override CommandConfiguration CommandConfiguration => new("%BagusErp.DesignWorkflow%") { Placements = [CommandPlacement.KnownPlacements.ExtensionsMenu], Icon = new(ImageMoniker.KnownValues.WorkflowAssociationForm, IconSettings.IconAndText), EnabledWhen = ActivationConstraint.ClientContext(ClientContextKey.Shell.ActiveSelectionFileName, @"\.workflow\.json$") };
    public override Task ExecuteCommandAsync(IClientContext context, CancellationToken ct) => Run.GuardAsync(Extensibility, async () =>
    {
        var file = await Run.ActiveFileAsync(context, ct);
        if (file is null || !file.EndsWith(".workflow.json", StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException(Texts.Get("Open a .workflow.json file first."));
        await Extensibility.Documents().SaveAllAsync(ct);
        var erp = sites.Client();
        await erp.JsonAsync(HttpMethod.Get, "meta/me", null, ct);
        Designers.Browse(designers.Open(erp, file));
    }, ct);
}

[VisualStudioContribution]
internal sealed class PushWorkflow(SiteStore sites) : Command
{
    public override CommandConfiguration CommandConfiguration => new("%BagusErp.PushWorkflow%") { Placements = [CommandPlacement.KnownPlacements.ExtensionsMenu], Icon = new(ImageMoniker.KnownValues.Upload, IconSettings.IconAndText), EnabledWhen = ActivationConstraint.ClientContext(ClientContextKey.Shell.ActiveSelectionFileName, @"\.workflow\.json$") };
    public override Task ExecuteCommandAsync(IClientContext context, CancellationToken ct) => Run.GuardAsync(Extensibility, async () =>
    {
        var file = await Run.ActiveFileAsync(context, ct) ?? throw new InvalidOperationException(Texts.Get("Open a .workflow.json file first."));
        await Extensibility.Documents().SaveAllAsync(ct);
        using var erp = sites.Client();
        var (record, created) = await WorkflowFiles.PushAsync(erp, await File.ReadAllTextAsync(file, ct), ct);
        await Extensibility.Shell().ShowPromptAsync(created ? Texts.Get("{0} was created on {1}. It runs once it is published.", record["code"]!, sites.Active!.Name) : Texts.Get("{0} was updated on {1}.", record["code"]!, sites.Active!.Name), PromptOptions.OK, ct);
    }, ct);
}

[VisualStudioContribution]
internal sealed class SendRecord(SiteStore sites) : Command
{
    public override CommandConfiguration CommandConfiguration => new("%BagusErp.SendRecord%") { Placements = [CommandPlacement.KnownPlacements.ExtensionsMenu], Icon = new(ImageMoniker.KnownValues.Save, IconSettings.IconAndText) };
    public override Task ExecuteCommandAsync(IClientContext context, CancellationToken ct) => Run.GuardAsync(Extensibility, async () =>
    {
        var file = await Run.ActiveFileAsync(context, ct);
        if (file is null || RecordFiles.Parse(file) is not { } r) throw new InvalidOperationException(Texts.Get("Open a record from the Bagus ERP window first."));
        var site = sites.All.FirstOrDefault(s => s.Id == r.Site) ?? throw new InvalidOperationException(Texts.Get("The site of this record is no longer connected."));
        await Extensibility.Documents().SaveAllAsync(ct);
        using var erp = sites.Client(site);
        var saved = await erp.UpdateAsync(r.Type, r.Id, Records.Editable(JsonNode.Parse(await File.ReadAllTextAsync(file, ct))!.AsObject(), await erp.JsonAsync(HttpMethod.Get, "meta/types", null, ct), r.Type), ct);
        await File.WriteAllTextAsync(file, saved.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }) + "\n", ct);
        await Extensibility.Shell().ShowPromptAsync(Texts.Get("Saved on {0}.", site.Name), PromptOptions.OK, ct);
    }, ct);
}

public static class Records
{
    /// <summary>The server refuses fields it does not know; keep the editable fields of the type, the version and the lines.</summary>
    public static JsonObject Editable(JsonObject record, JsonNode types, string type)
    {
        var t = types.AsArray().FirstOrDefault(x => x!["key"]!.ToString() == type) ?? throw new InvalidOperationException(type);
        var names = t["fields"]!.AsArray().Where(f => !(bool)f!["readOnly"]!).Select(f => f!["name"]!.ToString()).Append("version").Append("custom").ToHashSet(StringComparer.OrdinalIgnoreCase);
        var lineNames = t["lines"]!.AsArray().Select(f => f!["name"]!.ToString()).Append("id").ToHashSet(StringComparer.OrdinalIgnoreCase);
        var result = new JsonObject(record.Where(p => names.Contains(p.Key)).Select(p => KeyValuePair.Create(p.Key, p.Value?.DeepClone())));
        if (record["lines"] is JsonArray lines) result["lines"] = new JsonArray([.. lines.Select(l => (JsonNode?)new JsonObject(l!.AsObject().Where(p => lineNames.Contains(p.Key)).Select(p => KeyValuePair.Create(p.Key, p.Value?.DeepClone()))))]);
        return result;
    }
}

[VisualStudioContribution]
internal sealed class SetUpDebugging : Command
{
    public override CommandConfiguration CommandConfiguration => new("%BagusErp.SetUpDebugging%") { Placements = [CommandPlacement.KnownPlacements.ExtensionsMenu], Icon = new(ImageMoniker.KnownValues.Run, IconSettings.IconAndText) };
    public override Task ExecuteCommandAsync(IClientContext context, CancellationToken ct) => Run.GuardAsync(Extensibility, async () =>
    {
        var project = await Run.ProjectAsync(context, ct);
        var output = Run.Output();
        var file = await DevHost.WriteLaunchProfileAsync(project, "http://localhost:5080", output.Line, ct);
        await Extensibility.Shell().ShowPromptAsync(Texts.Get("The profile \"Bagus ERP (local)\" was added to {0}. Choose it next to the start button and press F5: the local ERP starts with your plugin and stops at its breakpoints. Sign in as admin with Demo12345!.", file), PromptOptions.OK, ct);
    }, ct);
}

[VisualStudioContribution]
internal sealed class Deploy(SiteStore sites) : Command
{
    public override CommandConfiguration CommandConfiguration => new("%BagusErp.Deploy%") { Placements = [CommandPlacement.KnownPlacements.ExtensionsMenu], Icon = new(ImageMoniker.KnownValues.PublishOnDemand, IconSettings.IconAndText) };
    public override Task ExecuteCommandAsync(IClientContext context, CancellationToken ct) => Run.GuardAsync(Extensibility, async () =>
    {
        var project = await Run.ProjectAsync(context, ct);
        var site = sites.Active ?? throw new InvalidOperationException(Texts.Get("Connect a site first: Extensions > Bagus ERP > Add site."));
        if (!await Extensibility.Shell().ShowPromptAsync(Texts.Get("Build {0} and send it to {1}? A plugin runs with full trust there and becomes active after a restart.", project.Plugin ?? "", site.Name), PromptOptions.OKCancel, ct)) return;
        var output = Run.Output();
        using var erp = sites.Client();
        await Plugins.DeployAsync(project, erp, false, output.Line, ct);
        await Extensibility.Shell().ShowPromptAsync(Texts.Get("{0} is on {1}. It becomes active when the site starts again.", project.Plugin ?? "", site.Name), PromptOptions.OK, ct);
    }, ct);
}

[VisualStudioContribution]
internal sealed class NewProject : Command
{
    public override CommandConfiguration CommandConfiguration => new("%BagusErp.NewProject%") { Placements = [CommandPlacement.KnownPlacements.ExtensionsMenu], Icon = new(ImageMoniker.KnownValues.NewItem, IconSettings.IconAndText) };
    public override Task ExecuteCommandAsync(IClientContext context, CancellationToken ct) => Run.GuardAsync(Extensibility, async () =>
    {
        var shell = Extensibility.Shell();
        var kinds = Templates.All.Where(t => !t.Item).GroupBy(t => t.Key).Select(g => g.FirstOrDefault(x => x.Language == "C#") ?? g.First()).ToList();
        var options = new PromptOptions<int> { DismissedReturns = -1 };
        for (var i = 0; i < kinds.Count; i++) options.Choices.Add(Texts.Get(kinds[i].Name), i);
        var chosen = await shell.ShowPromptAsync(Texts.Get("New project"), options, ct);
        if (chosen < 0) return;
        var template = kinds[chosen];
        var languages = Templates.All.Where(t => t.Key == template.Key).ToList();
        if (languages.Count > 1)
        {
            var pick = new PromptOptions<int> { DismissedReturns = -1 };
            for (var i = 0; i < languages.Count; i++) pick.Choices.Add(languages[i].Language, i);
            var language = await shell.ShowPromptAsync(Texts.Get("Programming language"), pick, ct);
            if (language < 0) return;
            template = languages[language];
        }
        var name = await shell.ShowPromptAsync(Texts.Get("Name, letters and digits"), InputPromptOptions.Default with { DefaultText = "Acme" }, ct);
        if (string.IsNullOrWhiteSpace(name)) return;
        if (!Templates.IsValidName(name)) throw new InvalidOperationException(Texts.Get("Use letters and digits, and start with a letter."));
        var parent = await shell.ShowOpenFolderDialogAsync(new FolderDialogOptions { Title = Texts.Get("Folder to create it in") }, ct);
        if (parent is null) return;
        var folder = Path.Combine(parent, name);
        if (Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any()) throw new InvalidOperationException(Texts.Get("The folder {0} is not empty.", folder));
        var files = Templates.Create(template, name, folder);
        var solution = files.FirstOrDefault(f => f.EndsWith(".sln", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".slnx", StringComparison.OrdinalIgnoreCase)) ?? files.FirstOrDefault(f => f.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase));
        await shell.ShowPromptAsync(Texts.Get("{0} was created in {1}.", name, folder) + (solution is null ? "" : " " + Texts.Get("Open {0} with File > Open to start.", Path.GetFileName(solution))), PromptOptions.OK, ct);
    }, ct);
}
