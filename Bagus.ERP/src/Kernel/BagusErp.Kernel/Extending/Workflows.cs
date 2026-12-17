using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using BagusErp.Abstractions;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Documents;
using BagusErp.Kernel.Email;
using BagusErp.Kernel.Localization;
using BagusErp.Kernel.Messaging;
using BagusErp.Kernel.Metadata;
using BagusErp.Kernel.Platform;
using BagusErp.Kernel.Reporting;
using BagusErp.Kernel.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using ValidationException = BagusErp.Abstractions.ValidationException;

namespace BagusErp.Kernel.Extending;

public enum WorkflowTrigger { Event, Schedule, Manual, Webhook }

/// <summary>Runs steps after an event, on a schedule, by hand or when another system calls. It acts with the current rights of the person who published it last.</summary>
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
    /// <summary>The published design as JSON: steps and links, or a plain list of steps.</summary>
    [Field("Steps (JSON)", Order = 9, Required = true, Multiline = true)] public string Steps { get; set; } = "[]";
    /// <summary>Design that is being worked on. It does not run and may still have mistakes.</summary>
    [Field("Draft (JSON)", Order = 10, Multiline = true)] public string? Draft { get; set; }
    [Field("Published version", Order = 99, List = true, ReadOnly = true)] public int Revision { get; set; }
    [Field("Next run", Order = 100, ReadOnly = true)] public DateTime? NextRunAt { get; set; }
    /// <summary>Secret part of the address that starts a webhook workflow.</summary>
    [Field("Webhook key", Order = 101, ReadOnly = true, Permission = "platform.workflows.update"), MaxLength(64)] public string? HookKey { get; set; }
    public Guid OwnerId { get; set; }

    public WorkflowDesign GetDesign() => WorkflowDesign.Parse(Steps);
    public Dictionary<string, string> GetFilters() => WorkflowChecker.Filter(Filter);
}

public enum WorkflowRunStatus { Queued, Done, Skipped, Failed, Running, Waiting, Cancelled }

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
    /// <summary>The person whose rights it uses.</summary>
    public Guid UserId { get; set; }
    public Guid? RecordId { get; set; }
    /// <summary>The design it started with. Later changes to the workflow do not touch it.</summary>
    public string Design { get; set; } = "[]";
    public int Revision { get; set; }
    /// <summary><see cref="WorkflowState"/> at the last save point.</summary>
    public string State { get; set; } = "{}";
    /// <summary>Changes with every save, so two workers cannot continue the same run.</summary>
    public int Stamp { get; set; }
    /// <summary>A worker makes outside calls until then.</summary>
    public DateTime? BusyUntil { get; set; }
    public Guid? ParentId { get; set; }
    public int Depth { get; set; }
}

/// <summary>Something a run waits for: a time, an event or the end of a task. Whoever deletes it continues the run, so it happens once.</summary>
public sealed class WorkflowWait : TenantEntity
{
    public Guid CompanyId { get; set; }
    public Guid RunId { get; set; }
    public DateTime? DueAt { get; set; }
    [MaxLength(128)] public string? EventType { get; set; }
    [MaxLength(64)] public string? MatchField { get; set; }
    [MaxLength(400)] public string? MatchValue { get; set; }
    /// <summary>Way out when <see cref="DueAt"/> has passed; null repeats the step.</summary>
    [MaxLength(64)] public string? Port { get; set; }
}

public enum WorkflowTaskStatus { Open, Done, Closed }

/// <summary>Work for a person in the middle of a workflow.</summary>
public sealed class WorkflowTask : TenantEntity
{
    public Guid CompanyId { get; set; }
    public Guid RunId { get; set; }
    public Guid WaitId { get; set; }
    public Guid WorkflowId { get; set; }
    public string Title { get; set; } = "";
    public string? Text { get; set; }
    public string? Href { get; set; }
    public List<string> Choices { get; set; } = [];
    /// <summary>Everyone has to give the first choice; any other answer decides at once.</summary>
    public bool All { get; set; }
    public string? Form { get; set; }
    public WorkflowTaskStatus Status { get; set; }
    public DateTime At { get; set; }
    public DateTime? DueAt { get; set; }
    /// <summary>Minutes between reminders.</summary>
    public int? RemindEvery { get; set; }
    public DateTime? RemindAt { get; set; }
    [MaxLength(1000)] public string? EscalateTo { get; set; }
    public DateTime? EscalateAt { get; set; }
}

public sealed class WorkflowAssignment : TenantEntity
{
    public Guid TaskId { get; set; }
    public Guid UserId { get; set; }
    public string? Answer { get; set; }
    public string? Comment { get; set; }
    public DateTime? AnsweredAt { get; set; }
    /// <summary>Name of the person who handed it over.</summary>
    [MaxLength(128)] public string? From { get; set; }
}

public sealed record StepLog(string Step, string Result, string? Node = null, string? Port = null, JsonNode? Input = null, JsonNode? Output = null, DateTime? At = null, bool Failed = false);
public sealed record WorkflowResult(bool Ran, IReadOnlyList<StepLog> Log, Guid? RunId = null, WorkflowRunStatus Status = WorkflowRunStatus.Done, string? Error = null);
/// <param name="WaitId">What has ended; null starts the run or continues outside calls.</param>
public sealed record WorkflowSignal(Guid RunId, Guid? WaitId = null, string? Port = null, JsonObject? Output = null);
public sealed record RunInfo(Guid Id, Guid WorkflowId, string TriggerType, WorkflowRunStatus Status, DateTime At, DateTime? FinishedAt, string? Error, int Revision, Guid? RecordId, JsonNode Log, JsonNode? Design = null, string[]? Waiting = null);
public sealed record TaskInfo(Guid Id, string Title, string? Text, string? Href, string[] Choices, FormField[] Form, string Workflow, DateTime At, DateTime? DueAt, WorkflowTaskStatus Status, TaskPerson[] People);
public sealed record TaskPerson(string Name, string? Answer, string? Comment, DateTime? At, string? From);

