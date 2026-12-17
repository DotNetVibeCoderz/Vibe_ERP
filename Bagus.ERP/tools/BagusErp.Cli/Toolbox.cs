using System.CommandLine;
using BagusErp.Toolbox;
using Spectre.Console;

namespace BagusErp.Cli;

/// <summary>
/// The maintenance commands of Bagus Toolbox on the command line: check, back up, restore, move, fix and report, for this computer or
/// a server over SSH. They need no running ERP and no API key.
/// </summary>
public static class ToolboxCommands
{
    private static readonly Option<string?> ServerOption = new("--server", "-s") { Description = "Name of a server added with 'bagus server add'. Default: this computer", Recursive = true };

    private static Command Local(Command parent, string name, string text, IEnumerable<Symbol> symbols, Func<ParseResult, CancellationToken, Task<int>> run)
    {
        var c = new Command(name, text);
        foreach (var s in symbols) { if (s is Argument a) c.Add(a); else c.Add((Option)s); }
        c.SetAction(async (p, ct) =>
        {
            try { return await run(p, ct); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return 130; }
            catch (Exception e) when (e is ToolboxException or IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                AnsiConsole.MarkupLineInterpolated($"[red bold]Error:[/] {e.Message}");
                return 1;
            }
        });
        parent.Add(c);
        return c;
    }

    /// <summary>Opens a server of the store: this computer, or SSH with its key pinned on the first connection.</summary>
    public static async Task<(Store Store, Server Server, ITarget Target, Installation? Installation)> OpenAsync(string? name, CancellationToken ct)
    {
        var store = new Store();
        var server = name is null ? store.Servers().First(s => s.Kind == ServerKind.ThisComputer) : store.Server(name);
        ITarget target;
        if (server.Kind == ServerKind.ThisComputer) target = new LocalTarget();
        else
        {
            var ssh = await AnsiConsole.Status().StartAsync($"Connecting to {server.Host}", _ => SshTarget.ConnectAsync(server.Ssh, ct));
            if (server.Fingerprint.Length == 0)
            {
                store.Trust(server.Id, ssh.SeenFingerprint);
                AnsiConsole.MarkupLineInterpolated($"[grey]First connection: the host key SHA256:{ssh.SeenFingerprint} is now trusted for {server.Name}.[/]");
            }
            target = ssh;
        }
        var installation = await Installation.FindAsync(target, server.AppDir, server.SettingsPath, ct);
        return (store, server, target, installation);
    }

    private static Installation Need(Installation? i) => i ?? throw new ToolboxException("No Bagus ERP was found there. Give its folder with 'bagus server add --app-dir'.");

    private static string Color(Severity s) => s switch { Severity.Critical => "red", Severity.Warning => "yellow", Severity.Info => "deepskyblue1", _ => "green" };

    private static string? Secret(string variable, string question, bool ask)
    {
        if (Environment.GetEnvironmentVariable(variable) is { Length: > 0 } v) return v;
        if (!ask || Console.IsInputRedirected) return null;
        var answer = AnsiConsole.Prompt(new TextPrompt<string>(question).Secret().AllowEmpty());
        return answer.Length == 0 ? null : answer;
    }

