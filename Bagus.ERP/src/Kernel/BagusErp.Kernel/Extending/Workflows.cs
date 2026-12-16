using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using BagusErp.Abstractions;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Documents;
using BagusErp.Kernel.Email;
using BagusErp.Kernel.Localization;
using BagusErp.Kernel.Messaging;
using BagusErp.Kernel.Metadata;
using BagusErp.Kernel.Platform;
using BagusErp.Kernel.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using ValidationException = BagusErp.Abstractions.ValidationException;

namespace BagusErp.Kernel.Extending;

public enum WorkflowTrigger { Event, Schedule, Manual }
public enum WorkflowStepKind { Function, Create, Update, Act, Notify, Event }

/// <summary>
/// One step. Values in <see cref="Input"/> may contain {field} and may be an expression when they start with "=". <see cref="When"/> is an
/// expression; the step is skipped when it is false. Results are available to later steps as name_field.
/// </summary>
/// <param name="Target">Function key, record type, user names or role:Name, or event name, depending on the kind.</param>
public sealed record WorkflowStep(WorkflowStepKind Kind, string Target = "", string? Name = null, string? When = null, JsonObject? Input = null);

/// <summary>Runs steps after an event, on a schedule or by hand. It acts with the current rights of the person who saved it last.</summary>
[ErpType("workflows", "Workflows", Icon = "AccountTree", Prefix = "WF", Hidden = true)]
public sealed class WorkflowDefinition : MasterEntity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    [Field("Starts with", Order = 1, List = true)] public WorkflowTrigger Trigger { get; set; } = WorkflowTrigger.Event;
    [Field("Event (e.g. sales-orders.posted)", Order = 2, List = true), MaxLength(128)] public string EventPattern { get; set; } = "";
    [Field("Frequency", Order = 3)] public ScheduleFrequency Frequency { get; set; } = ScheduleFrequency.Daily;
    [Field("Day (week: 1 = Monday, month: date)", Order = 4)] public int Day { get; set; } = 1;
    [Field("Hour (0-23)", Order = 5)] public int Hour { get; set; } = 7;
    [Field("For each record of type", Order = 6), MaxLength(64)] public string? Source { get; set; }
    /// <summary>field=value pairs separated by semicolons, with the same operators as the list filters.</summary>
    [Field("Record filter (field=value; ...)", Order = 7), MaxLength(1000)] public string? Filter { get; set; }
    [Field("Condition", Order = 8), MaxLength(2000)] public string? Condition { get; set; }
    [Field("Steps (JSON)", Order = 9, Required = true, Multiline = true)] public string Steps { get; set; } = "[]";
    [Field("Next run", Order = 100, ReadOnly = true)] public DateTime? NextRunAt { get; set; }
    public Guid OwnerId { get; set; }

    public WorkflowStep[] GetSteps()
    {
        try { return JsonSerializer.Deserialize<WorkflowStep[]>(Steps, RecordBinder.Json) ?? []; }
        catch (JsonException) { throw new ValidationException("The steps are not valid JSON."); }
    }

    public Dictionary<string, string> GetFilters() => (Filter ?? "").Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
        .Select(p => p.Split('=', 2)).ToDictionary(p => p[0].Trim(), p => p.Length == 2 ? p[1].Trim() : throw new ValidationException("Write the record filter as field=value; field=value."));
}

public enum WorkflowRunStatus { Queued, Done, Skipped, Failed }

public sealed class WorkflowRun : TenantEntity
{
    public Guid CompanyId { get; set; }
    public Guid WorkflowId { get; set; }
    /// <summary>Event that started it. Unique per workflow, so an event that is delivered twice runs once.</summary>
    public Guid TriggerId { get; set; }
    [MaxLength(128)] public string TriggerType { get; set; } = "";
    public WorkflowRunStatus Status { get; set; }
    public DateTime At { get; set; }
    public DateTime? FinishedAt { get; set; }
    public string? Error { get; set; }
    /// <summary>JSON array of <see cref="StepLog"/>.</summary>
    public string Log { get; set; } = "[]";
}

public sealed record StepLog(string Step, string Result);
public sealed record WorkflowResult(bool Ran, IReadOnlyList<StepLog> Log);