public sealed class WorkflowRule(ErpDbContext db, ErpContext ctx, TypeRegistry types, WorkflowChecker checker) : IRecordRule
{
    public Task CheckAsync(AuditableEntity record, CancellationToken ct)
    {
        var w = (WorkflowDefinition)record;
        var e = db.Entry(w);
        if (w.Draft is { } draft) WorkflowDesign.ParseDraft(draft);
        // Saving a draft changes nothing about what runs, nor whose rights it has.
        if (e.State is not (EntityState.Added or EntityState.Detached) && w.Revision > 0 && e.Properties.All(p => !p.IsModified || p.Metadata.Name == nameof(w.Draft) || typeof(AuditableEntity).GetProperty(p.Metadata.Name) is not null)) return Task.CompletedTask;
        switch (w.Trigger)
        {
            case WorkflowTrigger.Event when string.IsNullOrWhiteSpace(w.EventPattern): throw new ValidationException("Enter the event that starts the workflow.");
            case WorkflowTrigger.Event when w.EventPattern.StartsWith(InternalEvents.Prefix, StringComparison.OrdinalIgnoreCase): throw new ValidationException("Internal events cannot start a workflow.");
            case WorkflowTrigger.Schedule: ReportScheduleRule.CheckTime(w.Frequency, w.Day, w.Hour); break;
            case WorkflowTrigger.Webhook: w.HookKey ??= Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(24)); break;
        }
        if (w.Source is { Length: > 0 } source) WorkflowChecker.CheckFilter(types, ctx, source, w.Filter);
        if (!string.IsNullOrWhiteSpace(w.Condition)) Expressions.Check(w.Condition);
        var design = w.GetDesign();
        if (design.Nodes.Length == 0 && w.Draft is not null) w.Active = false; // never published
        else if (checker.Check(design) is [var first, ..]) throw first.Cause ?? new ValidationException(first.Message);
        if (design.Nodes.Length > 0 && (e.State is EntityState.Added or EntityState.Detached || e.Property(x => x.Steps).OriginalValue != w.Steps)) w.Revision++;
        // Whoever changes a workflow becomes its owner, so nobody can use the rights of someone else.
        w.OwnerId = ctx.UserId;
        w.NextRunAt = w.Active && w.Trigger == WorkflowTrigger.Schedule ? ReportSchedule.Next(w.Frequency, w.Day, w.Hour, DateTime.UtcNow, ctx.TimeZone) : null;
        return Task.CompletedTask;
    }
}

/// <summary>Starting, continuing and ending runs, shared by the engine, the workers and the services.</summary>
public static class WorkflowSignals
{
    public static WorkflowRun NewRun(WorkflowDefinition w, Guid trigger, string type, Guid user, int depth, string? recordType, Guid? record, JsonObject payload) => new()
    {
        CompanyId = w.CompanyId, WorkflowId = w.Id, TriggerId = trigger, TriggerType = type, UserId = user, Depth = depth, At = DateTime.UtcNow, Design = w.GetDesign().ToJson(), Revision = w.Revision, RecordId = record,
        State = JsonSerializer.Serialize(WorkflowEngine.NewState(w.Condition, recordType, record, payload), RecordBinder.Json)
    };

    public static void Publish(ErpDbContext db, WorkflowRun run, WorkflowSignal? signal) => db.Publish(InternalEvents.Workflow, signal ?? new WorkflowSignal(run.Id), run.Depth);

    /// <summary>Removes what the run still waits for.</summary>
    public static async Task CloseAsync(ErpDbContext db, Guid run, CancellationToken ct)
    {
        await db.Set<WorkflowWait>().Where(w => w.RunId == run).ExecuteDeleteAsync(ct);
        await db.Set<WorkflowTask>().Where(t => t.RunId == run && t.Status == WorkflowTaskStatus.Open).ExecuteUpdateAsync(u => u.SetProperty(t => t.Status, WorkflowTaskStatus.Closed), ct);
    }

    /// <summary>A workflow that was started by another one tells it the result. The wait of the parent carries the id of the child.</summary>
    public static void TellParent(ErpDbContext db, WorkflowRun run, JsonObject? result, string? error)
    {
        if (run.ParentId is { } parent) db.Publish(InternalEvents.Workflow, new WorkflowSignal(parent, run.Id, error is null ? WorkflowDesign.Next : WorkflowDesign.Error, error is null ? result : new JsonObject { ["error"] = error }), run.Depth - 1);
    }

    /// <summary>Ends a run with an error. Its state stays at the last save point and takes in the signal, so it can continue from there once the cause is gone.</summary>
    public static Task FailAsync(ErpDbContext db, WorkflowSignal signal, string error, StepLog? failure, CancellationToken ct) => db.InTransactionAsync(async () =>
    {
        var run = await db.Set<WorkflowRun>().AsNoTracking().FirstAsync(r => r.Id == signal.RunId, ct);
        var log = JsonNode.Parse(run.Log)!.AsArray();
        if (failure is not null) log.Add(JsonSerializer.SerializeToNode(failure, RecordBinder.Json));
        var (now, text, state) = (DateTime.UtcNow, log.ToJsonString(RecordBinder.Json), Received(run, signal));
        await db.Set<WorkflowRun>().Where(r => r.Id == run.Id).ExecuteUpdateAsync(u => u.SetProperty(r => r.Status, WorkflowRunStatus.Failed).SetProperty(r => r.FinishedAt, now).SetProperty(r => r.Error, error)
            .SetProperty(r => r.Log, text).SetProperty(r => r.State, state).SetProperty(r => r.BusyUntil, (DateTime?)null).SetProperty(r => r.Stamp, r => r.Stamp + 1), ct);
        TellParent(db, run, null, error);
        await db.SaveChangesAsync(ct);
    }, ct);