    public static void Add(RootCommand root)
    {
        root.Add(ServerOption);
        var server = new Command("server", "Servers that Bagus Toolbox looks after");
        root.Add(server);
        Local(server, "list", "Servers, with their last check", [], (_, _) =>
        {
            using var store = new Store();
            var t = new Table().Border(TableBorder.Rounded).AddColumns("Name", "Where", "Last check", "Score");
            foreach (var s in store.Servers())
            {
                var last = store.Runs(s.Id, 1, "check").FirstOrDefault();
                t.AddRow(Markup.Escape(s.Name), Markup.Escape(s.Kind == ServerKind.ThisComputer ? "this computer" : $"{s.User}@{s.Host}:{s.Port}"), last is null ? "[grey]never[/]" : last.At.ToLocalTime().ToString("dd MMM HH:mm"), last is null ? "" : Markup.Escape(last.Status));
            }
            AnsiConsole.Write(t);
            return Task.FromResult(0);
        });
        var name = new Argument<string>("name") { Description = "A short name, such as erp-jakarta" };
        var host = new Option<string>("--host") { Description = "Address of the server", Required = true };
        var user = new Option<string>("--user") { Description = "SSH user", Required = true };
        var port = new Option<int>("--port") { Description = "SSH port", DefaultValueFactory = _ => 22 };
        var key = new Option<string?>("--key") { Description = "Private key file. Its passphrase is read from BAGUS_SSH_PASSPHRASE" };
        var appDir = new Option<string?>("--app-dir") { Description = "Folder of Bagus ERP, when it was not installed with an install script" };
        var settings = new Option<string?>("--settings") { Description = "Its settings file (.env or .json), with --app-dir" };
        Local(server, "add", "Add a server reached over SSH. Without --key the password is read from BAGUS_SSH_PASSWORD or asked", [name, host, user, port, key, appDir, settings], async (p, ct) =>
        {
            using var store = new Store();
            var password = p.GetValue(key) is null ? Secret("BAGUS_SSH_PASSWORD", "SSH password:", true) : null;
            var s = new Server(0, p.GetValue(name)!, ServerKind.Ssh, p.GetValue(host)!, p.GetValue(port), p.GetValue(user)!, password, p.GetValue(key), Secret("BAGUS_SSH_PASSPHRASE", "Key passphrase (empty for none):", p.GetValue(key) is not null), "", p.GetValue(appDir), p.GetValue(settings));
            await using (var ssh = await AnsiConsole.Status().StartAsync($"Connecting to {s.Host}", _ => SshTarget.ConnectAsync(s.Ssh, ct)))
            {
                s = store.Save(s with { Fingerprint = ssh.SeenFingerprint });
                AnsiConsole.MarkupLineInterpolated($"[green]Added {s.Name}[/] ({ssh.Os}); host key SHA256:{ssh.SeenFingerprint} is trusted from now on.");
            }
            return 0;
        });
        Local(server, "remove", "Forget a server", [name], (p, _) => { using var store = new Store(); store.Delete(store.Server(p.GetValue(name)!).Id); AnsiConsole.MarkupLine("Removed."); return Task.FromResult(0); });

        var hours = new Option<int>("--hours") { Description = "Hours of log to read", DefaultValueFactory = _ => 24 };
        var offline = new Option<bool>("--offline") { Description = "Do not ask GitHub and Microsoft for newer versions, nor check the certificate" };
        var ai = new Option<bool>("--ai") { Description = "Also ask the AI model what it means (set it up with 'bagus ai')" };
        var report = new Option<string?>("--report") { Description = "Also write a report: a .pdf or .docx file" };
        var lang = new Option<string>("--language") { Description = "Language of the AI answer: id or en", DefaultValueFactory = _ => "id" };
        Local(root, "check", "Check a server: is it up, is there room, is it safe, what does the log say", [hours, offline, ai, report, lang], async (p, ct) =>
        {
            var (store, s, target, installation) = await OpenAsync(p.GetValue(ServerOption), ct);
            using var _ = store;
            await using var __ = target;
            var last = store.Backups(s.Id).FirstOrDefault()?.At;
            var r = await AnsiConsole.Status().Spinner(Spinner.Known.Dots).StartAsync("Checking", ctx => Checks.RunAsync(target, s.Name, installation, new CheckOptions(p.GetValue(hours), !p.GetValue(offline), last), new Progress<string>(m => ctx.Status(m)), ct));
            Show(r);
            AiAnalysis? analysis = null;
            if (p.GetValue(ai)) analysis = await AnalyzeAsync(store, r, p.GetValue(lang)!, ct);
            store.AddRun(s.Id, "check", $"{r.Score}/100", $"{r.Findings.Count(f => f.Severity == Severity.Critical)} critical, {r.Findings.Count(f => f.Severity == Severity.Warning)} warnings", new { r.Findings, analysis });
            if (p.GetValue(report) is { } file) Write(Reports.FromCheck(r, analysis), file);
            return r.Worst == Severity.Critical ? 2 : 0;
        });

        var output = new Option<string?>("--output", "-o") { Description = "Folder or file to write to" };
        var encrypt = new Option<bool>("--encrypt") { Description = "Encrypt with a password, read from BAGUS_BACKUP_PASSWORD or asked" };
        Local(root, "backup", "Back up the database, sign-in keys, files and settings", [output, encrypt], async (p, ct) =>
        {
            var (store, s, target, installation) = await OpenAsync(p.GetValue(ServerOption), ct);
            using var _ = store;
            await using var __ = target;
            var password = p.GetValue(encrypt) ? Secret("BAGUS_BACKUP_PASSWORD", "Password for the backup:", true) ?? throw new ToolboxException("Give a password to encrypt.") : null;
            var folder = p.GetValue(output) ?? Path.Combine(store.Folder, "backups");
            var b = await AnsiConsole.Status().StartAsync("Backing up", ctx => Backups.CreateAsync(target, Need(installation), folder, password, new Progress<string>(m => ctx.Status(m)), ct));
            store.AddBackup(s.Id, b);
            store.AddRun(s.Id, "backup", "done", Path.GetFileName(b.Path), b.Manifest);
            AnsiConsole.Write(new Panel(new Markup($"[bold]{Markup.Escape(b.Path)}[/]\n{Checks.Bytes(b.Size)} · {b.Manifest.Parts.Count} parts · {(b.Encrypted ? "encrypted" : "[yellow]not encrypted: it holds the database password[/]")}\nSHA-256 {b.Sha256}")).Header("Backup made").BorderColor(Spectre.Console.Color.Green));
            return 0;
        });

        var file = new Argument<string>("file") { Description = "Backup file (.zip or .bagusbackup)" };
        var withSettings = new Option<bool>("--with-settings") { Description = "Also take over the business settings of the backup" };
        var yes = new Option<bool>("--yes", "-y") { Description = "Do not ask for confirmation" };
        Local(root, "restore", "Put a backup back. The database and data of the server are replaced", [file, withSettings, yes], async (p, ct) =>
        {
            var (store, s, target, installation) = await OpenAsync(p.GetValue(ServerOption), ct);
            using var _ = store;
            await using var __ = target;
            if (!p.GetValue(yes) && !AnsiConsole.Confirm($"Replace the database and data of [bold]{Markup.Escape(s.Name)}[/] with this backup?", false)) return 1;
            var password = p.GetValue(file)!.EndsWith(".bagusbackup") ? Secret("BAGUS_BACKUP_PASSWORD", "Password of the backup:", true) : null;
            var steps = await AnsiConsole.Status().StartAsync("Restoring", ctx => Backups.RestoreAsync(target, Need(installation), p.GetValue(file)!, password, p.GetValue(withSettings), new Progress<string>(m => ctx.Status(m)), ct));
            foreach (var step in steps) AnsiConsole.MarkupLineInterpolated($"[green]✓[/] {step}");
            store.AddRun(s.Id, "restore", "done", Path.GetFileName(p.GetValue(file)!), steps);
            return 0;
        });

        var to = new Argument<string>("to") { Description = "Name of the new server" };
        var db = new Option<string>("--database") { Description = "same (keep the kind), postgres (install PostgreSQL there) or existing (with --connection)", DefaultValueFactory = _ => "same" };
        var connection = new Option<string?>("--connection") { Description = "Connection string of the database on the new server" };
        var provider = new Option<string?>("--provider") { Description = "PostgreSql or SqlServer, with --connection" };
        var domain = new Option<string?>("--domain") { Description = "Public name of the new server; Linux gets HTTPS with Caddy" };
        Local(root, "move", "Move Bagus ERP to a new server: install the same version there and bring all data and settings", [to, db, connection, provider, domain, yes], async (p, ct) =>
        {
            var (store, s, source, from) = await OpenAsync(p.GetValue(ServerOption), ct);
            using var _ = store;
            await using var __ = source;
            var (___, t, target, ____) = await OpenAsync(p.GetValue(to), ct);
            await using var _____ = target;
            var choice = p.GetValue(db) switch { "postgres" => TargetDatabase.NewPostgreSql, "existing" => TargetDatabase.Existing, _ => TargetDatabase.SameKind };
            if (!p.GetValue(yes) && !AnsiConsole.Confirm($"Install Bagus ERP {Need(from).Version} on [bold]{Markup.Escape(t.Name)}[/] and copy everything from [bold]{Markup.Escape(s.Name)}[/]?", false)) return 1;
            var password = Secret("BAGUS_BACKUP_PASSWORD", "Password to encrypt the backup on the way (empty for none):", true);
            var steps = await AnsiConsole.Status().StartAsync("Moving", ctx => Migration.MoveAsync(source, from!, target, new MoveOptions(choice, p.GetValue(provider), p.GetValue(connection), p.GetValue(domain), password), new Progress<string>(m => ctx.Status(m)), ct));
            Steps(steps);
            store.AddRun(t.Id, "move", steps.All(x => x.Ok) ? "done" : "check", $"from {s.Name}", steps);
            return steps.All(x => x.Ok) ? 0 : 2;
        });
        Local(root, "copy-data", "Copy the data of one server over another that runs Bagus ERP (a standby or a test copy)", [to, yes], async (p, ct) =>
        {
            var (store, s, source, from) = await OpenAsync(p.GetValue(ServerOption), ct);
            using var _ = store;
            await using var __ = source;
            var (___, t, target, into) = await OpenAsync(p.GetValue(to), ct);
            await using var ____ = target;
            if (!p.GetValue(yes) && !AnsiConsole.Confirm($"Replace the data of [bold]{Markup.Escape(t.Name)}[/] with the data of [bold]{Markup.Escape(s.Name)}[/]?", false)) return 1;
            var steps = await AnsiConsole.Status().StartAsync("Copying", ctx => Migration.CopyDataAsync(source, Need(from), target, Need(into), null, new Progress<string>(m => ctx.Status(m)), ct));
            Steps(steps);
            return steps.All(x => x.Ok) ? 0 : 2;
        });

        Local(root, "logs", "Summary of the log: the most frequent problems, bursts and refused sign-ins", [hours], async (p, ct) =>
        {
            var (store, _, target, installation) = await OpenAsync(p.GetValue(ServerOption), ct);
            using var __ = store;
            await using var ___ = target;
            var (app, auth) = await AnsiConsole.Status().StartAsync("Reading the log", _ => Logs.CollectAsync(target, installation, p.GetValue(hours), ct));
            ShowLogs(Logs.Analyze(app, auth, p.GetValue(hours)));
            return 0;
        });

        var fixId = new Argument<string?>("fix") { Description = "Id of the fix. Without it, the fixes are listed", Arity = ArgumentArity.ZeroOrOne };
        var dry = new Option<bool>("--dry-run") { Description = "Only show what would be done" };
        Local(root, "fix", "Run one of the known fixes", [fixId, dry, yes], async (p, ct) =>
        {
            if (p.GetValue(fixId) is not { } id)
            {
                var t = new Table().Border(TableBorder.Rounded).AddColumns("Fix", "What it does", "Risk");
                foreach (var f in Fixes.All) t.AddRow($"[bold]{f.Id}[/]", Markup.Escape(f.Explain), f.Risk switch { Risk.High => "[red]high[/]", Risk.Medium => "[yellow]medium[/]", _ => "[green]low[/]" });
                AnsiConsole.Write(t);
                return 0;
            }
            var (store, s, target, installation) = await OpenAsync(p.GetValue(ServerOption), ct);
            using var _ = store;
            await using var __ = target;
            var context = new FixContext(target, installation, s.KeyFile is { Length: > 0 });
            var plan = await Fixes.ApplyAsync(id, context, dryRun: true, ct);
            AnsiConsole.Write(new Panel(Markup.Escape(plan.Output)).Header(Fixes.Find(id)!.Title).BorderColor(Spectre.Console.Color.Orange3));
            if (p.GetValue(dry) || plan.Output.StartsWith("No Bagus") || Fixes.Find(id)!.NotPossible(context) is not null) return 0;
            var risk = Fixes.Find(id)!.Risk;
            if (!p.GetValue(yes) || risk == Risk.High) if (!AnsiConsole.Confirm(risk == Risk.High ? "[red]This fix has a high risk.[/] Run it?" : "Run it?", false)) return 1;
            var done = await AnsiConsole.Status().StartAsync("Fixing", _ => Fixes.ApplyAsync(id, context, dryRun: false, ct));
            AnsiConsole.MarkupLineInterpolated($"[green]✓[/] {done.Output}");
            store.AddRun(s.Id, "fix", "done", id, done);
            return 0;
        });

        var endpoint = new Option<string?>("--endpoint") { Description = "OpenAI-compatible address; empty for OpenAI itself" };
        var model = new Option<string>("--model") { Description = "Model name", Required = true };
        Local(root, "ai", "Set up the AI model for analyses. The key is read from BAGUS_AI_KEY or asked, and stored encrypted", [endpoint, model], (p, _) =>
        {
            using var store = new Store();
            new AiSettings(p.GetValue(endpoint), p.GetValue(model)!, Secret("BAGUS_AI_KEY", "API key (empty for a local model):", true)).Save(store);
            AnsiConsole.MarkupLine("[green]Saved.[/] Use 'bagus check --ai'.");
            return Task.FromResult(0);
        });
    }

