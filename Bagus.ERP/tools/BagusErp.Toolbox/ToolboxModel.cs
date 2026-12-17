using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BagusErp.Toolbox.Desktop;

/// <summary>A finding as the window shows it.</summary>
public sealed record FindingView(Finding Finding, string FixTitle)
{
    public string Title => Finding.Title;
    public string Detail => Finding.Detail;
    public string Area => Finding.Area.ToString().ToUpperInvariant();
    public string Tone => Finding.Severity.ToString().ToLowerInvariant();
    public bool CanFix => Finding.FixId is not null;
}

public sealed record Bar(string Label, int Count, double Height);
public sealed record StepView(string Title, string Detail, bool Ok)
{
    public string Mark => Ok ? "✓" : "✗";
    public string Tone => Ok ? "ok" : "critical";
    public string Line => $"{Mark} {Title}";
}
public sealed record RunView(string When, string Kind, string Status, string Summary);
public sealed record BackupView(BackupRecord Record)
{
    public string Name => Path.GetFileName(Record.Path);
    public string When => Record.At.ToLocalTime().ToString("dd MMM yyyy HH:mm");
    public string Size => Checks.Bytes(Record.Size);
    public string Lock => Record.Encrypted ? "encrypted" : "plain";
    public string Path0 => Record.Path;
}