public sealed partial class WorkflowRule(ErpContext ctx, TypeRegistry types, FunctionService functions) : IRecordRule
{
    [GeneratedRegex("^[a-z0-9][a-z0-9.-]{0,90}$")] private static partial Regex EventName();
    [GeneratedRegex("^[a-zA-Z][a-zA-Z0-9]{0,30}$")] private static partial Regex StepName();

    public Task CheckAsync(AuditableEntity record, CancellationToken ct)
    {
        var w = (WorkflowDefinition)record;
        switch (w.Trigger)
        {
            case WorkflowTrigger.Event when string.IsNullOrWhiteSpace(w.EventPattern): throw new ValidationException("Enter the event that starts the workflow.");
            case WorkflowTrigger.Event when w.EventPattern.StartsWith(InternalEvents.Prefix, StringComparison.OrdinalIgnoreCase): throw new ValidationException("Internal events cannot start a workflow.");
            case WorkflowTrigger.Schedule: ReportScheduleRule.CheckTime(w.Frequency, w.Day, w.Hour); break;
        }
        if (w.Source is { Length: > 0 } source)
        {
            var type = types.Find(source) ?? throw new ValidationException($"Unknown type '{source}'.");
            ctx.Require(type.Permission("read"));
            foreach (var name in w.GetFilters().Keys) if (type.Fields.All(f => f.Name != name)) throw new ValidationException($"Unknown field '{name}'.");
        }
        if (!string.IsNullOrWhiteSpace(w.Condition)) Expressions.Check(w.Condition);
        var steps = w.GetSteps();
        if (steps.Length is 0 or > 30) throw new ValidationException("A workflow needs 1 to 30 steps.");
        foreach (var s in steps) CheckStep(s);
        // Whoever changes a workflow becomes its owner, so nobody can use the rights of someone else.
        w.OwnerId = ctx.UserId;
        w.NextRunAt = w.Active && w.Trigger == WorkflowTrigger.Schedule ? ReportSchedule.Next(w.Frequency, w.Day, w.Hour, DateTime.UtcNow, ctx.TimeZone) : null;
        return Task.CompletedTask;
    }

    private void CheckStep(WorkflowStep s)
    {
        if (s.Name is { Length: > 0 } && !StepName().IsMatch(s.Name)) throw new ValidationException($"'{s.Name}' is not a valid step name. Use letters and digits.");
        if (!string.IsNullOrWhiteSpace(s.When)) Expressions.Check(s.When);
        CheckValues(s.Input);
        switch (s.Kind)
        {
            case WorkflowStepKind.Function: ctx.Require((functions.Find(s.Target) ?? throw new ValidationException($"Unknown function '{s.Target}'.")).Permission); break;
            case WorkflowStepKind.Create: if (!s.Target.StartsWith("custom.")) CheckFields(s.Target, s.Input, "create"); else ctx.Require(s.Target + ".create"); break;
            case WorkflowStepKind.Update: if (s.Target.Length > 0) CheckFields(s.Target, s.Input, "update"); break;
            case WorkflowStepKind.Act: WorkflowService.Action(s.Input?["action"]?.ToString()); break;
            case WorkflowStepKind.Notify: if (s.Target.Length == 0 || s.Input?["title"] is null) throw new ValidationException("A notification needs people and a title."); break;
            case WorkflowStepKind.Event: if (!EventName().IsMatch(s.Target)) throw new ValidationException($"'{s.Target}' is not a valid event name."); break;
        }
    }

    private void CheckFields(string key, JsonObject? input, string action)
    {
        var type = types.Find(key) ?? throw new ValidationException($"Unknown type '{key}'.");
        ctx.Require(type.Permission(action));
        foreach (var (name, _) in input ?? [])
            if (name is not ("id" or "lines" or "custom") && type.Fields.All(f => f.Name != name)) throw new ValidationException($"Unknown field '{name}'.");
    }

    private static void CheckValues(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject o: foreach (var (_, v) in o) CheckValues(v); break;
            case JsonArray a: foreach (var v in a) CheckValues(v); break;
            case JsonValue v when v.GetValueKind() == JsonValueKind.String && v.ToString() is ['=', .. var expression]: Expressions.Check(expression); break;
        }
    }
}