    private static async Task<AiAnalysis?> AnalyzeAsync(Store store, CheckResult r, string language, CancellationToken ct)
    {
        if (AiSettings.From(store) is not { } settings) { AnsiConsole.MarkupLine("[yellow]No AI model is set up; run 'bagus ai --model ...' first.[/]"); return null; }
        using var client = settings.Client();
        var a = await AnsiConsole.Status().StartAsync($"Asking {settings.Model}", _ => Analyst.AnalyzeAsync(client, settings.Model, r, language, ct));
        var body = new Rows([
            new Markup($"[bold]{Markup.Escape(a.Summary)}[/]"),
            .. a.Causes.Select(c => new Markup($"[grey]cause ({Markup.Escape(c.Confidence)}):[/] {Markup.Escape(c.Title)} — {Markup.Escape(c.Evidence)}")),
            .. a.Actions.Select((x, k) => new Markup($"[orange3]{k + 1}.[/] {Markup.Escape(x.Title)}: {Markup.Escape(x.Detail)}{(x.FixId is { } f ? $" [black on orange3] bagus fix {f} [/]" : "")}"))]);
        AnsiConsole.Write(new Panel(body).Header($"AI · {a.Urgency}").BorderColor(Spectre.Console.Color.Orange3));
        return a;
    }