/// <summary>Everything the window shows and does. Each action opens its own connection, so a lost connection never sticks.</summary>
public sealed partial class ToolboxModel : ObservableObject, IDisposable
{
    private readonly Store _store;
    public ToolboxModel(Store? store = null)
    {
        Steps.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasSteps));
        _store = store ?? new Store();
        T = Texts.Current();
        LoadServers();
        var ai = AiSettings.From(_store);
        (AiEndpoint, AiModel) = (ai?.Endpoint ?? "", ai?.Model ?? "");
    }

    public Dictionary<string, string> T { get; private set; }
    public ObservableCollection<Server> Servers { get; } = [];
    public ObservableCollection<Server> Targets { get; } = [];
    public ObservableCollection<FindingView> Findings { get; } = [];
    public ObservableCollection<FindingView> SecurityFindings { get; } = [];
    public ObservableCollection<Fix> Catalogue { get; } = [.. Fixes.All];
    public ObservableCollection<BackupView> BackupList { get; } = [];
    public ObservableCollection<StepView> Steps { get; } = [];
    public ObservableCollection<Bar> Bars { get; } = [];
    public ObservableCollection<LogGroup> Groups { get; } = [];
    public ObservableCollection<AddressCount> Refused { get; } = [];
    public ObservableCollection<AddressCount> FailedSsh { get; } = [];
    public ObservableCollection<RunView> History { get; } = [];

    [ObservableProperty] private string _page = "overview";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Tape), nameof(Where))] private Server? _server;
    [ObservableProperty] private bool _busy;
    [ObservableProperty] private string _status = "";
    [ObservableProperty] private string? _error;

    // Overview
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasCheck), nameof(Tape), nameof(ScoreText), nameof(ScoreTone), nameof(Product), nameof(CpuText), nameof(MemoryText), nameof(DiskText), nameof(ServiceText), nameof(HealthText), nameof(CpuSub), nameof(MemorySub), nameof(DiskSub), nameof(ServiceSub), nameof(HealthSub), nameof(Checked), nameof(DiskPercent), nameof(MemoryPercent))]
    private CheckResult? _check;
    public bool HasCheck => Check is not null;
    // The host the last check saw; before a check, the name of the server.
    public string Tape => (Check?.Profile?.Host is { Length: > 0 } host ? host : Server?.Kind == ServerKind.ThisComputer ? Environment.MachineName : Server?.Name ?? "").ToUpperInvariant();
    public string Where => Server is null ? "" : Server.IsRemote ? Server.Address : T["thisComputer"];
    public string ScoreText => Check?.Score.ToString() ?? "–";
    public string ScoreTone => Check is null ? "info" : Check.Score >= 85 ? "ok" : Check.Score >= 60 ? "warning" : "critical";
    public string Product => Check?.Installation is { } i ? $"Bagus ERP {i.Version} · {i.Kind} · {i.Provider}{(i.Demo ? " · demo" : "")}" : Check is null ? T["neverChecked"] : T["noInstall"];
    // Each reading is a value and a line under it, so that five fit side by side.
    public string CpuText => Check?.Profile is { } p ? (p.LoadIsPercent ? $"{p.Load:N0}%" : $"{p.Load:N1}") : "–";
    public string CpuSub => Check?.Profile is { } p ? $"{(p.LoadIsPercent ? "CPU" : "load")} · {p.Cpus} cores" : "";
    public string MemoryText => Check?.Profile is { } p ? $"{p.MemoryUsedPercent:N0}%" : "–";
    public string MemorySub => Check?.Profile is { } p ? $"of {Checks.Bytes(p.MemoryTotal)}" : "";
    public double MemoryPercent => Check?.Profile?.MemoryUsedPercent ?? 0;
    public string DiskText => Check?.Profile?.DataDisk is { } d ? $"{d.Percent:N0}%" : "–";
    public string DiskSub => Check?.Profile?.DataDisk is { } d ? $"{Checks.Bytes(d.Size - d.Used)} free on {d.Mount}" : "";
    public double DiskPercent => Check?.Profile?.DataDisk?.Percent ?? 0;
    public string ServiceText => Check?.Profile is { } p ? (p.ServiceState is "" ? "–" : p.ServiceState) : "–";
    public string ServiceSub => Check?.Installation?.ServiceName ?? Check?.Installation?.Kind.ToString() ?? "";
    public string HealthText => Check?.Profile is { HealthStatus: 200 } p ? $"{p.HealthMs:N0} ms" : Check?.Profile is { } q ? (q.HealthStatus == 0 ? "none" : q.HealthStatus.ToString()) : "–";
    public string HealthSub => Check?.Profile is { HealthStatus: 200 } ? "/health/ready" : Check is null ? "" : "no answer";
    public string Checked => Check is null ? "" : Check.At.ToLocalTime().ToString("dd MMM yyyy HH:mm");

    // Fix confirmation
    [ObservableProperty] private string? _fixId;
    [ObservableProperty] private string _fixPlan = "";
    [ObservableProperty] private string _fixTitle = "";
    [ObservableProperty] private bool _fixHighRisk;
    public bool Confirming => FixId is not null;
    partial void OnFixIdChanged(string? value) => OnPropertyChanged(nameof(Confirming));

    // Backup
    [ObservableProperty] private bool _encrypt = true;
    [ObservableProperty] private string _backupPassword = "";
    [ObservableProperty] private string _backupFolder = "";
    [ObservableProperty] private string _restoreFile = "";
    [ObservableProperty] private string _restorePassword = "";
    [ObservableProperty] private bool _restoreSettings;

    // Move
    [ObservableProperty] private Server? _target;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsExisting))] private int _databaseChoice;
    public bool IsExisting => DatabaseChoice == 2;
    public string[] DatabaseChoices => [T["dbSame"], T["dbPostgres"], T["dbExisting"]];
    public bool HasSteps => Steps.Count > 0;
    [ObservableProperty] private string _moveConnection = "";
    [ObservableProperty] private string _moveDomain = "";

    // Logs
    [ObservableProperty] private int _hours = 24;
    [ObservableProperty] private string _logSummary = "";

    // AI
    [ObservableProperty] private string _aiEndpoint = "";
    [ObservableProperty] private string _aiModel = "";
    [ObservableProperty] private string _aiKey = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasAnalysis))] private AiAnalysis? _analysis;
    public bool HasAnalysis => Analysis is not null;

    // Servers
    [ObservableProperty] private string _newName = "";
    [ObservableProperty] private string _newHost = "";
    [ObservableProperty] private int _newPort = 22;
    [ObservableProperty] private string _newUser = "";
    [ObservableProperty] private string _newPassword = "";
    [ObservableProperty] private string _newKey = "";
    [ObservableProperty] private string _newAppDir = "";

    /// <summary>Set by the window: file dialogs.</summary>
    public Func<string, string, Task<string?>>? SaveFile { get; set; }
    public Func<Task<string?>>? OpenFile { get; set; }

    public bool Indonesian
    {
        get => Texts.Language == "id";
        set
        {
            Texts.Language = value ? "id" : "en";
            T = Texts.Current();
            var choice = DatabaseChoice;
            OnPropertyChanged("");
            DatabaseChoice = choice;
            LoadServers(); // the name of this computer is in the language of the window
        }
    }

    private void LoadServers(long? select = null)
    {
        var keep = select ?? Server?.Id;
        _shown = select is null ? Server?.Id : null;
        _reloading = true;
        Servers.Clear();
        foreach (var s in _store.Servers()) Servers.Add(s.Kind == ServerKind.ThisComputer ? s with { Name = T["thisComputer"] } : s);
        _reloading = false;
        Server = Servers.FirstOrDefault(s => s.Id == keep) ?? Servers.FirstOrDefault();
    }

    private bool _reloading;
    private long? _shown;

    partial void OnServerChanged(Server? oldValue, Server? newValue)
    {
        if (_reloading) return;
        var value = newValue;
        var keep = Target?.Id;
        Targets.Clear();
        foreach (var s in Servers.Where(s => s.Id != value?.Id)) Targets.Add(s);
        Target = Targets.FirstOrDefault(t => t.Id == keep) ?? Targets.FirstOrDefault();
        // The same server, renamed for another language: keep what is shown.
        if (oldValue?.Id == newValue?.Id || _shown is { } shown && shown == newValue?.Id) { _shown = null; return; }
        _shown = null;
        Check = null; Analysis = null;
        Fill([]);
        LoadBackups(); LoadHistory();
        if (value is not null && _store.Runs(value.Id, 1, "check").FirstOrDefault() is { } last)
            Status = $"{T["overview"]}: {last.Status} · {last.At.ToLocalTime():dd MMM HH:mm}";
    }

    [RelayCommand] private void Go(string page) { Page = page; Error = null; }

    private async Task RunAsync(string what, Func<CancellationToken, Task> work)
    {
        if (Busy) return;
        (Busy, Error, Status) = (true, null, what);
        try { await work(CancellationToken.None); }
        catch (Exception e) when (e is ToolboxException or IOException or UnauthorizedAccessException or InvalidOperationException or System.Net.Http.HttpRequestException or System.ClientModel.ClientResultException)
        { Error = e.Message; }
        finally { Busy = false; }
    }

    private async Task<(ITarget Target, Installation? Installation)> OpenAsync(Server s, CancellationToken ct)
    {
        ITarget t;
        if (s.Kind == ServerKind.ThisComputer) t = new LocalTarget();
        else
        {
            var ssh = await SshTarget.ConnectAsync(s.Ssh, ct);
            if (s.Fingerprint.Length == 0) _store.Trust(s.Id, ssh.SeenFingerprint);
            t = ssh;
        }
        return (t, await Installation.FindAsync(t, s.AppDir, s.SettingsPath, ct));
    }

    private IProgress<string> Report => new Progress<string>(m => Status = m);

    [RelayCommand]
    private Task CheckNowAsync() => RunAsync("Checking", async ct =>
    {
        var s = Server!;
        var (t, i) = await OpenAsync(s, ct);
        await using var _ = t;
        var r = await Checks.RunAsync(t, s.Name, i, new CheckOptions(Hours, true, _store.Backups(s.Id).FirstOrDefault()?.At), Report, ct);
        Show(r);
        _store.AddRun(s.Id, "check", $"{r.Score}/100", $"{r.Findings.Count(f => f.Severity == Severity.Critical)} critical, {r.Findings.Count(f => f.Severity == Severity.Warning)} warnings", new { r.Findings });
        LoadHistory();
        Status = $"{r.Score}/100 · {r.Findings.Count} {T["findings"].ToLowerInvariant()}";
    });

    /// <summary>Shows a check on every page: score, findings, security and log.</summary>
    internal void Show(CheckResult r)
    {
        Check = r;
        Fill(r.Findings);
        ShowLogs(r.Logs);
    }

    private void Fill(IEnumerable<Finding> findings)
    {
        Findings.Clear(); SecurityFindings.Clear();
        foreach (var f in findings)
        {
            var view = new FindingView(f, f.FixId is { } id ? Fixes.Find(id)?.Title ?? id : "");
            Findings.Add(view);
            if (f.Area == Toolbox.Area.Security) SecurityFindings.Add(view);
        }
    }

    [RelayCommand]
    private Task PlanFixAsync(string id) => RunAsync("Preparing the fix", async ct =>
    {
        var (t, i) = await OpenAsync(Server!, ct);
        await using var _ = t;
        var plan = await Fixes.ApplyAsync(id, new FixContext(t, i, Server!.KeyFile is { Length: > 0 }), dryRun: true, ct);
        var fix = Fixes.Find(id)!;
        if (fix.NotPossible(new FixContext(t, i, Server!.KeyFile is { Length: > 0 })) is { } why) { Error = why; return; }
        (FixTitle, FixPlan, FixHighRisk, FixId) = (fix.Title, plan.Output, fix.Risk == Risk.High, id);
    });

    [RelayCommand] private void CancelFix() => FixId = null;

    [RelayCommand]
    private Task RunFixAsync() => RunAsync("Fixing", async ct =>
    {
        var id = FixId!;
        FixId = null;
        var (t, i) = await OpenAsync(Server!, ct);
        await using var _ = t;
        var done = await Fixes.ApplyAsync(id, new FixContext(t, i, Server!.KeyFile is { Length: > 0 }), dryRun: false, ct);
        _store.AddRun(Server!.Id, "fix", "done", id, done);
        LoadHistory();
        Status = $"{Fixes.Find(id)!.Title}: {done.Output.Split('\n').Last()}";
    });

    [RelayCommand]
    private Task BackupNowAsync() => RunAsync("Backing up", async ct =>
    {
        if (Encrypt && BackupPassword.Length < 8) throw new ToolboxException("Give a password of at least 8 characters, or turn encryption off.");
        var (t, i) = await OpenAsync(Server!, ct);
        await using var _ = t;
        var folder = BackupFolder.Length > 0 ? BackupFolder : Path.Combine(_store.Folder, "backups");
        var b = await Backups.CreateAsync(t, i ?? throw new ToolboxException(T["noInstall"]), folder, Encrypt ? BackupPassword : null, Report, ct);
        _store.AddBackup(Server!.Id, b);
        _store.AddRun(Server!.Id, "backup", "done", Path.GetFileName(b.Path), b.Manifest);
        LoadBackups(); LoadHistory();
        Status = $"{Path.GetFileName(b.Path)} · {Checks.Bytes(b.Size)}";
    });

    [RelayCommand]
    private async Task ChooseBackupAsync()
    {
        if (OpenFile is not null && await OpenFile() is { } f) RestoreFile = f;
    }

    [RelayCommand] private void UseBackup(BackupView b) => RestoreFile = b.Path0;

    [RelayCommand]
    private Task RestoreAsync() => RunAsync("Restoring", async ct =>
    {
        if (RestoreFile.Length == 0) throw new ToolboxException("Choose a backup first.");
        var (t, i) = await OpenAsync(Server!, ct);
        await using var _ = t;
        Steps.Clear();
        foreach (var s in await Backups.RestoreAsync(t, i ?? throw new ToolboxException(T["noInstall"]), RestoreFile, RestorePassword, RestoreSettings, Report, ct)) Steps.Add(new(s, "", true));
        _store.AddRun(Server!.Id, "restore", "done", Path.GetFileName(RestoreFile), Steps);
        LoadHistory();
        Status = "Restored";
    });

    [RelayCommand]
    private Task MoveAsync() => RunAsync("Moving", async ct =>
    {
        if (Target is null) throw new ToolboxException("Add the new server first.");
        var (source, from) = await OpenAsync(Server!, ct);
        await using var _ = source;
        var (target, _) = await OpenAsync(Target, ct);
        await using var __ = target;
        Steps.Clear();
        var options = new MoveOptions((TargetDatabase)DatabaseChoice, null, MoveConnection.Length > 0 ? MoveConnection : null, MoveDomain.Length > 0 ? MoveDomain : null, BackupPassword.Length >= 8 ? BackupPassword : null);
        foreach (var s in await Migration.MoveAsync(source, from ?? throw new ToolboxException(T["noInstall"]), target, options, Report, ct)) Steps.Add(new(s.Title, s.Detail, s.Ok));
        _store.AddRun(Target.Id, "move", Steps.All(s => s.Ok) ? "done" : "check", $"from {Server!.Name}", Steps);
        Status = Steps.All(s => s.Ok) ? "Moved" : "Moved; check the steps";
    });

    [RelayCommand]
    private Task CopyDataAsync() => RunAsync("Copying the data", async ct =>
    {
        if (Target is null) throw new ToolboxException("Add the other server first.");
        var (source, from) = await OpenAsync(Server!, ct);
        await using var _ = source;
        var (target, to) = await OpenAsync(Target, ct);
        await using var __ = target;
        Steps.Clear();
        foreach (var s in await Migration.CopyDataAsync(source, from ?? throw new ToolboxException(T["noInstall"]), target, to ?? throw new ToolboxException(T["noInstall"]), null, Report, ct)) Steps.Add(new(s.Title, s.Detail, s.Ok));
    });

    [RelayCommand]
    private Task ReadLogAsync() => RunAsync("Reading the log", async ct =>
    {
        var (t, i) = await OpenAsync(Server!, ct);
        await using var _ = t;
        var (app, auth) = await Logs.CollectAsync(t, i, Hours, ct);
        ShowLogs(Logs.Analyze(app, auth, Hours));
    });

    private void ShowLogs(LogReport? r)
    {
        Bars.Clear(); Groups.Clear(); Refused.Clear(); FailedSsh.Clear();
        if (r is null) return;
        LogSummary = $"{r.Lines:N0} lines · {r.Errors:N0} errors · {r.Warnings:N0} warnings · {r.Hours} h";
        var max = Math.Max(1, r.PerHour.Select(h => h.Count).DefaultIfEmpty().Max());
        foreach (var (hour, count) in r.PerHour.TakeLast(48)) Bars.Add(new(hour.ToLocalTime().ToString("HH"), count, 4 + 116.0 * count / max));
        foreach (var g in r.Groups.Take(30)) Groups.Add(g);
        foreach (var a in r.RefusedSignIns) Refused.Add(a);
        foreach (var a in r.FailedSsh) FailedSsh.Add(a);
    }

    [RelayCommand]
    private void SaveAi()
    {
        new AiSettings(AiEndpoint.Length > 0 ? AiEndpoint : null, AiModel, AiKey.Length > 0 ? AiKey : AiSettings.From(_store)?.ApiKey).Save(_store);
        AiKey = "";
        Status = "AI settings saved";
    }

    [RelayCommand]
    private Task AnalyzeAsync() => RunAsync("Asking the AI", async ct =>
    {
        if (Check is null) throw new ToolboxException("Check the server first; the AI reads that check.");
        var settings = AiSettings.From(_store) ?? throw new ToolboxException("Set the model first.");
        using var client = settings.Client();
        Analysis = await Analyst.AnalyzeAsync(client, settings.Model, Check, Texts.Language, ct);
        _store.AddRun(Server!.Id, "ai", Analysis.Urgency, Analysis.Summary.Length > 120 ? Analysis.Summary[..120] : Analysis.Summary, Analysis);
        LoadHistory();
    });

    [RelayCommand]
    private Task SaveReportAsync(string format) => RunAsync("Writing the report", async ct =>
    {
        if (Check is null) throw new ToolboxException("Check the server first; the report shows that check.");
        var pdf = format == "pdf";
        var name = $"bagus-report-{Server!.Name.Replace(' ', '-').ToLowerInvariant()}-{DateTime.Now:yyyyMMdd-HHmm}.{(pdf ? "pdf" : "docx")}";
        if (SaveFile is null || await SaveFile(name, pdf ? "pdf" : "docx") is not { } path) return;
        await File.WriteAllBytesAsync(path, Reports.Render(Reports.FromCheck(Check, Analysis), pdf ? ReportFormat.Pdf : ReportFormat.Word), ct);
        Status = $"Saved {Path.GetFileName(path)}";
    });

    [RelayCommand]
    private Task AddServerAsync() => RunAsync("Connecting", async ct =>
    {
        if (NewName.Trim().Length == 0 || NewHost.Trim().Length == 0 || NewUser.Trim().Length == 0) throw new ToolboxException("Give a name, an address and a user.");
        var s = new Server(0, NewName.Trim(), ServerKind.Ssh, NewHost.Trim(), NewPort, NewUser.Trim(), NewPassword.Length > 0 ? NewPassword : null, NewKey.Length > 0 ? NewKey : null, null, "", NewAppDir.Length > 0 ? NewAppDir : null);
        await using (var ssh = await SshTarget.ConnectAsync(s.Ssh, ct)) s = _store.Save(s with { Fingerprint = ssh.SeenFingerprint });
        (NewName, NewHost, NewUser, NewPassword, NewKey, NewAppDir) = ("", "", "", "", "", "");
        LoadServers(s.Id);
        Status = $"{s.Name} added";
    });

    [RelayCommand]
    private void RemoveServer(Server s)
    {
        if (s.Kind == ServerKind.ThisComputer) return;
        _store.Delete(s.Id);
        LoadServers();
    }

    private void LoadBackups()
    {
        BackupList.Clear();
        if (Server is null) return;
        foreach (var b in _store.Backups(Server.Id)) BackupList.Add(new(b));
    }

    private void LoadHistory()
    {
        History.Clear();
        if (Server is null) return;
        foreach (var r in _store.Runs(Server.Id, 40)) History.Add(new(r.At.ToLocalTime().ToString("dd MMM HH:mm"), r.Kind, r.Status, r.Summary));
    }

    public void Dispose() => _store.Dispose();
}