/// <summary>Runs the steps of a workflow in the rights of its own scope.</summary>
public sealed partial class WorkflowService(ErpDbContext db, ErpContext ctx, TypeRegistry types, EntityService entities, DocumentService documents, DynamicEntityService dynamic, FunctionService functions)
{
    public const int MaxDepth = 5, MaxRecords = 500;
    [GeneratedRegex(@"\{(\w+)\}")] private static partial Regex Placeholder();

    private sealed class DryRunException : Exception;

    /// <summary>Approving stays with people: a workflow may not approve or reject.</summary>
    public static DocumentAction Action(string? text) =>
        Enum.TryParse<DocumentAction>(text, true, out var a) && a is DocumentAction.Submit or DocumentAction.Post or DocumentAction.Cancel ? a
        : throw new ValidationException("A workflow can submit, post or cancel a document. Approving needs a person.");

    public async Task<List<WorkflowRun>> RunsAsync(Guid? workflow, int take = 50, CancellationToken ct = default)
    {
        ctx.Require("platform.workflows.read");
        return await db.Set<WorkflowRun>().AsNoTracking().Where(r => r.CompanyId == ctx.CompanyId && (workflow == null || r.WorkflowId == workflow)).OrderByDescending(r => r.Id).Take(Math.Clamp(take, 1, 200)).ToListAsync(ct);
    }

    private async Task<WorkflowDefinition> LoadAsync(Guid id, CancellationToken ct) =>
        await db.Set<WorkflowDefinition>().AsNoTracking().FirstOrDefaultAsync(w => w.Id == id, ct) ?? throw new NotFoundException("Record was not found.");

    /// <summary>Starts a manual workflow. It uses the rights of the caller, not of the owner.</summary>
    public async Task<WorkflowResult> StartAsync(Guid id, Guid? record, JsonObject? input, CancellationToken ct = default)
    {
        ctx.Require("platform.workflows.run");
        var w = await LoadAsync(id, ct);
        if (w.Trigger != WorkflowTrigger.Manual || !w.Active) throw new BusinessRuleException("Only an active workflow that starts by hand can be started here.");
        var run = new WorkflowRun { CompanyId = ctx.CompanyId, WorkflowId = w.Id, TriggerId = SequentialId.Next(), TriggerType = "manual", At = DateTime.UtcNow };
        return await ExecuteAsync(w, run, Payload(record, input), false, ct);
    }

    /// <summary>Runs all steps with the caller's rights and rolls everything back. Functions that change data are not called.</summary>
    public async Task<WorkflowResult> TryAsync(Guid id, Guid? record, JsonObject? input, CancellationToken ct = default)
    {
        ctx.Require("platform.workflows.update");
        return await ExecuteAsync(await LoadAsync(id, ct), null, Payload(record, input), true, ct);
    }

    private static JsonObject Payload(Guid? record, JsonObject? input)
    {
        var p = input?.DeepClone().AsObject() ?? [];
        if (record is { } id) p["id"] = id.ToString();
        return p;
    }