    private static void Show(CheckResult r)
    {
        var color = r.Score >= 85 ? "green" : r.Score >= 60 ? "yellow" : "red";
        var head = new Grid().AddColumn().AddColumn();
        head.AddRow(new Markup($"[bold {color}]{r.Score}[/][grey]/100[/]"), new Markup($"[bold]{Markup.Escape(r.Server)}[/]  {Markup.Escape(r.Installation is { } i ? $"Bagus ERP {i.Version} · {i.Kind} · {i.Provider}" : "no Bagus ERP found")}\n[grey]{Markup.Escape(r.Profile?.Os ?? "")}[/]"));
        AnsiConsole.Write(new Panel(head).BorderColor(Spectre.Console.Color.Grey));
        if (r.Profile is { } p)
        {
            var chart = new BreakdownChart().Width(60);
            var used = p.DataDisk is { } d ? d.Percent : 0;
            chart.AddItem("disk used", Math.Round(used), used >= 90 ? Spectre.Console.Color.Red : used >= 80 ? Spectre.Console.Color.Yellow : Spectre.Console.Color.Orange3).AddItem("free", Math.Round(100 - used), Spectre.Console.Color.Grey23);
            AnsiConsole.Write(new Columns(new Markup($"[grey]CPU[/] {p.Cpus} · {p.LoadText}"), new Markup($"[grey]Memory[/] {p.MemoryUsedPercent:N0}% of {Checks.Bytes(p.MemoryTotal)}"),
                new Markup($"[grey]Service[/] {Markup.Escape(p.ServiceState)}"), new Markup($"[grey]Health[/] {p.HealthStatus} · {p.HealthMs:N0} ms")));
            AnsiConsole.Write(chart);
        }
        var t = new Table().Border(TableBorder.Rounded).AddColumns("", "Finding", "Fix");
        foreach (var f in r.Findings) t.AddRow($"[{Color(f.Severity)}]●[/]", $"[bold]{Markup.Escape(f.Title)}[/]\n[grey]{Markup.Escape(f.Detail)}[/]", f.FixId is { } id ? $"[orange3]bagus fix {id}[/]" : "");
        if (r.Findings.Count == 0) AnsiConsole.MarkupLine("[green]Nothing to report.[/]"); else AnsiConsole.Write(t);
    }