    /// <summary>Keeps what arrives while the run has stopped with an error in another branch.</summary>
    public static async Task KeepAsync(ErpDbContext db, WorkflowRun run, WorkflowSignal signal, CancellationToken ct)
    {
        var state = Received(run, signal);
        if (await db.Set<WorkflowRun>().Where(r => r.Id == run.Id && r.Stamp == run.Stamp && r.Status == WorkflowRunStatus.Failed).ExecuteUpdateAsync(u => u.SetProperty(r => r.State, state).SetProperty(r => r.Stamp, r => r.Stamp + 1), ct) == 0) throw new WorkflowBusyException();
    }

    private static string Received(WorkflowRun run, WorkflowSignal signal)
    {
        var s = JsonSerializer.Deserialize<WorkflowState>(run.State, RecordBinder.Json)!;
        s.Receive(signal);
        return JsonSerializer.Serialize(s, RecordBinder.Json);
    }

    public static async Task<List<Guid>> PeopleAsync(ErpDbContext db, Guid company, string target, CancellationToken ct)
    {
        var names = target.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var roles = names.Where(n => n.StartsWith("role:", StringComparison.OrdinalIgnoreCase)).Select(n => n[5..].Trim()).ToArray();
        var roleIds = await db.Set<Role>().Where(r => roles.Contains(r.Name)).Select(r => r.Id).ToListAsync(ct);
        var staff = names.Where(n => n.StartsWith("manager:", StringComparison.OrdinalIgnoreCase)).Select(n => n[8..].Trim().ToLowerInvariant()).ToArray();
        var managers = staff.Length == 0 ? [] : await db.Set<User>().AsNoTracking().Where(u => staff.Contains(u.UserName) && u.ManagerId != null).Select(u => u.ManagerId!.Value).ToListAsync(ct);
        var users = await db.Set<User>().AsNoTracking().Where(u => u.Active).Select(u => new { u.Id, u.UserName, u.RoleIds, u.DefaultCompanyId, u.CompanyIds }).ToListAsync(ct);
        return [.. users.Where(u => names.Contains(u.UserName, StringComparer.OrdinalIgnoreCase) || u.RoleIds.Any(roleIds.Contains) || managers.Contains(u.Id)).Where(u => u.DefaultCompanyId == company || u.CompanyIds.Count == 0 || u.CompanyIds.Contains(company)).Select(u => u.Id)];
    }

    /// <summary>One run per matching record for workflows that go through a list. Returns how many records matched the filter.</summary>
    public static async Task<(int Queued, int Found)> QueueEachAsync(IServiceProvider sp, WorkflowDefinition w, string type, Guid user, int depth, JsonObject payload, CancellationToken ct)
    {
        var db = sp.GetRequiredService<ErpDbContext>();
        var entities = sp.GetRequiredService<EntityService>();
        var page = await entities.ListAsync(w.Source!, new ListQuery { Filters = w.GetFilters(), Take = WorkflowService.MaxRecords, WithTotal = true }, ct);
        foreach (var r in page.Items)
        {
            var run = NewRun(w, SequentialId.Next(), type, user, depth, w.Source, (Guid)r["id"]!, payload);
            db.Add(run);
            Publish(db, run, null);
        }
        await db.SaveChangesAsync(ct);
        return (page.Items.Count, page.Total ?? page.Items.Count);
    }
}

public sealed class WorkflowService(ErpDbContext db, ErpContext ctx, TypeRegistry types, WorkflowChecker checker, WorkflowEngine engine, IServiceProvider sp)
{
    public const int MaxDepth = 5, MaxRecords = 500;

    public async Task<List<RunInfo>> RunsAsync(Guid? workflow, int take = 50, Guid? record = null, CancellationToken ct = default)
    {
        ctx.Require("platform.workflows.read");
        var runs = await db.Set<WorkflowRun>().AsNoTracking().Where(r => r.CompanyId == ctx.CompanyId && (workflow == null || r.WorkflowId == workflow) && (record == null || r.RecordId == record)).OrderByDescending(r => r.Id).Take(Math.Clamp(take, 1, 200))
            .Select(r => new { r.Id, r.WorkflowId, r.TriggerType, r.Status, r.At, r.FinishedAt, r.Error, r.Revision, r.RecordId, r.Log }).ToListAsync(ct);
        return [.. runs.Select(r => new RunInfo(r.Id, r.WorkflowId, r.TriggerType, r.Status, r.At, r.FinishedAt, r.Error, r.Revision, r.RecordId, JsonNode.Parse(r.Log)!))];
    }

    /// <summary>The latest runs about one record, with the names of their workflows.</summary>
    public async Task<List<(RunInfo Run, string Workflow)>> ForRecordAsync(Guid record, CancellationToken ct = default)
    {
        var runs = await RunsAsync(null, 20, record, ct);
        var ids = runs.Select(r => r.WorkflowId).Distinct().ToList();
        var names = await db.Set<WorkflowDefinition>().AsNoTracking().Where(w => ids.Contains(w.Id)).ToDictionaryAsync(w => w.Id, w => w.Name, ct);
        return [.. runs.Select(r => (r, names.GetValueOrDefault(r.WorkflowId) ?? ""))];
    }

    private async Task<WorkflowRun> LoadRunAsync(Guid id, CancellationToken ct) =>
        await db.Set<WorkflowRun>().AsNoTracking().FirstOrDefaultAsync(r => r.Id == id && r.CompanyId == ctx.CompanyId, ct) ?? throw new NotFoundException("Record was not found.");