    /// <summary>All steps succeed together or nothing is saved.</summary>
    public async Task<WorkflowResult> ExecuteAsync(WorkflowDefinition w, WorkflowRun? run, JsonObject payload, bool dry, CancellationToken ct)
    {
        var log = new List<StepLog>();
        var ran = false;
        var eventType = run?.TriggerType ?? w.EventPattern;
        try
        {
            await db.InTransactionAsync(async () =>
            {
                foreach (var (type, record) in await TargetsAsync(w, eventType, payload, log, ct))
                {
                    var vars = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase) { ["today"] = ctx.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), ["user"] = ctx.UserName, ["event"] = eventType };
                    Merge(vars, payload);
                    if (record is not null) Merge(vars, record);
                    if (!string.IsNullOrWhiteSpace(w.Condition) && !Expressions.EvaluateBool(w.Condition, vars)) continue;
                    ran = true;
                    foreach (var s in w.GetSteps())
                    {
                        var label = s.Name is { Length: > 0 } n ? n : $"{s.Kind} {s.Target}".Trim();
                        if (!string.IsNullOrWhiteSpace(s.When) && !Expressions.EvaluateBool(s.When, vars)) { log.Add(new(label, "skipped")); continue; }
                        var (result, output) = await StepAsync(s, type, record, vars, dry, ct);
                        log.Add(new(label, result));
                        output = Plain(output);
                        if (output is not null && s.Name is { Length: > 0 }) Merge(vars, output, s.Name + "_");
                        if (output is not null && s.Kind is WorkflowStepKind.Update or WorkflowStepKind.Act && s.Target.Length == 0) Merge(vars, output!);
                    }
                }
                if (dry) throw new DryRunException();
                if (run is not null)
                {
                    (run.Status, run.FinishedAt, run.Log) = (ran ? WorkflowRunStatus.Done : WorkflowRunStatus.Skipped, DateTime.UtcNow, JsonSerializer.Serialize(log, RecordBinder.Json));
                    if (await db.Set<WorkflowRun>().Where(r => r.Id == run.Id).ExecuteUpdateAsync(u => u.SetProperty(r => r.Status, run.Status).SetProperty(r => r.FinishedAt, run.FinishedAt).SetProperty(r => r.Log, run.Log), ct) == 0) db.Add(run);
                }
                await db.SaveChangesAsync(ct);
            }, ct);
        }
        catch (DryRunException) { }
        return new(ran, log);
    }

    private async Task<List<(ErpTypeDescriptor? Type, JsonObject? Record)>> TargetsAsync(WorkflowDefinition w, string eventType, JsonObject payload, List<StepLog> log, CancellationToken ct)
    {
        var id = Guid.TryParse(payload["id"]?.ToString(), out var g) ? g : (Guid?)null;
        var dot = eventType.LastIndexOf('.');
        var type = w.Trigger == WorkflowTrigger.Event ? types.Find(dot > 0 ? eventType[..dot] : "") : w.Source is { Length: > 0 } s ? types.Get(s) : null;
        if (type is not null && id is { } one) return [(type, await Plain(entities.GetAsync(type.Key, one, ct)))];
        if (type is null || w.Trigger == WorkflowTrigger.Event) return [(null, null)];
        var page = await entities.ListAsync(type.Key, new ListQuery { Filters = w.GetFilters(), Take = MaxRecords, WithTotal = true }, ct);
        if (page.Total > page.Items.Count) log.Add(new(type.Key, $"only the first {page.Items.Count} of {page.Total} records"));
        var all = new List<(ErpTypeDescriptor?, JsonObject?)>();
        foreach (var r in page.Items) all.Add((type, await Plain(entities.GetAsync(type.Key, (Guid)r["id"]!, ct))));
        return all;
    }

    private async Task<(string Result, JsonObject? Output)> StepAsync(WorkflowStep s, ErpTypeDescriptor? type, JsonObject? record, Dictionary<string, object?> vars, bool dry, CancellationToken ct)
    {
        var input = (JsonObject?)Fill(s.Input, vars) ?? [];
        (ErpTypeDescriptor Type, Guid Id) Subject()
        {
            var t = s.Target.Length > 0 ? types.Get(s.Target) : type ?? throw new ValidationException($"The step {s.Kind} needs a record.");
            var id = Guid.TryParse(input["id"]?.ToString(), out var g) ? g : t == type && record is not null ? (Guid)record["id"]! : throw new ValidationException($"The step {s.Kind} needs a record.");
            input.Remove("id");
            return (t, id);
        }
        switch (s.Kind)
        {
            case WorkflowStepKind.Function:
                if (dry && functions.Find(s.Target) is { ReadOnly: false }) return ("would be called with " + input.ToJsonString(), null);
                var value = FunctionService.ToJson(await functions.InvokeAsync(s.Target, input, ct));
                return (Short(value?.ToJsonString() ?? "done"), value as JsonObject ?? (value is null ? null : new JsonObject { ["value"] = value.DeepClone() }));
            case WorkflowStepKind.Create:
                var created = Plain(s.Target.StartsWith("custom.") ? await dynamic.SaveAsync(s.Target[7..], null, input, ct) : types.Get(s.Target).IsDocument ? await documents.CreateAsync(s.Target, input, ct) : await entities.SaveAsync(s.Target, null, input, null, ct))!;
                return ($"created {created["docNo"] ?? created["code"] ?? created["id"]}", created);
            case WorkflowStepKind.Update:
                var (ut, uid) = Subject();
                return ("updated", ut.IsDocument ? await documents.UpdateAsync(ut.Key, uid, input, null, ct) : await entities.SaveAsync(ut.Key, uid, input, null, ct));
            case WorkflowStepKind.Act:
                var (at, aid) = Subject();
                var after = await documents.TransitionAsync(at.Key, aid, Action(input["action"]?.ToString()), input["reason"]?.ToString(), ct);
                return ($"{after["docNo"]} {after["status"]}", after);
            case WorkflowStepKind.Notify:
                var people = await PeopleAsync(s.Target, ct);
                var href = input["href"]?.ToString() ?? (type is not null && record is not null ? $"/{(type.IsDocument ? "d" : "m")}/{type.Key}/{record["id"]}" : null);
                if (href is not null && !(href.StartsWith('/') && !href.StartsWith("//"))) throw new ValidationException("A notification can only link to a page of the ERP.");
                foreach (var u in people) Notifications.Add(db, u, Short(input["title"]?.ToString() ?? ""), href);
                return ($"{people.Count} people", null);
            default:
                db.Publish("custom." + s.Target, input);
                return ("published custom." + s.Target, null);
        }
    }

    private async Task<List<Guid>> PeopleAsync(string target, CancellationToken ct)
    {
        var names = target.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var roles = names.Where(n => n.StartsWith("role:", StringComparison.OrdinalIgnoreCase)).Select(n => n[5..].Trim()).ToArray();
        var roleIds = await db.Set<Role>().Where(r => roles.Contains(r.Name)).Select(r => r.Id).ToListAsync(ct);
        var users = await db.Set<User>().AsNoTracking().Where(u => u.Active).Select(u => new { u.Id, u.UserName, u.RoleIds, u.DefaultCompanyId, u.CompanyIds }).ToListAsync(ct);
        return [.. users.Where(u => names.Contains(u.UserName, StringComparer.OrdinalIgnoreCase) || u.RoleIds.Any(roleIds.Contains)).Where(u => u.DefaultCompanyId == ctx.CompanyId || u.CompanyIds.Count == 0 || u.CompanyIds.Contains(ctx.CompanyId)).Select(u => u.Id)];
    }

    // Nodes made from .NET values print dates and ids with quotes; parsed ones do not.
    private static JsonObject? Plain(JsonObject? o) => o is null ? null : (JsonObject)JsonNode.Parse(o.ToJsonString(RecordBinder.Json))!;
    private static async Task<JsonObject?> Plain(Task<JsonObject> o) => Plain(await o);

    private static string Short(string s) => s.Length > 300 ? s[..299] + "…" : s;

    public static void Merge(Dictionary<string, object?> vars, JsonObject o, string prefix = "")
    {
        foreach (var (k, n) in o)
            vars[prefix + k] = n?.GetValueKind() switch
            {
                null or JsonValueKind.Null => null,
                JsonValueKind.Number => decimal.Parse(n.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture),
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                JsonValueKind.String => n.ToString(),
                _ => n.ToJsonString()
            };
    }

    /// <summary>Replaces {field} and evaluates values that start with "=".</summary>
    public static JsonNode? Fill(JsonNode? node, IReadOnlyDictionary<string, object?> vars) => node switch
    {
        null => null,
        JsonObject o => new JsonObject(o.Select(p => KeyValuePair.Create(p.Key, Fill(p.Value, vars)))),
        JsonArray a => new JsonArray([.. a.Select(x => Fill(x, vars))]),
        JsonValue v when v.GetValueKind() == JsonValueKind.String => v.ToString() is var t && t is ['=', .. var expression]
            ? JsonSerializer.SerializeToNode(Expressions.Evaluate(expression, vars))
            : JsonValue.Create(Placeholder().Replace(t, m => vars.TryGetValue(m.Groups[1].Value, out var x) ? Convert.ToString(x, CultureInfo.InvariantCulture) ?? "" : throw new ValidationException($"Unknown name '{m.Groups[1].Value}'."))),
        _ => node.DeepClone()
    };
}