    private static void ShowLogs(LogReport r)
    {
        AnsiConsole.MarkupLineInterpolated($"[bold]{r.Lines:N0}[/] lines · [red]{r.Errors:N0} errors[/] · [yellow]{r.Warnings:N0} warnings[/] in {r.Hours} hours");
        if (r.PerHour.Count > 0)
        {
            var chart = new BarChart().Width(70).Label("[grey]warnings and errors per hour (UTC)[/]");
            foreach (var (hour, count) in r.PerHour.TakeLast(24)) chart.AddItem(hour.ToString("dd HH"), count, Spectre.Console.Color.Orange3);
            AnsiConsole.Write(chart);
        }
        var t = new Table().Border(TableBorder.Rounded).AddColumns("Level", "Times", "Message");
        foreach (var g in r.Groups.Take(15)) t.AddRow(g.Level == "WRN" ? "[yellow]WRN[/]" : "[red]" + g.Level + "[/]", g.Count.ToString(), Markup.Escape(g.Example.Length > 160 ? g.Example[..160] + "…" : g.Example));
        AnsiConsole.Write(t);
        foreach (var a in r.RefusedSignIns.Take(5)) AnsiConsole.MarkupLineInterpolated($"[yellow]refused sign-ins[/] {a.Count} from {a.Address}");
        foreach (var a in r.FailedSsh.Take(5)) AnsiConsole.MarkupLineInterpolated($"[yellow]failed SSH[/] {a.Count} from {a.Address}");
    }

    private static void Steps(List<Step> steps)
    {
        foreach (var s in steps) AnsiConsole.MarkupLineInterpolated($"{(s.Ok ? "[green]✓[/]" : "[red]✗[/]")} [bold]{s.Title}[/] [grey]{s.Detail}[/]");
    }

    private static void Write(ReportDocument d, string file)
    {
        File.WriteAllBytes(file, Reports.Render(d, file.EndsWith(".docx", StringComparison.OrdinalIgnoreCase) ? ReportFormat.Word : ReportFormat.Pdf));
        AnsiConsole.MarkupLineInterpolated($"Report written to [bold]{file}[/]");
    }
}