    /// <summary>One run with the design it uses and the steps at which it waits.</summary>
    public async Task<RunInfo> RunAsync(Guid id, CancellationToken ct = default)
    {
        ctx.Require("platform.workflows.read");
        var r = await LoadRunAsync(id, ct);
        var state = JsonSerializer.Deserialize<WorkflowState>(r.State, RecordBinder.Json)!;
        return new(r.Id, r.WorkflowId, r.TriggerType, r.Status, r.At, r.FinishedAt, r.Error, r.Revision, r.RecordId, JsonNode.Parse(r.Log)!, JsonNode.Parse(r.Design), r.FinishedAt is null ? [.. state.Tokens.Select(t => t.Node).Distinct()] : []);
    }

    private async Task<WorkflowDefinition> LoadAsync(Guid id, CancellationToken ct) =>
        await db.Set<WorkflowDefinition>().AsNoTracking().FirstOrDefaultAsync(w => w.Id == id, ct) ?? throw new NotFoundException("Record was not found.");

    /// <summary>Starts a manual workflow. It uses the rights of the caller, not of the owner.</summary>
    public async Task<WorkflowResult> StartAsync(Guid id, Guid? record, JsonObject? input, CancellationToken ct = default)
    {
        ctx.Require("platform.workflows.run");
        var w = await LoadAsync(id, ct);
        if (w.Trigger != WorkflowTrigger.Manual || !w.Active) throw new BusinessRuleException("Only an active workflow that starts by hand can be started here.");
        var payload = Payload(w.GetDesign().Form, input);
        if (record is null && w.Source is { Length: > 0 })
        {
            var (queued, found) = await db.InTransactionAsync(() => WorkflowSignals.QueueEachAsync(sp, w, "manual", ctx.UserId, ctx.EventDepth, payload, ct), ct);
            return new(queued > 0, [new(w.Source, queued < found ? $"only the first {queued} of {found} records" : $"{queued} records")], null, WorkflowRunStatus.Queued);
        }
        var run = WorkflowSignals.NewRun(w, SequentialId.Next(), "manual", ctx.UserId, ctx.EventDepth, w.Source, record, payload);
        try { return await engine.RunAsync(run, true, null, ct); }
        catch (ErpException e) when (run.Stamp > 0)
        {
            if (!await db.Set<WorkflowRun>().AnyAsync(r => r.Id == run.Id, ct)) throw; // nothing was saved; otherwise a call was made and the run is kept
            await WorkflowSignals.FailAsync(db, new(run.Id), e.Message, engine.Failure, ct);
            return new(true, JsonSerializer.Deserialize<StepLog[]>((await LoadRunAsync(run.Id, ct)).Log, RecordBinder.Json)!, run.Id, WorkflowRunStatus.Failed, e.Message);
        }
    }

    private static JsonObject Payload(FormField[]? form, JsonObject? input)
    {
        var p = input?.DeepClone().AsObject() ?? [];
        if (form is { Length: > 0 }) foreach (var (k, v) in WorkflowDesign.Answers(form, p)) p[k] = v?.DeepClone();
        return p;
    }

    /// <summary>Runs all steps with the caller's rights and rolls everything back. Functions that change data and outside calls are not made.</summary>
    /// <param name="design">A design that is not published yet; the published one when null.</param>
    /// <param name="answers">Choice per task, by the id of the step.</param>
    public async Task<WorkflowResult> TryAsync(Guid id, Guid? record, JsonObject? input, WorkflowDesign? design = null, JsonObject? answers = null, CancellationToken ct = default)
    {
        ctx.Require("platform.workflows.update");
        var w = await LoadAsync(id, ct);
        if (design is null) design = w.GetDesign() is { Nodes.Length: > 0 } d ? d : WorkflowDesign.ParseDraft(w.Draft ?? "[]");
        return await TryAsync(w, design, record, input, answers, ct);
    }

    /// <summary>Tries a workflow that does not have to be saved.</summary>
    public async Task<WorkflowResult> TryAsync(WorkflowDefinition w, WorkflowDesign design, Guid? record, JsonObject? input, JsonObject? answers, CancellationToken ct = default)
    {
        ctx.Require("platform.workflows.update");
        if (checker.Check(design) is [var issue, ..]) throw issue.Cause ?? new ValidationException(issue.Message);
        var type = w.Trigger == WorkflowTrigger.Event ? TypeOf(w.EventPattern) : w.Source;
        if (record is null && w.Trigger != WorkflowTrigger.Event && type is { Length: > 0 })
            record = (await sp.GetRequiredService<EntityService>().ListAsync(type, new ListQuery { Filters = w.GetFilters(), Take = 1 }, ct)).Items.FirstOrDefault()?["id"] as Guid? ?? throw new BusinessRuleException("No record matches the filter.");
        var payload = input?.DeepClone().AsObject() ?? [];
        if (record is { } r) payload["id"] = r.ToString();
        return await engine.TryAsync(design, WorkflowEngine.NewState(w.Condition, types.Find(type ?? "")?.Key, record, payload), w.Trigger == WorkflowTrigger.Event ? w.EventPattern : w.Trigger.ToString().ToLowerInvariant(), answers, ct);
    }

    internal static string TypeOf(string eventType) => eventType.LastIndexOf('.') is > 0 and var dot ? eventType[..dot] : "";

    /// <summary>Mistakes in a design, in the language of the caller.</summary>
    public List<WorkflowIssue> Check(WorkflowDesign design)
    {
        ctx.Require("platform.workflows.read");
        var l = sp.GetRequiredService<Localizer>();
        return [.. checker.Check(design).Select(i => i.Cause is { } e ? i with { Message = l.Error(e) } : i)];
    }