public sealed record WorkflowStart(Guid RunId, JsonObject Payload);

/// <summary>Turns an event into one queued run per matching workflow, so a failing workflow is retried without repeating the others.</summary>
public sealed class WorkflowTriggers(ErpDbContext db) : IEventHandler
{
    public bool Handles(string eventType) => !eventType.StartsWith(InternalEvents.Prefix);

    public async Task HandleAsync(ErpEvent e, CancellationToken ct)
    {
        var all = await db.Set<WorkflowDefinition>().AsNoTracking().Where(w => w.Active && w.Trigger == WorkflowTrigger.Event).OrderBy(w => w.Id).ToListAsync(ct);
        foreach (var w in all.Where(w => OutboxDispatcher.Matches(w.EventPattern, e.Type)))
            if (!await db.Set<WorkflowRun>().AnyAsync(r => r.WorkflowId == w.Id && r.TriggerId == e.Id, ct))
                await QueueAsync(db, w, e.Id, e.Type, JsonNode.Parse(e.Payload) as JsonObject ?? [], e.Depth, ct);
    }

    public static async Task QueueAsync(ErpDbContext db, WorkflowDefinition w, Guid trigger, string type, JsonObject payload, int depth, CancellationToken ct)
    {
        var run = new WorkflowRun { CompanyId = w.CompanyId, WorkflowId = w.Id, TriggerId = trigger, TriggerType = type, At = DateTime.UtcNow };
        db.Add(run);
        if (depth >= WorkflowService.MaxDepth) (run.Status, run.FinishedAt, run.Error) = (WorkflowRunStatus.Failed, DateTime.UtcNow, "Workflows started each other too many times.");
        else db.Publish(InternalEvents.Workflow, new WorkflowStart(run.Id, payload), depth);
        await db.SaveChangesAsync(ct);
    }
}

