using System.Collections.ObjectModel;
using System.IO.Compression;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using AvaloniaEdit.Document;
using BagusAppGen.Ai;
using BagusErp.Client;
using BagusErp.DevKit;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BagusAppGen;

public sealed partial class FileNode(string name, string path, bool folder) : ObservableObject
{
    public string Name => name;
    public string Path => path;
    public bool IsFolder => folder;
    public ObservableCollection<FileNode> Children { get; } = [];
    [ObservableProperty] private bool _expanded;
}

public sealed partial class OpenFile : ObservableObject
{
    public OpenFile(string path) { (Path, Document) = (path, new TextDocument(File.ReadAllText(path))); Document.TextChanged += (_, _) => Dirty = true; }
    public string Path { get; }
    public string Name => System.IO.Path.GetFileName(Path);
    public TextDocument Document { get; }
    [ObservableProperty] private bool _dirty;
    public void Save() { File.WriteAllText(Path, Document.Text); Dirty = false; }
    public void Reload() { var text = File.ReadAllText(Path); if (text != Document.Text) Document.Replace(0, Document.TextLength, text); Dirty = false; }
}

public abstract partial class ChatPart : ObservableObject;
public sealed partial class TextPart : ChatPart { [ObservableProperty] private string _text = ""; }
public sealed partial class StepPart(string title, string subject) : ChatPart
{
    public string Title => title;
    public string Subject => subject;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Failed), nameof(Running))] private bool? _ok;
    [ObservableProperty] private string _result = "";
    [ObservableProperty] private bool _last = true, _open;
    public bool Failed => Ok == false;
    public bool Running => Ok is null;
}
public sealed partial class ErrorPart(string text) : ChatPart { public string Text => text; }

public sealed partial class ChatMessageItem(bool mine) : ObservableObject
{
    public bool Mine => mine;
    public bool Jack => !mine;
    public ObservableCollection<ChatPart> Parts { get; } = [];
    public List<Bitmap> Pictures { get; init; } = [];
    public IReadOnlyDictionary<string, string?> Changes { get; set; } = new Dictionary<string, string?>();
    [ObservableProperty] private string? _changed;
}

/// <summary>Questions to the person. The window shows them; tests answer them.</summary>
public interface IDialogs
{
    Task<bool> ConfirmAsync(string title, string text, string action, string? detail = null);
}

public sealed partial class MainViewModel : ObservableObject, IJackHost
{
    private static readonly Texts T = App.Texts;
    private readonly Web _web = new();
    private readonly Jack _jack;
    private CancellationTokenSource? _turn, _run;

    public MainViewModel(Settings settings, Func<Microsoft.Extensions.AI.IChatClient>? clients = null)
    {
        Settings = settings;
        _jack = new Jack(this, new Tools(this, _web), clients);
        Workspace.FileChanged += path => Dispatcher.UIThread.Post(() => OnFileChanged(path));
        (_lineNumbers, _chatVisible, _programmingLanguage) = (settings.LineNumbers, settings.ChatVisible, settings.ProgrammingLanguage);
        RefreshModels();
    }