    public async Task CancelAsync(Guid id, CancellationToken ct = default)
    {
        ctx.Require("platform.workflows.update");
        var r = await LoadRunAsync(id, ct);
        await db.InTransactionAsync(async () =>
        {
            var now = DateTime.UtcNow;
            if (await db.Set<WorkflowRun>().Where(x => x.Id == id && x.FinishedAt == null).ExecuteUpdateAsync(u => u.SetProperty(x => x.Status, WorkflowRunStatus.Cancelled).SetProperty(x => x.FinishedAt, now).SetProperty(x => x.Stamp, x => x.Stamp + 1), ct) == 0) throw new BusinessRuleException("This run has already ended.");
            await WorkflowSignals.CloseAsync(db, id, ct);
            WorkflowSignals.TellParent(db, r, null, "The workflow was cancelled.");
            await db.SaveChangesAsync(ct);
        }, ct);
        foreach (var child in await db.Set<WorkflowRun>().Where(x => x.ParentId == id && x.FinishedAt == null).Select(x => x.Id).ToListAsync(ct)) await CancelAsync(child, ct);
    }

    /// <summary>Continues a failed run from its last save point.</summary>
    public async Task RetryAsync(Guid id, CancellationToken ct = default)
    {
        ctx.Require("platform.workflows.update");
        var r = await LoadRunAsync(id, ct);
        await db.InTransactionAsync(async () =>
        {
            if (await db.Set<WorkflowRun>().Where(x => x.Id == id && x.Status == WorkflowRunStatus.Failed).ExecuteUpdateAsync(u => u.SetProperty(x => x.Status, WorkflowRunStatus.Queued).SetProperty(x => x.FinishedAt, (DateTime?)null).SetProperty(x => x.Error, (string?)null).SetProperty(x => x.BusyUntil, (DateTime?)null), ct) == 0) throw new BusinessRuleException("Only a failed run can be continued.");
            WorkflowSignals.Publish(db, r, null);
            await db.SaveChangesAsync(ct);
        }, ct);
    }

    private static readonly Lazy<string[]> DesignerTexts = new(() =>
    {
        using var s = typeof(WorkflowService).Assembly.GetManifestResourceStream("designer-texts.json")!;
        return JsonSerializer.Deserialize<string[]>(s)!;
    });

    /// <summary>What the designer offers: types with their fields, functions, events, people, reports, connections and other workflows.</summary>
    public async Task<JsonNode> CatalogAsync(CancellationToken ct = default)
    {
        ctx.Require("platform.workflows.read");
        var l = sp.GetRequiredService<Localizer>();
        var conversions = sp.GetServices<DocumentConversion>().ToArray();
        return JsonSerializer.SerializeToNode(new
        {
            texts = DesignerTexts.Value.Select(t => (Text: t, Found: l[t])).Where(t => !t.Found.ResourceNotFound).ToDictionary(t => t.Text, t => t.Found.Value),
            types = types.All.Where(t => ctx.Can(t.Permission("read"))).Select(t => new
            {
                t.Key, title = l[t.Meta.Title].Value, document = t.IsDocument, create = !t.Meta.ReadOnly && ctx.Can(t.Permission("create")), update = !t.Meta.ReadOnly && ctx.Can(t.Permission("update")), lines = t.IsDocument,
                convertsTo = conversions.Where(c => c.From == t.Key).Select(c => c.To),
                fields = t.Fields.Select(f => new { f.Name, title = l[f.Meta.Label].Value, readOnly = f.Meta.ReadOnly })
            }).OrderBy(t => t.title),
            functions = sp.GetRequiredService<FunctionService>().List().Select(f => new { f.Key, title = l[f.Title].Value, f.Description, f.ReadOnly, f.Input, f.Output }),
            events = sp.GetRequiredService<DevelopmentService>().EventNames(),
            roles = await db.Set<Role>().OrderBy(r => r.Name).Select(r => r.Name).ToListAsync(ct),
            users = await db.Set<User>().Where(u => u.Active).OrderBy(u => u.UserName).Select(u => new { u.UserName, u.DisplayName }).Take(500).ToListAsync(ct),
            reports = sp.GetServices<IReportProvider>().Where(r => ctx.Can(r.Permission)).Select(r => new { r.Key, title = l[r.Title].Value }).OrderBy(r => r.title),
            connections = ctx.Can(Connection.Use) ? await db.Set<Connection>().Where(c => c.Active).OrderBy(c => c.Name).Select(c => new { c.Code, c.Name, c.BaseUrl }).ToListAsync(ct) : [],
            workflows = await db.Set<WorkflowDefinition>().Where(w => w.Active && w.Trigger == WorkflowTrigger.Manual).OrderBy(w => w.Name).Select(w => new { w.Code, w.Name }).ToListAsync(ct)
        }, RecordBinder.Json)!;
    }
}

/// <summary>Tasks of the signed-in person.</summary>
public sealed class WorkflowTaskService(ErpDbContext db, ErpContext ctx)
{
    public async Task<List<TaskInfo>> MineAsync(bool done = false, CancellationToken ct = default)
    {
        var me = ctx.UserId;
        var tasks = await db.Set<WorkflowTask>().AsNoTracking()
            .Where(t => t.CompanyId == ctx.CompanyId && db.Set<WorkflowAssignment>().Any(a => a.TaskId == t.Id && a.UserId == me && (done || a.AnsweredAt == null)) && (done ? t.Status != WorkflowTaskStatus.Open : t.Status == WorkflowTaskStatus.Open))
            .OrderByDescending(t => t.Id).Take(200).ToListAsync(ct);
        return await InfoAsync(tasks, ct);
    }

    public Task<int> CountAsync(CancellationToken ct = default) => db.Set<WorkflowTask>().CountAsync(t => t.CompanyId == ctx.CompanyId && t.Status == WorkflowTaskStatus.Open && db.Set<WorkflowAssignment>().Any(a => a.TaskId == t.Id && a.UserId == ctx.UserId && a.AnsweredAt == null), ct);

    /// <summary>User names a task can be handed over to.</summary>
    public async Task<string[]> PeopleAsync(CancellationToken ct = default) => [.. (await db.Set<User>().AsNoTracking().Where(u => u.Active && u.Id != ctx.UserId).OrderBy(u => u.UserName).Select(u => new { u.UserName, u.DefaultCompanyId, u.CompanyIds }).ToListAsync(ct))
        .Where(u => u.DefaultCompanyId == ctx.CompanyId || u.CompanyIds.Count == 0 || u.CompanyIds.Contains(ctx.CompanyId)).Select(u => u.UserName)];