public sealed class WorkflowRunner(ErpDbContext db, AuthService auth, ErpScopeFactory scopes, ILogger<WorkflowRunner> log) : IEventHandler
{
    public bool Handles(string eventType) => eventType == InternalEvents.Workflow;

    public async Task HandleAsync(ErpEvent e, CancellationToken ct)
    {
        var start = JsonSerializer.Deserialize<WorkflowStart>(e.Payload, JsonSerializerOptions.Web)!;
        if (await db.Set<WorkflowRun>().AsNoTracking().FirstOrDefaultAsync(r => r.Id == start.RunId && r.Status == WorkflowRunStatus.Queued, ct) is not { } run) return;
        if (await db.Set<WorkflowDefinition>().AsNoTracking().FirstOrDefaultAsync(w => w.Id == run.WorkflowId, ct) is not { } w) return;
        if (await auth.ContextOfAsync(w.OwnerId, w.CompanyId, ct) is not { } who || who.CompanyId != w.CompanyId) { await FailAsync(run, "The owner of the workflow is no longer active.", ct); return; }
        (who.EventDepth, who.Channel) = (e.Depth + 1, "workflow");
        await using var scope = scopes.Create(who);
        try { await scope.ServiceProvider.GetRequiredService<WorkflowService>().ExecuteAsync(w, run, start.Payload, false, ct); }
        catch (ErpException x)
        {
            // Trying again will not help: record it and tell the owner.
            await FailAsync(run, x.Message, ct);
            Notifications.Add(db, w.OwnerId, $"{w.Name}: {scope.ServiceProvider.GetRequiredService<Localizer>().Error(x)}", "/workflows/" + w.Id);
            await db.SaveChangesAsync(ct);
        }
        catch (Exception x) when (x is not OperationCanceledException)
        {
            log.LogWarning(x, "Workflow {Code} will be tried again", w.Code);
            await db.Set<WorkflowRun>().Where(r => r.Id == run.Id).ExecuteUpdateAsync(u => u.SetProperty(r => r.Error, x.Message), ct);
            throw;
        }
    }

    private Task FailAsync(WorkflowRun run, string error, CancellationToken ct) =>
        db.Set<WorkflowRun>().Where(r => r.Id == run.Id).ExecuteUpdateAsync(u => u.SetProperty(r => r.Status, WorkflowRunStatus.Failed).SetProperty(r => r.FinishedAt, DateTime.UtcNow).SetProperty(r => r.Error, error), ct);
}