    public Settings Settings { get; }
    public Workspace Workspace { get; } = new();
    public IDialogs? Dialogs { get; set; }
    public string ProjectsFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "BagusApps");
    public string[] ProgrammingLanguages { get; } = ["C#", "TypeScript", "Python", "Go", "Java"];

    public ObservableCollection<FileNode> Tree { get; } = [];
    public ObservableCollection<OpenFile> Files { get; } = [];
    public ObservableCollection<string> Logs { get; } = [];
    public ObservableCollection<ChatMessageItem> Chat { get; } = [];
    public ObservableCollection<Picture> Attached { get; } = [];
    public ObservableCollection<ModelChoice> Models { get; } = [];

    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanDesign))] private OpenFile? _current;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasProject), nameof(CanBuild), nameof(CanTest), nameof(CanRun), nameof(CanDeploy), nameof(WindowTitle))] private string _projectName = "";
    [ObservableProperty] private string _status = T["Ready"];
    [ObservableProperty] private string _caret = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanBuild), nameof(CanTest), nameof(CanRun), nameof(CanDeploy), nameof(CanDesign))] private bool _working;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanSend))] private bool _thinking;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanSend))] private string _question = "";
    [ObservableProperty] private bool _lineNumbers, _chatVisible;
    [ObservableProperty] private string _programmingLanguage;
    [ObservableProperty] private ModelChoice? _model;
    [ObservableProperty] private string _tokens = "";
    [ObservableProperty] private string? _url;

    public bool HasProject => Workspace.Folder is not null;
    public bool CanBuild => !Working && Workspace.Project?.Build is not null;
    public bool CanTest => !Working && Workspace.Project?.Test is not null;
    public bool CanRun => !Working && Workspace.Project?.Run is not null;
    public bool CanDeploy => !Working && HasProject;
    /// <summary>A workflow file can be drawn in the designer of the connected ERP.</summary>
    public bool CanDesign => !Working && Current?.Path.EndsWith(".workflow.json", StringComparison.OrdinalIgnoreCase) == true;
    public bool CanSend => !Thinking && Question.Trim().Length > 0;
    public string WindowTitle => ProjectName.Length > 0 ? ProjectName + " – Bagus App Generator" : "Bagus App Generator";

    partial void OnLineNumbersChanged(bool value) { Settings.LineNumbers = value; Settings.Save(); }
    partial void OnChatVisibleChanged(bool value) { Settings.ChatVisible = value; Settings.Save(); }
    partial void OnProgrammingLanguageChanged(string value) { Settings.ProgrammingLanguage = value; Settings.Save(); }
    partial void OnModelChanged(ModelChoice? value) { if (value is null || value.Provider == Settings.Provider && value.Model == Settings.Model) return; (Settings.Provider, Settings.Model) = (value.Provider, value.Model); Settings.Save(); }

    // ---- settings
    public void RefreshModels()
    {
        Models.Clear();
        foreach (var (p, s) in Settings.Providers) if (s.Ready(p)) foreach (var m in s.ModelList) Models.Add(new(p, m));
        Model = Models.FirstOrDefault(m => m.Provider == Settings.Provider && m.Model == Settings.Model) ?? Models.FirstOrDefault();
    }

    // ---- logs
    public void Log(string line) => Dispatcher.UIThread.Post(() => { Logs.Add(line); while (Logs.Count > 5000) Logs.RemoveAt(0); });

    // ---- project
    public Task OpenProjectAsync(string folder) => Dispatcher.UIThread.InvokeAsync(() =>
    {
        try { Workspace.Open(folder); }
        catch (System.Text.Json.JsonException e) { Log("bagus.json: " + e.Message); Workspace.Open(null); return; }
        Files.Clear();
        Current = null;
        Settings.LastProject = Workspace.Folder!;
        Settings.Save();
        RefreshTree();
        ProjectName = Path.GetFileName(Workspace.Folder!.TrimEnd(Path.DirectorySeparatorChar));
        OnPropertyChanged(nameof(CanBuild));
        if (File.Exists(Path.Combine(folder, "README.md"))) Open(Path.Combine(folder, "README.md"));
        Status = T["Opened {0}", ProjectName];
    }).GetTask();

    public void CloseProject()
    {
        _run?.Cancel();
        Workspace.Open(null);
        Files.Clear(); Tree.Clear();
        (Current, Settings.LastProject, ProjectName, Status) = (null, "", "", T["Ready"]);
        Settings.Save();
    }

    public IReadOnlyList<string> CreateProject(Template? template, string name, string parent)
    {
        if (!Templates.IsValidName(name)) throw new InvalidOperationException(T["'{0}' is not a valid name. Use letters and digits, and start with a letter.", name]);
        var folder = Path.Combine(parent, name);
        if (Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any()) throw new InvalidOperationException(T["The folder {0} is not empty.", folder]);
        if (template is not null) return Templates.Create(template, name, folder);
        Directory.CreateDirectory(folder);
        return [];
    }

    public void RefreshTree()
    {
        var open = new HashSet<string>();
        void Collect(IEnumerable<FileNode> nodes) { foreach (var n in nodes) { if (n.Expanded) open.Add(n.Path); Collect(n.Children); } }
        Collect(Tree);
        Tree.Clear();
        if (Workspace.Folder is null) return;
        void Fill(string folder, ObservableCollection<FileNode> into, int depth)
        {
            foreach (var d in Directory.EnumerateDirectories(folder).Order()) { var name = Path.GetFileName(d); if (Workspace.Skipped(name) || depth > 12) continue; var n = new FileNode(name, d, true) { Expanded = open.Contains(d) || open.Count == 0 && depth == 0 }; into.Add(n); Fill(d, n.Children, depth + 1); }
            foreach (var f in Directory.EnumerateFiles(folder).Order()) into.Add(new FileNode(Path.GetFileName(f), f, false));
        }
        Fill(Workspace.Folder, Tree, 0);
    }

    private void OnFileChanged(string path)
    {
        RefreshTree();
        var open = Files.FirstOrDefault(f => f.Path.Equals(path, StringComparison.OrdinalIgnoreCase));
        if (!File.Exists(path)) { if (open is not null) Close(open); return; }
        if (open is null) { Open(path); return; }
        open.Reload();
        Current = open;
    }

    public void Open(string path)
    {
        var f = Files.FirstOrDefault(x => x.Path.Equals(path, StringComparison.OrdinalIgnoreCase));
        if (f is null)
        {
            if (new FileInfo(path).Length > 5_000_000 || Array.IndexOf(File.ReadAllBytes(path), (byte)0) >= 0) { Status = T["{0} is not a text file.", Path.GetFileName(path)]; return; }
            Files.Add(f = new OpenFile(path));
        }
        Current = f;
    }

    public void Close(OpenFile file)
    {
        var i = Files.IndexOf(file);
        Files.Remove(file);
        if (Current == file || Current is null) Current = Files.Count == 0 ? null : Files[Math.Clamp(i, 0, Files.Count - 1)];
    }

    public void SaveAll() { foreach (var f in Files.Where(f => f.Dirty)) f.Save(); Status = T["Saved"]; }

    // ---- build, test, run, deploy
    private async Task DoAsync(string name, Func<CancellationToken, Task<int>> work)
    {
        if (Working) return;
        SaveAll();
        Workspace.Reload();
        _run = new();
        (Working, Status) = (true, T["{0}…", name]);
        Log($"── {name}");
        try
        {
            var code = await work(_run.Token);
            Status = code == 0 ? T["{0} finished", name] : T["{0} ended with code {1}", name, code];
        }
        catch (OperationCanceledException) { Status = T["{0} stopped", name]; }
        catch (Exception e) when (e is InvalidOperationException or IOException or HttpRequestException or BagusException or UnauthorizedAccessException) { Log(e.Message); Status = T["{0} failed", name]; }
        finally { Log(Status); Working = false; Url = null; _run = null; RefreshTree(); }
    }

    private ErpProject Project => Workspace.Project ?? throw new InvalidOperationException(T["This folder has no bagus.json."]);

    public Task BuildAsync() => DoAsync(T["Build"], async ct =>
    {
        if (Project.Setup is { } setup && await Shell.RunAsync(setup, Project.Folder, Log, ct: ct) is not 0 and var code) return code;
        return await Shell.RunAsync(Project.Build!, Project.Folder, Log, ct: ct);
    });

    public Task TestAsync() => DoAsync(T["Test"], ct => Shell.RunAsync(Project.Test!, Project.Folder, Log, ct: ct));

    public Task RunAsync() => DoAsync(T["Run"], async ct =>
    {
        if (Project.Plugin is not null)
        {
            await Plugins.PublishAsync(Project, Path.Combine(Project.Folder, ".bagus", "plugins"), Log, "Debug", ct);
            Url = "http://localhost:5080";
            Log(T["The ERP starts at {0}. User admin, password Demo12345!", Url]);
            return await DevHost.RunAsync(Project.Folder, Url, Log, ct: ct);
        }
        Url = Project.Url;
        var environment = new Dictionary<string, string?> { ["BAGUS_URL"] = Settings.ErpUrl };
        if (Settings.ErpClientId.Length > 0) (environment["BAGUS_CLIENT_ID"], environment["BAGUS_CLIENT_SECRET"]) = (Settings.ErpClientId, Settings.ErpClientSecret);
        return await Shell.RunAsync(Project.Run!, Project.Folder, Log, environment, ct);
    });

    public Task DesignAsync()
    {
        if (Current is not { } file || !CanDesign) return Task.CompletedTask;
        return DoAsync(T["Design workflow"], async ct =>
        {
            using var erp = Tools.Connect(Settings);
            await erp.JsonAsync(HttpMethod.Get, "meta/me", null, ct);
            using var designer = new WorkflowDesigner(erp, file.Path);
            Url = designer.Url;
            Log(T["The designer is open in the browser. Saving there writes {0}. Stop ends it.", file.Name]);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(designer.Url) { UseShellExecute = true })?.Dispose();
            await designer.RunAsync(f => Log(T["Saved {0}", Path.GetFileName(f)]), ct);
            return 0;
        });
    }

    public void Stop() => _run?.Cancel();

    /// <summary>A plugin goes to the connected ERP. Any other project becomes a zip file that is ready to copy to a server.</summary>
    public async Task DeployAsync()
    {
        Workspace.Reload();
        if (Workspace.Project?.Plugin is { } plugin)
        {
            if (Dialogs is null || !await Dialogs.ConfirmAsync(T["Deploy {0}", plugin], T["The plugin is built and sent to {0}. It runs with full trust there and becomes active after a restart.", Settings.ErpUrl], T["Deploy"])) return;
            await DoAsync(T["Deploy"], async ct => { using var erp = Tools.Connect(Settings); await Plugins.DeployAsync(Project, erp, false, Log, ct); return 0; });
            return;
        }
        await DoAsync(T["Deploy"], async ct =>
        {
            var name = Path.GetFileName(Workspace.Folder!);
            var target = Path.Combine(Workspace.Folder!, "publish");
            Directory.CreateDirectory(target);
            var zip = Path.Combine(target, name + ".zip");
            File.Delete(zip);
            if (Workspace.Project?.Language == "C#")
            {
                var work = Directory.CreateTempSubdirectory("bagus-").FullName;
                try
                {
                    if (await Shell.RunAsync("dotnet", ["publish", "-c", "Release", "-o", work, "--nologo"], Workspace.Folder!, Log, ct: ct) is not 0 and var code) return code;
                    ZipFile.CreateFromDirectory(work, zip);
                }
                finally { Directory.Delete(work, true); }
            }
            else
            {
                using var archive = ZipFile.Open(zip, ZipArchiveMode.Create);
                foreach (var f in Workspace.Files().Where(f => !Workspace.Secret(f)).ToList()) archive.CreateEntryFromFile(Path.Combine(Workspace.Folder!, f), f);
            }
            Log(T["Ready to copy to a server: {0}", zip]);
            return 0;
        });
    }

    // ---- Jack
    public Task<bool> ApproveAsync(string title, string detail, CancellationToken ct) => Dispatcher.UIThread.InvokeAsync(() => Dialogs?.ConfirmAsync(T["Jack wants to run a command"], title, T["Run command"], detail) ?? Task.FromResult(false));

    private sealed class View(MainViewModel owner, ChatMessageItem item) : IJackView
    {
        private void Add(ChatPart p) { if (p is StepPart && item.Parts.LastOrDefault() is StepPart before) before.Last = false; item.Parts.Add(p); }
        public void Text(string delta) => Dispatcher.UIThread.Post(() => { if (item.Parts.LastOrDefault() is TextPart t) t.Text += delta; else if (delta.Trim().Length > 0) Add(new TextPart { Text = delta.TrimStart() }); });
        public Action<bool, string> Step(string function, string subject)
        {
            var step = new StepPart(T[Title(function)], subject);
            Dispatcher.UIThread.Post(() => { Add(step); owner.Status = $"Jack: {step.Title} {subject}"; });
            return (ok, result) => Dispatcher.UIThread.Post(() => (step.Result, step.Ok) = (result.Length > 4000 ? result[..4000] + "…" : result, ok));
        }

        private static string Title(string function) => function switch
        {
            "ListTemplates" => "Look at templates", "CreateProject" => "Create project", "AddItem" => "Add item", "ListFiles" => "Look at files", "ReadFile" => "Read", "WriteFile" => "Write", "EditFile" => "Change", "DeleteFile" => "Delete",
            "SearchFiles" => "Search files", "Build" => "Build", "Test" => "Test", "RunCommand" => "Run command", "BagusGuide" => "Read guide", "TemplateSource" => "Read example", "ErpTypes" => "Look at ERP types", "ErpRecords" => "Look at ERP records",
            "ErpFunctions" => "Look at ERP functions", "ErpSite" => "Look at ERP status", "SearchInternet" => "Search internet", "ScrapeWebPage" => "Read web page", "Calculate" => "Calculate", "DateAndTime" => "Look at the clock", _ => function
        };
    }

    public async Task SendAsync()
    {
        if (!CanSend) return;
        if (Model is null) { ChatVisible = true; Chat.Add(new(false) { Parts = { new ErrorPart(T["Choose a model first. Add an API key in Settings, or the address of Ollama."]) } }); return; }
        SaveAll(); // Jack reads the files from disk
        var (text, pictures) = (Question.Trim(), Attached.ToArray());
        Chat.Add(new(true) { Parts = { new TextPart { Text = text } }, Pictures = [.. pictures.Select(p => new Bitmap(new MemoryStream(p.Data)))] });
        var answer = new ChatMessageItem(false);
        Chat.Add(answer);
        (Question, Thinking, Status) = ("", true, T["Jack is working…"]);
        Attached.Clear();
        _turn = new();
        var end = T["Jack is done"];
        try { await Task.Run(() => _jack.AskAsync(text, pictures, ProgrammingLanguage, new View(this, answer), _turn.Token)); }
        catch (OperationCanceledException) { end = T["Jack was stopped"]; }
        catch (Exception e) // providers throw their own types; the person sees the message and can go on
        {
            Log(e.GetType().Name + ": " + e.Message);
            await Dispatcher.UIThread.InvokeAsync(() => answer.Parts.Add(new ErrorPart(T[e.Message])));
            end = T["Jack could not finish"];
        }
        finally
        {
            _turn = null;
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                answer.Changes = new Dictionary<string, string?>(Workspace.Changes);
                if (answer.Changes.Count > 0) answer.Changed = string.Join(", ", answer.Changes.Keys.Take(6)) + (answer.Changes.Count > 6 ? " …" : "");
                Tokens = T["{0} tokens", (_jack.InputTokens + _jack.OutputTokens).ToString("N0")];
                Workspace.Reload();
                OnPropertyChanged(nameof(CanBuild)); OnPropertyChanged(nameof(CanTest)); OnPropertyChanged(nameof(CanRun));
                (Thinking, Status) = (false, end); // after the steps that are still waiting to be shown
            });
        }
    }

    public void StopJack() => _turn?.Cancel();
    public void ClearChat() { if (Thinking) return; _jack.Clear(); Chat.Clear(); Attached.Clear(); Tokens = ""; }
    public void Undo(ChatMessageItem item) { if (Thinking) return; Workspace.Undo(item.Changes); item.Changed = null; Status = T["Jack's changes were undone"]; }

    public bool Attach(string path)
    {
        var type = Path.GetExtension(path).ToLowerInvariant() switch { ".png" => "image/png", ".jpg" or ".jpeg" => "image/jpeg", ".webp" => "image/webp", ".gif" => "image/gif", _ => null };
        if (type is null || new FileInfo(path).Length > 5_000_000) { Status = T["Attach a PNG, JPEG, WebP or GIF picture of at most 5 MB."]; return false; }
        Attached.Add(new(Path.GetFileName(path), type, File.ReadAllBytes(path)));
        return true;
    }
}

public sealed record ModelChoice(Provider Provider, string Model) { public override string ToString() => $"{Model}  ·  {Provider}"; }