    /// <summary>A task, for the people it was given to and for those who may read workflows.</summary>
    public async Task<TaskInfo> GetAsync(Guid id, CancellationToken ct = default)
    {
        var t = await db.Set<WorkflowTask>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == ctx.CompanyId, ct);
        if (t is null || !ctx.Can("platform.workflows.read") && !await db.Set<WorkflowAssignment>().AnyAsync(a => a.TaskId == id && a.UserId == ctx.UserId, ct)) throw new NotFoundException("Record was not found.");
        return (await InfoAsync([t], ct))[0];
    }

    private async Task<List<TaskInfo>> InfoAsync(List<WorkflowTask> tasks, CancellationToken ct)
    {
        var (ids, flows) = (tasks.Select(t => t.Id).ToList(), tasks.Select(t => t.WorkflowId).Distinct().ToList());
        var names = await db.Set<WorkflowDefinition>().Where(w => flows.Contains(w.Id)).ToDictionaryAsync(w => w.Id, w => w.Name, ct);
        var people = (await (from a in db.Set<WorkflowAssignment>() where ids.Contains(a.TaskId) join u in db.Set<User>() on a.UserId equals u.Id orderby a.Id select new { a.TaskId, u.DisplayName, u.UserName, a.Answer, a.Comment, a.AnsweredAt, a.From }).ToListAsync(ct)).ToLookup(a => a.TaskId);
        return [.. tasks.Select(t => new TaskInfo(t.Id, t.Title, t.Text, t.Href, [.. t.Choices], t.Form is null ? [] : WorkflowDesign.Fields(JsonNode.Parse(t.Form)), names.GetValueOrDefault(t.WorkflowId, ""), t.At, t.DueAt, t.Status,
            [.. people[t.Id].Select(p => new TaskPerson(p.DisplayName.Length > 0 ? p.DisplayName : p.UserName, p.Answer, p.Comment, p.AnsweredAt, p.From))]))];
    }

    private async Task<(WorkflowTask Task, WorkflowAssignment Mine)> LoadAsync(Guid id, CancellationToken ct)
    {
        var mine = await db.Set<WorkflowAssignment>().FirstOrDefaultAsync(a => a.TaskId == id && a.UserId == ctx.UserId, ct);
        if (mine is null || await db.Set<WorkflowTask>().FirstOrDefaultAsync(t => t.Id == id && t.CompanyId == ctx.CompanyId, ct) is not { } task) throw new NotFoundException("Record was not found.");
        if (task.Status != WorkflowTaskStatus.Open || mine.AnsweredAt is not null) throw new BusinessRuleException("This task has already been done.");
        return (task, mine);
    }

    public Task AnswerAsync(Guid id, string choice, JsonObject? values, string? comment, CancellationToken ct = default) => db.InTransactionAsync(async () =>
    {
        var (task, mine) = await LoadAsync(id, ct);
        if (!task.Choices.Contains(choice)) throw new ValidationException($"'{choice}' is not one of the choices.");
        if (comment?.Length > 4000) throw new ValidationException("Comment must have 1 to 4000 characters.");
        // A refusal should not fail because a field for the other case is empty.
        var form = WorkflowDesign.Fields(task.Form is null ? null : JsonNode.Parse(task.Form));
        var output = WorkflowDesign.Answers(choice == task.Choices[0] ? form : [.. form.Select(f => f with { Required = false })], values);
        (mine.Answer, mine.Comment, mine.AnsweredAt) = (choice, string.IsNullOrWhiteSpace(comment) ? null : comment.Trim(), DateTime.UtcNow);
        await db.SaveChangesAsync(ct);
        if (task.All && choice == task.Choices[0] && await db.Set<WorkflowAssignment>().AnyAsync(a => a.TaskId == id && a.AnsweredAt == null, ct)) return;
        // Deleting the wait decides who ends the task when two people answer at the same moment.
        if (await db.Set<WorkflowWait>().Where(w => w.Id == task.WaitId).ExecuteDeleteAsync(ct) == 0) throw new BusinessRuleException("This task has already been done.");
        task.Status = WorkflowTaskStatus.Done;
        (output["choice"], output["comment"], output["by"]) = (choice, mine.Comment, ctx.UserName);
        db.Publish(InternalEvents.Workflow, new WorkflowSignal(task.RunId, task.WaitId, choice, output), 0);
        await db.SaveChangesAsync(ct);
    }, ct);

    /// <summary>Hands the task to someone else, who then answers in their own name.</summary>
    public Task DelegateAsync(Guid id, string userName, CancellationToken ct = default) => db.InTransactionAsync(async () =>
    {
        var (task, mine) = await LoadAsync(id, ct);
        var to = (await WorkflowSignals.PeopleAsync(db, ctx.CompanyId, userName.StartsWith("role:", StringComparison.OrdinalIgnoreCase) ? "" : userName, ct)).FirstOrDefault();
        if (to == Guid.Empty || to == ctx.UserId) throw new ValidationException("Choose another active person of this company.");
        if (await db.Set<WorkflowAssignment>().AnyAsync(a => a.TaskId == id && a.UserId == to, ct)) throw new ValidationException("This person already has the task.");
        db.Remove(mine);
        db.Add(new WorkflowAssignment { TaskId = id, UserId = to, From = ctx.DisplayName });
        Notifications.Add(db, to, task.Title, "/tasks/" + id);
        await db.SaveChangesAsync(ct);
    }, ct);
}

/// <summary>Turns an event into one queued run per matching workflow, so a failing workflow is retried without repeating the others, and continues runs that wait for it.</summary>
public sealed class WorkflowTriggers(ErpDbContext db) : IEventHandler
{
    public bool Handles(string eventType) => !eventType.StartsWith(InternalEvents.Prefix);

