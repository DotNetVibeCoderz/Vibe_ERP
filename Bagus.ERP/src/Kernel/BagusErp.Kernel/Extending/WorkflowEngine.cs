using System.Globalization;
using System.Net.Mail;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using BagusErp.Abstractions;
using BagusErp.Kernel.Api;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Documents;
using BagusErp.Kernel.Email;
using BagusErp.Kernel.Localization;
using BagusErp.Kernel.Metadata;
using BagusErp.Kernel.Platform;
using BagusErp.Kernel.Reporting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace BagusErp.Kernel.Extending;

/// <summary>Where a run is. Saved with the run, so it can wait for days and survives a restart.</summary>
public sealed class WorkflowState
{
    public enum Phase { Ready, Waiting, Outside, Joined }

    public sealed class Token
    {
        public int Id { get; set; }
        public string Node { get; set; } = "";
        public Phase Phase { get; set; }
        /// <summary>Loop it belongs to.</summary>
        public int? Frame { get; set; }
        /// <summary>What it waits for: a <see cref="WorkflowWait"/> or another run.</summary>
        public Guid? Wait { get; set; }
        public int Attempt { get; set; }
        /// <summary>Set when the step has been answered: the way out and the result.</summary>
        public string? Port { get; set; }
        public JsonObject? Output { get; set; }
        /// <summary>Filled-in values of a call that happens between two transactions.</summary>
        public JsonObject? Input { get; set; }
        public string? Target { get; set; }
    }

    public sealed class Frame { public int Id { get; set; } public string Node { get; set; } = ""; public JsonArray Items { get; set; } = []; public int Index { get; set; } = -1; public int? Parent { get; set; } }

    public JsonObject Vars { get; set; } = [];
    public List<Token> Tokens { get; set; } = [];
    public List<Frame> Frames { get; set; } = [];
    public int Ids { get; set; }
    public int Steps { get; set; }
    public bool Started { get; set; }
    public bool Ran { get; set; }
    public string? Condition { get; set; }
    public string? Type { get; set; }
    public Guid? Record { get; set; }
    public JsonObject? Result { get; set; }

    /// <summary>Wakes the branch that waits for this signal.</summary>
    public void Receive(WorkflowSignal? signal)
    {
        if (signal?.WaitId is { } wait && Tokens.FirstOrDefault(t => t.Wait == wait) is { } t) (t.Phase, t.Wait, t.Port, t.Output) = (Phase.Ready, null, signal.Port, signal.Output);
    }
}