    public async Task HandleAsync(ErpEvent e, CancellationToken ct)
    {
        var payload = JsonNode.Parse(e.Payload) as JsonObject ?? [];
        var all = await db.Set<WorkflowDefinition>().AsNoTracking().Where(w => w.Active && w.Trigger == WorkflowTrigger.Event).OrderBy(w => w.Id).ToListAsync(ct);
        foreach (var w in all.Where(w => OutboxDispatcher.Matches(w.EventPattern, e.Type)))
            if (!await db.Set<WorkflowRun>().AnyAsync(r => r.WorkflowId == w.Id && r.TriggerId == e.Id, ct))
                await QueueAsync(db, w, e.Id, e.Type, payload, e.Depth, ct);
        var type = e.Type.ToLowerInvariant();
        foreach (var w in await db.Set<WorkflowWait>().AsNoTracking().Where(w => w.CompanyId == e.CompanyId && w.EventType == type).ToListAsync(ct))
            if (w.MatchField is null || string.Equals(payload[w.MatchField]?.ToString(), w.MatchValue, StringComparison.OrdinalIgnoreCase))
                await ContinueAsync(db, w, WorkflowDesign.Next, payload, ct);
    }

    public static Task<bool> ContinueAsync(ErpDbContext db, WorkflowWait w, string? port, JsonObject? output, CancellationToken ct) => db.InTransactionAsync(async () =>
    {
        if (await db.Set<WorkflowWait>().Where(x => x.Id == w.Id).ExecuteDeleteAsync(ct) == 0) return false;
        if (port == WorkflowDesign.Expired) await db.Set<WorkflowTask>().Where(t => t.WaitId == w.Id && t.Status == WorkflowTaskStatus.Open).ExecuteUpdateAsync(u => u.SetProperty(t => t.Status, WorkflowTaskStatus.Closed), ct);
        db.Publish(InternalEvents.Workflow, new WorkflowSignal(w.RunId, w.Id, port, output), 0);
        await db.SaveChangesAsync(ct);
        return true;
    }, ct);

    public static async Task<Guid> QueueAsync(ErpDbContext db, WorkflowDefinition w, Guid trigger, string type, JsonObject payload, int depth, CancellationToken ct)
    {
        var record = w.Trigger == WorkflowTrigger.Event && Guid.TryParse(payload["id"]?.ToString(), out var g) ? g : (Guid?)null;
        var run = WorkflowSignals.NewRun(w, trigger, type, w.OwnerId, depth, w.Trigger == WorkflowTrigger.Event ? WorkflowService.TypeOf(type) : w.Source, record, payload);
        db.Add(run);
        if (depth >= WorkflowService.MaxDepth) (run.Status, run.FinishedAt, run.Error) = (WorkflowRunStatus.Failed, DateTime.UtcNow, "Workflows started each other too many times.");
        else WorkflowSignals.Publish(db, run, null);
        await db.SaveChangesAsync(ct);
        return run.Id;
    }
}

/// <summary>Continues runs whose time has come and reminds people of their tasks. Called by the scheduler.</summary>
public static class WorkflowClock
{
    private const int Batch = 200;

    /// <summary>Works in batches until nothing is due any more, for at most 50 seconds, so many runs that wait for the same moment do not fall behind.</summary>
    public static async Task<int> TickAsync(ErpScopeFactory scopes, DateTime now, CancellationToken ct)
    {
        var (total, clock) = (0, System.Diagnostics.Stopwatch.StartNew());
        while (true)
        {
            var (done, more) = await OnceAsync(scopes, now, ct);
            total += done;
            if (!more || done == 0 || clock.Elapsed > TimeSpan.FromSeconds(50)) return total;
        }
    }

    private static async Task<(int Done, bool More)> OnceAsync(ErpScopeFactory scopes, DateTime now, CancellationToken ct)
    {
        List<WorkflowWait> due; List<WorkflowTask> tasks; List<WorkflowRun> stuck;
        await using (var scope = scopes.CreateSystem())
        {
            var db = scope.ServiceProvider.GetRequiredService<ErpDbContext>();
            due = await db.Set<WorkflowWait>().IgnoreQueryFilters().AsNoTracking().Where(w => w.DueAt <= now).OrderBy(w => w.DueAt).Take(Batch).ToListAsync(ct);
            tasks = await db.Set<WorkflowTask>().IgnoreQueryFilters().AsNoTracking().Where(t => t.Status == WorkflowTaskStatus.Open && (t.RemindAt <= now || t.EscalateAt <= now)).OrderBy(t => t.Id).Take(Batch).ToListAsync(ct);
            stuck = await db.Set<WorkflowRun>().IgnoreQueryFilters().AsNoTracking().Where(r => r.FinishedAt == null && r.BusyUntil <= now).Take(Batch).ToListAsync(ct);
        }
        var done = 0;
        foreach (var r in stuck) // the process that made the call has gone
        {
            await using var scope = scopes.CreateSystem(r.TenantId, r.CompanyId);
            var db = scope.ServiceProvider.GetRequiredService<ErpDbContext>();
            done += await db.InTransactionAsync(async () =>
            {
                if (await db.Set<WorkflowRun>().Where(x => x.Id == r.Id && x.BusyUntil == r.BusyUntil).ExecuteUpdateAsync(u => u.SetProperty(x => x.BusyUntil, (DateTime?)null), ct) == 0) return 0;
                WorkflowSignals.Publish(db, r, null);
                await db.SaveChangesAsync(ct);
                return 1;
            }, ct);
        }
        foreach (var w in due)
        {
            await using var scope = scopes.CreateSystem(w.TenantId, w.CompanyId);
            if (await WorkflowTriggers.ContinueAsync(scope.ServiceProvider.GetRequiredService<ErpDbContext>(), w, w.Port, null, ct)) done++;
        }
        foreach (var t in tasks)
        {
            await using var scope = scopes.CreateSystem(t.TenantId, t.CompanyId);
            var db = scope.ServiceProvider.GetRequiredService<ErpDbContext>();
            done += await db.InTransactionAsync(async () =>
            {
                var next = t.RemindAt <= now && t.RemindEvery is { } every ? now.AddMinutes(every) : t.RemindAt;
                var escalate = t.EscalateAt <= now;
                // Claim: with two workers only one moves the times.
                if (await db.Set<WorkflowTask>().Where(x => x.Id == t.Id && x.Status == WorkflowTaskStatus.Open && x.RemindAt == t.RemindAt && x.EscalateAt == t.EscalateAt)
                    .ExecuteUpdateAsync(u => u.SetProperty(x => x.RemindAt, next).SetProperty(x => x.EscalateAt, escalate ? null : t.EscalateAt), ct) == 0) return 0;
                var open = await db.Set<WorkflowAssignment>().Where(a => a.TaskId == t.Id).ToListAsync(ct);
                if (t.RemindAt <= now) foreach (var a in open.Where(a => a.AnsweredAt is null)) Notifications.Add(db, a.UserId, t.Title, "/tasks/" + t.Id);
                if (escalate)
                    foreach (var p in (await WorkflowSignals.PeopleAsync(db, t.CompanyId, t.EscalateTo ?? "", ct)).Where(p => open.All(a => a.UserId != p)))
                    {
                        db.Add(new WorkflowAssignment { TaskId = t.Id, UserId = p });
                        Notifications.Add(db, p, t.Title, "/tasks/" + t.Id);
                    }
                await db.SaveChangesAsync(ct);
                return 1;
            }, ct);
        }
        return (done, due.Count == Batch || tasks.Count == Batch || stuck.Count == Batch);
    }
}