/// <summary>
/// Carries out a design. Steps run in a transaction up to the next wait or outside call, and the state is saved with their results: either
/// all of them count or none. Outside calls (HTTP, email, external functions) happen between two transactions, so a failing step never
/// repeats them, and a crash right after a call can repeat that one call with the same idempotency key.
/// </summary>
public sealed partial class WorkflowEngine(ErpDbContext db, ErpContext ctx, TypeRegistry types, EntityService entities, DocumentService documents, DynamicEntityService dynamic, FunctionService functions,
    CollaborationService collaboration, ConnectionClient connections, ReportRunner reports, Exporter exporter, IEnumerable<IEmailSender> senders, IConfiguration config, Localizer l, PrintService printing)
{
    public const int MaxSteps = 5000, MaxItems = 500, MaxState = 4_000_000;
    [GeneratedRegex(@"\{(\w+)\}")] private static partial Regex Placeholder();

    private sealed class DryRunException : Exception;

    private WorkflowDesign _d = null!;
    private WorkflowState _s = null!;
    private WorkflowRun _run = null!;
    private List<StepLog> _log = [];
    private Dictionary<string, HashSet<string>> _reach = [];
    private ErpTypeDescriptor? _type;
    private bool _dry;
    private JsonObject? _answers;

    /// <summary>The step that stopped the run.</summary>
    public StepLog? Failure => _log.LastOrDefault() is { Failed: true } last ? last : null;

    /// <summary>Approving stays with people: a workflow may not approve or reject.</summary>
    public static DocumentAction Action(string? text) =>
        Enum.TryParse<DocumentAction>(text, true, out var a) && a is DocumentAction.Submit or DocumentAction.Post or DocumentAction.Cancel ? a
        : throw new ValidationException("A workflow can submit, post or cancel a document. Approving needs a person.");

    public static WorkflowState NewState(string? condition, string? type, Guid? record, JsonObject payload) => new() { Condition = string.IsNullOrWhiteSpace(condition) ? null : condition, Type = type, Record = record, Vars = payload.DeepClone().AsObject() };

    // ---- running

    /// <summary>Continues the run as far as it can go. A new run is saved together with its first steps.</summary>
    public async Task<WorkflowResult> RunAsync(WorkflowRun run, bool isNew, WorkflowSignal? signal, CancellationToken ct)
    {
        (_run, _d, _dry) = (run, WorkflowDesign.Parse(run.Design), false);
        (_s, _log) = (JsonSerializer.Deserialize<WorkflowState>(run.State, RecordBinder.Json)!, JsonSerializer.Deserialize<List<StepLog>>(run.Log, RecordBinder.Json)!);
        _reach = _d.Reach();
        while (true)
        {
            await db.InTransactionAsync(async () =>
            {
                await BeginAsync(ct);
                _s.Receive(signal);
                await AdvanceAsync(ct);
                await SaveAsync(isNew, ct);
            }, ct);
            (isNew, signal) = (false, null);
            var calls = _s.Tokens.Where(t => t.Phase == WorkflowState.Phase.Outside).ToList();
            if (calls.Count == 0) return new(_s.Ran, _log, run.Id, run.Status);
            foreach (var t in calls)
            {
                await CallAsync(t, ct);
                await db.InTransactionAsync(() => SaveAsync(false, ct), ct); // a later step that fails does not repeat this call
            }
        }
    }

    /// <summary>Carries out all steps and rolls everything back. Outside calls are not made, people are not asked and waiting takes no time.</summary>
    public async Task<WorkflowResult> TryAsync(WorkflowDesign design, WorkflowState state, string trigger, JsonObject? answers, CancellationToken ct)
    {
        (_run, _d, _s, _dry, _answers, _log) = (new WorkflowRun { CompanyId = ctx.CompanyId, TriggerType = trigger, UserId = ctx.UserId }, design, state, true, answers, []);
        _reach = _d.Reach();
        string? error = null;
        try { await db.InTransactionAsync(async () => { await BeginAsync(ct); await AdvanceAsync(ct); await db.SaveChangesAsync(ct); throw new DryRunException(); }, ct); }
        catch (DryRunException) { }
        catch (ErpException e) when (_log.Count > 0) { error = e.Message; }
        return new(_s.Ran, _log, null, error is null ? WorkflowRunStatus.Done : WorkflowRunStatus.Failed, error);
    }

    private async Task BeginAsync(CancellationToken ct)
    {
        _type = _s.Type is { } key ? types.Find(key) : null;
        if (_type is not null && _s.Record is { } id)
            try { Put(await Plain(entities.GetAsync(_type.Key, id, ct))); } // fresh values: days may have gone by
            catch (NotFoundException) when (_s.Started || _run.TriggerType.EndsWith(".deleted", StringComparison.OrdinalIgnoreCase)) { }
        if (_s.Started) return;
        _s.Started = true;
        if (_s.Condition is { } c && !Expressions.EvaluateBool(c, Vars())) return;
        _s.Ran = true;
        foreach (var x in _d.From(WorkflowDesign.Start, WorkflowDesign.Next)) _s.Tokens.Add(new() { Id = ++_s.Ids, Node = x.To });
    }

    private async Task SaveAsync(bool isNew, CancellationToken ct)
    {
        if (_s.Tokens.Count == 0) await EndAsync(_s.Ran ? WorkflowRunStatus.Done : WorkflowRunStatus.Skipped, null, ct);
        else _run.Status = _s.Tokens.Any(t => t.Phase is WorkflowState.Phase.Outside or WorkflowState.Phase.Ready) ? WorkflowRunStatus.Running : WorkflowRunStatus.Waiting;
        _run.BusyUntil = _run.Status == WorkflowRunStatus.Running ? DateTime.UtcNow.AddMinutes(5) : null;
        (_run.State, _run.Log, _run.Error) = (JsonSerializer.Serialize(_s, RecordBinder.Json), JsonSerializer.Serialize(_log, RecordBinder.Json), null);
        if (_run.State.Length > MaxState) throw new BusinessRuleException("The workflow holds too much data. Use a narrower filter.");
        var stamp = _run.Stamp++;
        if (isNew) db.Add(_run);
        else if (await db.Set<WorkflowRun>().Where(r => r.Id == _run.Id && r.Stamp == stamp).ExecuteUpdateAsync(u => u.SetProperty(r => r.Stamp, _run.Stamp).SetProperty(r => r.Status, _run.Status).SetProperty(r => r.BusyUntil, _run.BusyUntil)
            .SetProperty(r => r.State, _run.State).SetProperty(r => r.Log, _run.Log).SetProperty(r => r.Error, (string?)null).SetProperty(r => r.FinishedAt, _run.FinishedAt), ct) == 0)
            throw new WorkflowBusyException(); // another worker continued the same run; the outbox tries again
        await db.SaveChangesAsync(ct);
        if (isNew) db.Entry(_run).State = EntityState.Detached;
    }

    private async Task EndAsync(WorkflowRunStatus status, string? error, CancellationToken ct)
    {
        (_run.Status, _run.FinishedAt) = (status, DateTime.UtcNow);
        await WorkflowSignals.CloseAsync(db, _run.Id, ct);
        WorkflowSignals.TellParent(db, _run, error is null ? _s.Result ?? [] : null, error);
    }

    private async Task AdvanceAsync(CancellationToken ct)
    {
        while (true)
        {
            if (_s.Tokens.FirstOrDefault(t => t.Phase == WorkflowState.Phase.Ready) is not { } t) { if (Join()) continue; return; }
            if (++_s.Steps > MaxSteps) throw new BusinessRuleException("The workflow took too many steps. Check for a loop without an end.");
            await StepAsync(t, ct);
        }
    }

    // ---- moving on

    private void Follow(WorkflowState.Token t, string port)
    {
        var links = _d.From(t.Node, port).ToArray();
        if (links.Length == 0) { _s.Tokens.Remove(t); if (t.Frame is { } f) NextItem(f); return; }
        for (var i = links.Length - 1; i > 0; i--) _s.Tokens.Insert(_s.Tokens.IndexOf(t) + 1, new() { Id = ++_s.Ids, Node = links[i].To, Frame = t.Frame });
        (t.Node, t.Phase, t.Wait, t.Attempt, t.Port, t.Output, t.Input, t.Target) = (links[0].To, WorkflowState.Phase.Ready, null, 0, null, null, null, null);
    }

    /// <summary>When every branch of a loop has ended: the next item, or the way on.</summary>
    private void NextItem(int id)
    {
        if (_s.Tokens.Any(t => t.Frame == id) || _s.Frames.Any(f => f.Parent == id)) return;
        var f = _s.Frames.First(x => x.Id == id);
        var t = new WorkflowState.Token { Id = ++_s.Ids, Node = f.Node };
        _s.Tokens.Add(t);
        if (++f.Index < f.Items.Count)
        {
            t.Frame = id;
            var prefix = (_d.Find(f.Node)!.Name is { Length: > 0 } n ? n : "item") + "_";
            foreach (var old in _s.Vars.Select(v => v.Key).Where(k => k.StartsWith(prefix, StringComparison.Ordinal)).ToList()) _s.Vars.Remove(old);
            if (f.Items[f.Index] is JsonObject o) Put(o, prefix); else _s.Vars[prefix + "value"] = f.Items[f.Index]?.DeepClone();
            _s.Vars[prefix + "number"] = f.Index + 1;
            Follow(t, "each");
            return;
        }
        _s.Frames.Remove(f);
        t.Frame = f.Parent;
        Follow(t, "done");
    }

    /// <summary>A join goes on when nothing that is still under way can reach it any more, so branches that were not taken do not hold it up.</summary>
    private bool Join()
    {
        foreach (var g in _s.Tokens.Where(t => t.Phase == WorkflowState.Phase.Joined).GroupBy(t => (t.Node, t.Frame)).ToList())
        {
            if (_s.Tokens.Except(g).Any(t => Place(t, g.Key.Frame) is { } at && (at == g.Key.Node || _reach[at].Contains(g.Key.Node)))) continue;
            var arrived = g.ToList();
            foreach (var extra in arrived.Skip(1)) _s.Tokens.Remove(extra);
            Follow(arrived[0], WorkflowDesign.Next);
            return true;
        }
        return false;
    }

    /// <summary>Node at which a token stands, seen from the given loop; null when it is not inside that loop.</summary>
    private string? Place(WorkflowState.Token t, int? frame)
    {
        var (node, at) = (t.Node, t.Frame);
        while (at != frame) { if (at is null) return null; var f = _s.Frames.First(x => x.Id == at); (node, at) = (f.Node, f.Parent); }
        return node;
    }

    // ---- one step

    private async Task StepAsync(WorkflowState.Token t, CancellationToken ct)
    {
        var n = _d.Find(t.Node)!;
        if (t.Port is { } answered)
        {
            if (answered == WorkflowDesign.Error) Fail(t, n, new BusinessRuleException(t.Output?["error"]?.ToString() ?? "failed"));
            else Finish(t, n, answered, Summary(n, answered, t.Output), t.Output);
            return;
        }
        var guarded = WorkflowDesign.CanFail(n.Kind) && _d.From(n.Id, WorkflowDesign.Error).Any();
        try
        {
            if (!guarded) { await CarryOutAsync(t, n, ct); return; }
            await db.SaveChangesAsync(ct); // a failing step clears what is not saved yet
            await db.InTransactionAsync(async () => { await CarryOutAsync(t, n, ct); await db.SaveChangesAsync(ct); }, ct);
        }
        catch (ErpException e) when (guarded) { Fail(t, n, e); }
        catch (ErpException e) { Write(n, e.Message, null, null, true); throw; }
    }

    private void Fail(WorkflowState.Token t, WorkflowNode n, ErpException e)
    {
        Write(n, e.Message, t.Input, null, true);
        if (!_d.From(n.Id, WorkflowDesign.Error).Any()) throw e;
        _s.Vars["error"] = e.Message;
        Follow(t, WorkflowDesign.Error);
    }

    private void Finish(WorkflowState.Token t, WorkflowNode n, string port, string result, JsonObject? output, JsonObject? input = null)
    {
        output = Plain(output);
        if (output is not null)
        {
            if (n.Kind == WorkflowStepKind.Set || n.Kind is WorkflowStepKind.Update or WorkflowStepKind.Act && n.Target.Length == 0) Put(output);
            if (n.Name is { Length: > 0 } name && n.Kind != WorkflowStepKind.Set) Put(output, name + "_");
        }
        Write(n, result, input ?? t.Input, output, false, port);
        Follow(t, port);
    }

    private void Write(WorkflowNode n, string result, JsonObject? input, JsonObject? output, bool failed, string? port = null)
    {
        if (_log.Count >= 1000) return;
        var detailed = _log.Count < 200;
        _log.Add(new(n.Label, Short(result), n.Id, port, detailed ? Cut(input) : null, detailed ? Cut(output) : null, DateTime.UtcNow, failed));
    }

    private static JsonNode? Cut(JsonObject? o) => o is null || o.ToJsonString() is not { Length: > 3000 } s ? o?.DeepClone() : JsonValue.Create(s[..3000] + "…");

    private async Task CarryOutAsync(WorkflowState.Token t, WorkflowNode n, CancellationToken ct)
    {
        var vars = Vars();
        if (!string.IsNullOrWhiteSpace(n.When) && WorkflowDesign.Ports(n).Contains(WorkflowDesign.Next) && !Expressions.EvaluateBool(n.When, vars)) { Write(n, "skipped", null, null, false, WorkflowDesign.Next); Follow(t, WorkflowDesign.Next); return; }
        switch (n.Kind)
        {
            case WorkflowStepKind.If:
                var yes = Expressions.EvaluateBool(n.Input!["condition"]!.ToString(), vars);
                Finish(t, n, yes ? "yes" : "no", yes ? "yes" : "no", null); return;
            case WorkflowStepKind.Switch:
                var value = Fill(n.Input!["value"], vars)?.ToString() ?? "";
                var hit = WorkflowDesign.Texts(n.Input["cases"]).FirstOrDefault(c => c.Equals(value, StringComparison.OrdinalIgnoreCase)) ?? WorkflowDesign.Other;
                Finish(t, n, hit, hit == WorkflowDesign.Other ? $"{value}: {hit}" : hit, null); return;
            case WorkflowStepKind.Parallel: Finish(t, n, WorkflowDesign.Next, "started", null); return;
            case WorkflowStepKind.Join: t.Phase = WorkflowState.Phase.Joined; return;
            case WorkflowStepKind.ForEach:
                var items = Items(n.Target);
                Write(n, $"{items.Count} items", null, null, false);
                _s.Frames.Add(new() { Id = ++_s.Ids, Node = n.Id, Items = items, Parent = t.Frame });
                var frame = _s.Ids;
                _s.Tokens.Remove(t);
                NextItem(frame); return;
            case WorkflowStepKind.Stop:
                var result = (JsonObject?)Fill(n.Input, vars);
                Write(n, "stopped", null, result, false);
                _s.Result = result;
                _s.Tokens.Clear(); _s.Frames.Clear(); return;
            case WorkflowStepKind.Wait: Wait(t, n, vars); return;
            case WorkflowStepKind.Task: await AskAsync(t, n, vars, ct); return;
            case WorkflowStepKind.Workflow: await CallWorkflowAsync(t, n, vars, ct); return;
        }
        var input = (JsonObject?)Fill(n.Input, vars) ?? [];
        // A value in an address is one part of it: "7?all=true" or "../x" must not change where the call goes.
        if (n.Kind == WorkflowStepKind.Http && n.Input?["path"]?.ToString() is { } path && !path.StartsWith('=')) input["path"] = Fill(JsonValue.Create(path), vars.ToDictionary(v => v.Key, v => (object?)Uri.EscapeDataString(Convert.ToString(v.Value, CultureInfo.InvariantCulture) ?? "")));
        var target = Fill(JsonValue.Create(n.Target), vars)?.ToString() ?? "";
        var outside = n.Kind is WorkflowStepKind.Http or WorkflowStepKind.Email || n.Kind == WorkflowStepKind.Function && functions.Find(target) is { External: true };
        if (outside && !_dry) { (t.Phase, t.Input, t.Target) = (WorkflowState.Phase.Outside, input, target); return; }
        if (outside || _dry && n.Kind == WorkflowStepKind.Function && functions.Find(target) is { ReadOnly: false })
        {
            if (n.Kind == WorkflowStepKind.Email) await MailAsync(target, input, false, ct);
            Finish(t, n, WorkflowDesign.Next, n.Kind switch { WorkflowStepKind.Email => "would be sent to " + target, WorkflowStepKind.Http => $"would call {target} {input["method"] ?? "GET"} {input["path"]}", _ => "would be called with " + input.ToJsonString() }, n.Sample, input); return;
        }
        var (text, output) = await ActAsync(n, target, input, ct);
        Finish(t, n, WorkflowDesign.Next, text, output, input);
    }

    private JsonArray Items(string name)
    {
        var node = _s.Vars[name.Trim('{', '}')] ?? throw new ValidationException($"There is no list '{name}'.");
        if (node is JsonValue v && v.GetValueKind() == JsonValueKind.String && v.ToString() is ['[', ..] text) node = JsonNode.Parse(text)!;
        var a = node as JsonArray ?? throw new ValidationException($"'{name}' is not a list.");
        return a.Count <= MaxItems ? a.DeepClone().AsArray() : throw new BusinessRuleException($"A loop can handle at most {MaxItems} items.");
    }

    private void Wait(WorkflowState.Token t, WorkflowNode n, IReadOnlyDictionary<string, object?> vars)
    {
        var input = (JsonObject?)Fill(n.Input, vars) ?? [];
        var e = input["event"]?.ToString() is { Length: > 0 } x ? x : null;
        DateTime? due = null;
        if (input["until"]?.ToString() is { Length: > 0 } until)
            due = DateTime.TryParse(until, CultureInfo.InvariantCulture, DateTimeStyles.None, out var local) ? ErpClock.ToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), ctx.TimeZone) : throw new ValidationException($"'{until}' is not a date.");
        else if (input["for"]?.ToString() is { Length: > 0 } span) due = DateTime.UtcNow + WorkflowDesign.Duration(span);
        if (_dry) { Finish(t, n, WorkflowDesign.Next, e is null ? $"would wait until {due:yyyy-MM-dd HH:mm} UTC" : "would wait for " + e, n.Sample); return; }
        string? field = null, match = null;
        if (e is not null && input["match"]?.ToString() is { Length: > 0 } m) { var p = m.Split('=', 2, StringSplitOptions.TrimEntries); (field, match) = p.Length == 2 ? (p[0], p[1]) : throw new ValidationException("Write the match as field=value."); }
        var w = new WorkflowWait { CompanyId = ctx.CompanyId, RunId = _run.Id, DueAt = due, EventType = e?.ToLowerInvariant(), MatchField = field, MatchValue = match, Port = e is null ? WorkflowDesign.Next : WorkflowDesign.Expired };
        db.Add(w);
        (t.Phase, t.Wait) = (WorkflowState.Phase.Waiting, w.Id);
    }

    private async Task AskAsync(WorkflowState.Token t, WorkflowNode n, IReadOnlyDictionary<string, object?> vars, CancellationToken ct)
    {
        var target = Manager(Fill(JsonValue.Create(n.Target), vars)?.ToString() ?? "", vars);
        var i = (JsonObject?)Fill(n.Input, vars) ?? [];
        var choices = WorkflowDesign.Choices(n);
        var people = await PeopleAsync(target, ct);
        if (people.Count == 0) throw new BusinessRuleException($"Nobody can do the task: no active person matches '{target}'.");
        if (_dry)
        {
            var sample = n.Sample?.DeepClone().AsObject() ?? [];
            var choice = _answers?[n.Id]?.ToString() ?? sample["choice"]?.ToString() ?? choices[0];
            if (choice != WorkflowDesign.Expired && !choices.Contains(choice)) throw new ValidationException($"'{choice}' is not one of the choices.");
            sample["choice"] = choice;
            Finish(t, n, choice, $"would ask {people.Count} people", sample); return;
        }
        var expires = _d.From(n.Id, WorkflowDesign.Expired).Any();
        var due = i["within"]?.ToString() is { Length: > 0 } within ? DateTime.UtcNow + WorkflowDesign.Duration(within) : (DateTime?)null;
        var escalate = i["escalateTo"]?.ToString() is { Length: > 0 } boss ? Manager(boss, vars) : null;
        var wait = new WorkflowWait { CompanyId = ctx.CompanyId, RunId = _run.Id, DueAt = expires ? due : null, Port = WorkflowDesign.Expired };
        var href = Href();
        var task = new WorkflowTask
        {
            CompanyId = ctx.CompanyId, RunId = _run.Id, WaitId = wait.Id, WorkflowId = _run.WorkflowId, Title = Short(i["title"]?.ToString() ?? ""), Text = i["text"]?.ToString(), Href = href, Choices = [.. choices], All = i["mode"]?.ToString() == "all",
            Form = i["form"]?.ToJsonString(RecordBinder.Json), At = DateTime.UtcNow, DueAt = due, EscalateTo = expires ? null : escalate, EscalateAt = expires || escalate is null ? null : due,
            RemindEvery = i["remind"]?.ToString() is { Length: > 0 } remind ? Math.Max(30, (int)WorkflowDesign.Duration(remind).TotalMinutes) : null
        };
        if (task.RemindEvery is { } every) task.RemindAt = task.At.AddMinutes(every);
        db.AddRange(wait, task);
        foreach (var p in people) { db.Add(new WorkflowAssignment { TaskId = task.Id, UserId = p }); Notifications.Add(db, p, task.Title, "/tasks/" + task.Id); }
        Write(n, $"asked {people.Count} people", i, null, false);
        (t.Phase, t.Wait) = (WorkflowState.Phase.Waiting, wait.Id);
    }

    private async Task CallWorkflowAsync(WorkflowState.Token t, WorkflowNode n, IReadOnlyDictionary<string, object?> vars, CancellationToken ct)
    {
        ctx.Require("platform.workflows.run");
        var code = Fill(JsonValue.Create(n.Target), vars)?.ToString() ?? "";
        var input = (JsonObject?)Fill(n.Input, vars) ?? [];
        var w = await db.Set<WorkflowDefinition>().AsNoTracking().FirstOrDefaultAsync(x => x.Code == code && x.Active && x.Trigger == WorkflowTrigger.Manual, ct) ?? throw new NotFoundException($"There is no active workflow '{code}' that starts by hand.");
        var wait = input["wait"]?.ToString() != "false";
        input.Remove("wait");
        if (_dry) { Finish(t, n, WorkflowDesign.Next, "would start " + code, n.Sample, input); return; }
        if (_run.Depth >= WorkflowService.MaxDepth) throw new BusinessRuleException("Workflows started each other too many times.");
        var record = Guid.TryParse(input["id"]?.ToString(), out var g) ? g : (Guid?)null;
        var child = WorkflowSignals.NewRun(w, SequentialId.Next(), "workflow", ctx.UserId, _run.Depth + 1, w.Source, record, WorkflowDesign.Answers(w.GetDesign().Form ?? [], input) is { Count: > 0 } form ? Merge(input, form) : input);
        if (wait) child.ParentId = _run.Id;
        db.Add(child);
        WorkflowSignals.Publish(db, child, null);
        if (wait) (t.Phase, t.Wait) = (WorkflowState.Phase.Waiting, child.Id);
        else Finish(t, n, WorkflowDesign.Next, "started " + code, new JsonObject { ["run"] = child.Id.ToString() }, input);
    }

    private static JsonObject Merge(JsonObject a, JsonObject b) { foreach (var (k, v) in b) a[k] = v?.DeepClone(); return a; }

    private string? Href() => _type is not null && _s.Record is { } id ? $"/{(_type.IsDocument ? "d" : "m")}/{_type.Key}/{id}" : null;

    private (ErpTypeDescriptor Type, Guid Id) Subject(WorkflowNode n, string target, JsonObject input)
    {
        var t = target.Length > 0 && n.Kind is WorkflowStepKind.Update or WorkflowStepKind.Act ? types.Get(target) : _type ?? throw new ValidationException($"The step {n.Kind} needs a record.");
        var id = Guid.TryParse(input["id"]?.ToString(), out var g) ? g : t == _type && _s.Record is { } own ? own : throw new ValidationException($"The step {n.Kind} needs a record.");
        input.Remove("id");
        return (t, id);
    }

    private async Task<(string Result, JsonObject? Output)> ActAsync(WorkflowNode n, string target, JsonObject shown, CancellationToken ct)
    {
        var input = shown.DeepClone().AsObject(); // the log keeps the original
        switch (n.Kind)
        {
            case WorkflowStepKind.Function: return Value(await functions.InvokeAsync(target, input, ct));
            case WorkflowStepKind.Create:
                var created = Plain(target.StartsWith("custom.") ? await dynamic.SaveAsync(target[7..], null, input, ct) : types.Get(target).IsDocument ? await documents.CreateAsync(target, input, ct) : await entities.SaveAsync(target, null, input, null, ct))!;
                return ($"created {created["docNo"] ?? created["code"] ?? created["id"]}", created);
            case WorkflowStepKind.Update:
                var (ut, uid) = Subject(n, target, input);
                return ("updated", ut.IsDocument ? await documents.UpdateAsync(ut.Key, uid, input, null, ct) : await entities.SaveAsync(ut.Key, uid, input, null, ct));
            case WorkflowStepKind.Act:
                var (at, aid) = Subject(n, target, input);
                var after = await documents.TransitionAsync(at.Key, aid, Action(input["action"]?.ToString()), input["reason"]?.ToString(), ct);
                return ($"{after["docNo"]} {after["status"]}", after);
            case WorkflowStepKind.Convert:
                var (ct1, cid) = Subject(n, "", input);
                var made = Plain(await documents.ConvertAsync(ct1.Key, cid, target, ct))!;
                return ($"created {made["docNo"] ?? made["id"]}", made);
            case WorkflowStepKind.Find:
                var take = int.TryParse(input["take"]?.ToString(), out var k) ? Math.Clamp(k, 1, MaxItems) : 100;
                var type = types.Get(target);
                // Each value is filled in on its own, so data from outside cannot add conditions. An empty value finds nothing instead of everything.
                var pattern = WorkflowChecker.Filter(n.Input?["filter"]?.ToString());
                var filter = pattern.ToDictionary(p => p.Key, p => Fill(JsonValue.Create(p.Value.StartsWith("={") ? p.Value[1..] : p.Value), Vars())?.ToString() is var v && p.Value.StartsWith("={") ? "=" + v : v ?? "");
                if (pattern.Any(p => p.Value is not ("" or "=") && filter[p.Key] is "" or "=")) return ("0 records", new JsonObject { ["count"] = 0, ["items"] = new JsonArray() });
                var page = await entities.ProjectAsync(type, type.Fields, new ListQuery { Filters = filter, Take = take, WithTotal = true, Sort = input["sort"]?.ToString().TrimStart('-'), Desc = input["sort"]?.ToString().StartsWith('-') == true }, ct);
                var items = (JsonArray)JsonSerializer.SerializeToNode(page.Items, RecordBinder.Json)!;
                var found = new JsonObject { ["count"] = page.Total, ["items"] = items };
                foreach (var (key, v) in items.FirstOrDefault() as JsonObject ?? []) found.TryAdd(key, v?.DeepClone());
                return ($"{page.Total} records", found);
            case WorkflowStepKind.Set: return (string.Join(", ", input.Select(v => v.Key)), input);
            case WorkflowStepKind.Comment:
                var (mt, mid) = Subject(n, "", input);
                await collaboration.CommentAsync(mt.Key, mid, input["text"]?.ToString() ?? "", ct);
                return ("commented", null);
            case WorkflowStepKind.Attach:
                var (ft, fid) = Subject(n, "", input);
                var file = await ReportAsync(input, ct);
                await collaboration.AttachAsync(ft.Key, fid, file.FileName, file.ContentType, new MemoryStream(file.Data), file.Data.Length, ct);
                return ("attached " + file.FileName, new JsonObject { ["fileName"] = file.FileName });
            case WorkflowStepKind.Notify:
                var people = await PeopleAsync(Manager(target, Vars()), ct);
                var href = input["href"]?.ToString() is { Length: > 0 } h ? h : Href();
                if (href is not null && !(href.StartsWith('/') && !href.StartsWith("//"))) throw new ValidationException("A notification can only link to a page of the ERP.");
                foreach (var u in people) Notifications.Add(db, u, Short(input["title"]?.ToString() ?? ""), href);
                return ($"{people.Count} people", null);
            default:
                db.Publish("custom." + target, input);
                return ("published custom." + target, null);
        }
    }

    private static (string, JsonObject?) Value(object? result)
    {
        var v = FunctionService.ToJson(result);
        return (v?.ToJsonString() ?? "done", v as JsonObject ?? (v is null ? null : new JsonObject { ["value"] = v.DeepClone() }));
    }

    private async Task<ExportFile> ReportAsync(JsonObject input, CancellationToken ct)
    {
        var period = Enum.TryParse<SchedulePeriod>(input["period"]?.ToString(), true, out var p) ? p : SchedulePeriod.MonthToDate;
        var (from, to) = new ReportSchedule { Period = period }.Range(ctx.Today);
        var table = await reports.RunAsync(input["report"]!.ToString(), from, to, ct);
        return exporter.Table(table, Enum.TryParse<ExportFormat>(input["format"]?.ToString(), true, out var f) ? f : ExportFormat.Pdf, $"{from:dd MMM yyyy} – {to:dd MMM yyyy}");
    }

    // ---- outside calls

    private async Task CallAsync(WorkflowState.Token t, CancellationToken ct)
    {
        var n = _d.Find(t.Node)!;
        string error;
        try
        {
            t.Output = n.Kind switch
            {
                WorkflowStepKind.Http => await connections.SendAsync(ctx, t.Target!, t.Input!["method"]?.ToString() is { Length: > 0 } m ? m : "GET", t.Input["path"]?.ToString() ?? "", t.Input["body"], t.Input["query"] as JsonObject, $"{_run.Id:N}-{t.Id}-{_s.Steps}", ct),
                WorkflowStepKind.Email => await MailAsync(t.Target!, t.Input!, true, ct),
                _ => Value(await functions.InvokeAsync(t.Target!, t.Input, ct)).Item2
            };
            (t.Phase, t.Port) = (WorkflowState.Phase.Ready, WorkflowDesign.Next);
            return;
        }
        catch (ErpException e) { error = l.Error(e); }
        catch (Exception e) when (e is HttpRequestException or SmtpException or IOException or System.Net.Sockets.SocketException || e is OperationCanceledException && !ct.IsCancellationRequested) { error = (e.InnerException as ErpException)?.Message ?? e.Message; }
        if (t.Attempt < n.Retry)
        {
            var w = new WorkflowWait { CompanyId = ctx.CompanyId, RunId = _run.Id, DueAt = DateTime.UtcNow.AddMinutes(Math.Min(240, Math.Pow(3, t.Attempt))) };
            t.Attempt++;
            Write(n, $"attempt {t.Attempt} failed: {error}", t.Input, null, true);
            db.Add(w); // without a port: the step is done again
            (t.Phase, t.Wait, t.Input, t.Target) = (WorkflowState.Phase.Waiting, w.Id, null, null);
            return;
        }
        (t.Phase, t.Port, t.Output) = (WorkflowState.Phase.Ready, WorkflowDesign.Error, new JsonObject { ["error"] = error });
    }

    private async Task<JsonObject> MailAsync(string target, JsonObject input, bool send, CancellationToken ct)
    {
        var to = target.Split([',', ';', '\n'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (to.Length is 0 or > 20) throw new ValidationException("Enter 1 to 20 recipients.");
        var allowed = config.GetSection("Email:AllowedDomains").Get<string[]>() ?? [];
        foreach (var a in to)
        {
            if (!MailAddress.TryCreate(a, out var m) || m.Address != a) throw new ValidationException($"'{a}' is not a valid email address.");
            if (allowed.Length > 0 && !allowed.Contains(m.Host, StringComparer.OrdinalIgnoreCase)) throw new ValidationException($"Reports may not be sent to {m.Host}.");
        }
        if (!send) return [];
        var mail = senders.FirstOrDefault() ?? throw new BusinessRuleException("Email is not set up on this server.");
        var files = new List<ExportFile>();
        if (input["document"]?.ToString() == "yes") { var (type, id) = Subject(new WorkflowNode("", WorkflowStepKind.Email), "", []); files.Add(await printing.PdfAsync(type.Key, id, ct)); }
        if (input["report"]?.ToString() is { Length: > 0 }) files.Add(await ReportAsync(input, ct));
        await mail.SendAsync(new EmailMessage(to, Short((input["subject"]?.ToString() ?? "").ReplaceLineEndings(" ")), input["body"]?.ToString() ?? "", files.Count == 0 ? null : [.. files.Select(f => new EmailAttachment(f.FileName, f.ContentType, f.Data))]), ct);
        return new JsonObject { ["sent"] = to.Length };
    }

    /// <summary>"manager" is the manager of the person who started the run; for a run started by an event, of the person who made the record.</summary>
    private string Manager(string target, IReadOnlyDictionary<string, object?> vars)
    {
        var person = (_run.TriggerType is "manual" or "workflow" ? null : vars.GetValueOrDefault("createdBy")?.ToString() is { Length: > 0 } maker ? maker : null) ?? vars.GetValueOrDefault("user")?.ToString() ?? "";
        return string.Join(", ", target.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(x => x.Equals("manager", StringComparison.OrdinalIgnoreCase) ? "manager:" + person : x));
    }

    private async Task<List<Guid>> PeopleAsync(string target, CancellationToken ct) => await WorkflowSignals.PeopleAsync(db, ctx.CompanyId, target, ct);

    // ---- values

    private string Summary(WorkflowNode n, string port, JsonObject? output) => n.Kind switch
    {
        WorkflowStepKind.Task => port == WorkflowDesign.Expired ? "not answered in time" : $"{output?["by"]}: {port}",
        WorkflowStepKind.Wait => port == WorkflowDesign.Expired ? "did not happen in time" : "continued",
        WorkflowStepKind.Email => $"sent to {output?["sent"]} people",
        WorkflowStepKind.Http => "status " + output?["status"],
        _ => output?.ToJsonString() ?? "done"
    };

    private Dictionary<string, object?> Vars()
    {
        var vars = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase) { ["today"] = ctx.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), ["user"] = ctx.UserName, ["event"] = _run.TriggerType };
        foreach (var (k, n) in _s.Vars)
            vars[k] = n?.GetValueKind() switch
            {
                null or JsonValueKind.Null => null,
                JsonValueKind.Number => decimal.Parse(n.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture),
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                JsonValueKind.String => n.ToString(),
                _ => n.ToJsonString()
            };
        return vars;
    }

    private void Put(JsonObject? o, string prefix = "") { foreach (var (k, v) in o ?? []) _s.Vars[prefix + k] = v?.DeepClone(); }

    // Nodes made from .NET values print dates and ids with quotes; parsed ones do not.
    private static JsonObject? Plain(JsonObject? o) => o is null ? null : (JsonObject)JsonNode.Parse(o.ToJsonString(RecordBinder.Json))!;
    private static async Task<JsonObject?> Plain(Task<JsonObject> o) => Plain(await o);
    internal static string Short(string s) => s.Length > 300 ? s[..299] + "…" : s;

    /// <summary>Replaces {field} and evaluates values that start with "=".</summary>
    public static JsonNode? Fill(JsonNode? node, IReadOnlyDictionary<string, object?> vars) => node switch
    {
        null => null,
        JsonObject o => new JsonObject(o.Select(p => KeyValuePair.Create(p.Key, Fill(p.Value, vars)))),
        JsonArray a => new JsonArray([.. a.Select(x => Fill(x, vars))]),
        JsonValue v when v.GetValueKind() == JsonValueKind.String => v.ToString() is var t && t is ['=', .. var expression]
            ? Evaluated(expression, Expressions.Evaluate(expression, vars))
            : JsonValue.Create(Placeholder().Replace(t, m => vars.TryGetValue(m.Groups[1].Value, out var x) ? Convert.ToString(x, CultureInfo.InvariantCulture) ?? "" : throw new ValidationException($"Unknown name '{m.Groups[1].Value}'."))),
        _ => node.DeepClone()
    };

    /// <summary>"=lines" passes a list or object on as it is.</summary>
    private static JsonNode? Evaluated(string expression, object? value)
    {
        if (value is string and (['[', ..] or ['{', ..]) && WorkflowDesign.SimpleName().IsMatch(expression.Trim().Replace("_", "")))
            try { return JsonNode.Parse((string)value); } catch (JsonException) { }
        return JsonSerializer.SerializeToNode(value);
    }
}

/// <summary>Another worker has the run at this moment. The outbox delivers the signal again.</summary>
public sealed class WorkflowBusyException() : Exception("The workflow run is busy.");