public sealed class WorkflowRunner(ErpDbContext db, AuthService auth, ErpScopeFactory scopes, ILogger<WorkflowRunner> log) : IEventHandler
{
    public bool Handles(string eventType) => eventType == InternalEvents.Workflow;

    public async Task HandleAsync(ErpEvent e, CancellationToken ct)
    {
        var signal = JsonSerializer.Deserialize<WorkflowSignal>(e.Payload, JsonSerializerOptions.Web)!;
        if (await db.Set<WorkflowRun>().AsNoTracking().FirstOrDefaultAsync(r => r.Id == signal.RunId, ct) is not { } run) return;
        if (run.Status == WorkflowRunStatus.Failed && signal.WaitId is not null) { await WorkflowSignals.KeepAsync(db, run, signal, ct); return; }
        if (run.FinishedAt is not null) return;
        if (run.BusyUntil > DateTime.UtcNow) throw new WorkflowBusyException();
        if (signal.WaitId is null && run.Status == WorkflowRunStatus.Waiting) return; // the start was delivered twice
        var w = await db.Set<WorkflowDefinition>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == run.WorkflowId, ct);
        if (w is null || await auth.ContextOfAsync(run.UserId, run.CompanyId, ct) is not { } who || who.CompanyId != run.CompanyId) { await WorkflowSignals.FailAsync(db, signal, "The owner of the workflow is no longer active.", null, ct); return; }
        (who.EventDepth, who.Channel) = (run.Depth + 1, "workflow");
        await using var scope = scopes.Create(who);
        try
        {
            if (run.TriggerType == "schedule" && run.RecordId is null && w.Source is { Length: > 0 }) { await ExpandAsync(scope.ServiceProvider, w, run, ct); return; }
            await scope.ServiceProvider.GetRequiredService<WorkflowEngine>().RunAsync(run, false, signal, ct);
        }
        catch (ErpException x)
        {
            // Trying again will not help: record it and tell the owner.
            await WorkflowSignals.FailAsync(db, signal, x.Message, scope.ServiceProvider.GetRequiredService<WorkflowEngine>().Failure, ct);
            Notifications.Add(db, w.OwnerId, $"{w.Name}: {scope.ServiceProvider.GetRequiredService<Localizer>().Error(x)}", $"/workflows/{w.Id}?run={run.Id}");
            await db.SaveChangesAsync(ct);
        }
        catch (Exception x) when (x is not OperationCanceledException and not WorkflowBusyException)
        {
            log.LogWarning(x, "Workflow {Code} will be tried again", w.Code);
            await db.Set<WorkflowRun>().Where(r => r.Id == run.Id).ExecuteUpdateAsync(u => u.SetProperty(r => r.Error, x.Message).SetProperty(r => r.BusyUntil, (DateTime?)null), ct);
            throw;
        }
    }

    private static async Task ExpandAsync(IServiceProvider sp, WorkflowDefinition w, WorkflowRun run, CancellationToken ct)
    {
        var scoped = sp.GetRequiredService<ErpDbContext>();
        await scoped.InTransactionAsync(async () =>
        {
            var now = DateTime.UtcNow;
            if (await scoped.Set<WorkflowRun>().Where(r => r.Id == run.Id && r.FinishedAt == null).ExecuteUpdateAsync(u => u.SetProperty(r => r.Status, WorkflowRunStatus.Done).SetProperty(r => r.FinishedAt, now), ct) == 0) return;
            var (queued, found) = await WorkflowSignals.QueueEachAsync(sp, w, "schedule", run.UserId, run.Depth, [], ct);
            var text = JsonSerializer.Serialize(new[] { new StepLog(w.Source!, queued < found ? $"only the first {queued} of {found} records" : $"{queued} records") }, RecordBinder.Json);
            await scoped.Set<WorkflowRun>().Where(r => r.Id == run.Id).ExecuteUpdateAsync(u => u.SetProperty(r => r.Log, text).SetProperty(r => r.Status, queued == 0 ? WorkflowRunStatus.Skipped : WorkflowRunStatus.Done), ct);
        }, ct);
    }
}
