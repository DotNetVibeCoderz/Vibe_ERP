using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using BagusErp.Abstractions;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Metadata;
using BagusErp.Kernel.Platform;
using BagusErp.Kernel.Plugins;
using BagusErp.Kernel.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace BagusErp.Kernel.Extending;

public sealed record WorkflowRequest(Guid? RecordId = null, JsonObject? Input = null, JsonObject? Design = null, JsonObject? Answers = null);
public sealed record WorkflowTrial(WorkflowDefinition Workflow, Guid? RecordId = null, JsonObject? Input = null, JsonObject? Answers = null);
public sealed record TaskAnswer(string Choice, JsonObject? Values = null, string? Comment = null);
public sealed record TaskDelegation(string UserName);

public static class ExtendingApi
{
    public static void MapExtending(this RouteGroupBuilder api)
    {
        var f = api.MapGroup("/functions").WithTags("Functions");
        f.MapGet("/", (FunctionService s) => Results.Json(s.List(), RecordBinder.Json)).WithSummary("Functions the caller may use, with the JSON schema of their input and output");
        f.MapPost("/{key}", async (FunctionService s, string key, JsonObject? input, CancellationToken ct) => Results.Json(await s.InvokeAsync(key, input, ct), RecordBinder.Json)).WithSummary("Call a function");

        var w = api.MapGroup("/workflows").WithTags("Workflows");
        w.MapGet("/runs", async (WorkflowService s, Guid? workflowId, Guid? recordId, int? take, CancellationToken ct) => Results.Json(await s.RunsAsync(workflowId, take ?? 50, recordId, ct), RecordBinder.Json)).WithSummary("Latest runs");
        w.MapGet("/runs/{id:guid}", async (WorkflowService s, Guid id, CancellationToken ct) => Results.Json(await s.RunAsync(id, ct), RecordBinder.Json)).WithSummary("One run: its steps, values, design and the steps at which it waits");
        w.MapPost("/runs/{id:guid}/retry", async (WorkflowService s, Guid id, CancellationToken ct) => { await s.RetryAsync(id, ct); return Results.Accepted(); }).WithSummary("Continue a failed run from its last save point");
        w.MapPost("/runs/{id:guid}/cancel", async (WorkflowService s, Guid id, CancellationToken ct) => { await s.CancelAsync(id, ct); return Results.Accepted(); }).WithSummary("End a run that is waiting");
        w.MapPost("/{id:guid}/start", async (WorkflowService s, Guid id, WorkflowRequest? r, CancellationToken ct) => Results.Json(await s.StartAsync(id, r?.RecordId, r?.Input, ct), RecordBinder.Json)).WithSummary("Start a manual workflow with the rights of the caller");
        w.MapPost("/{id:guid}/try", async (WorkflowService s, Guid id, WorkflowRequest? r, CancellationToken ct) => Results.Json(await s.TryAsync(id, r?.RecordId, r?.Input, r?.Design is { } d ? WorkflowDesign.Parse(d.ToJsonString()) : null, r?.Answers, ct), RecordBinder.Json)).WithSummary("Run the steps and roll everything back. With a design it tries that one instead of the published one");
        w.MapPost("/try", async (WorkflowService s, WorkflowTrial r, CancellationToken ct) => Results.Json(await s.TryAsync(r.Workflow, WorkflowDesign.Parse(r.Workflow.Steps), r.RecordId, r.Input, r.Answers, ct), RecordBinder.Json)).WithSummary("Try a workflow that is not saved");
        w.MapPost("/check", (WorkflowService s, System.Text.Json.JsonElement design) => Results.Json(s.Check(WorkflowDesign.Parse(design.GetRawText())), RecordBinder.Json)).WithSummary("Mistakes in a design");
        w.MapGet("/catalog", async (WorkflowService s, CancellationToken ct) => Results.Json(await s.CatalogAsync(ct), RecordBinder.Json)).WithSummary("Types, functions, events, people, reports and connections for a designer");
        w.MapGet("/templates", () => Results.Json(WorkflowTemplates.All, RecordBinder.Json)).WithSummary("Ready-made workflows");

        var t = api.MapGroup("/workflow-tasks").WithTags("Workflow tasks");
        t.MapGet("/", async (WorkflowTaskService s, bool? done, CancellationToken ct) => Results.Json(await s.MineAsync(done ?? false, ct), RecordBinder.Json)).WithSummary("Tasks of the caller");
        t.MapGet("/{id:guid}", async (WorkflowTaskService s, Guid id, CancellationToken ct) => Results.Json(await s.GetAsync(id, ct), RecordBinder.Json)).WithSummary("One task");
        t.MapPost("/{id:guid}/answer", async (WorkflowTaskService s, Guid id, TaskAnswer a, CancellationToken ct) => { await s.AnswerAsync(id, a.Choice, a.Values, a.Comment, ct); return Results.Accepted(); }).WithSummary("Answer a task; the workflow then goes on");
        t.MapPost("/{id:guid}/delegate", async (WorkflowTaskService s, Guid id, TaskDelegation a, CancellationToken ct) => { await s.DelegateAsync(id, a.UserName, ct); return Results.Accepted(); }).WithSummary("Hand a task to someone else");

        var d = api.MapGroup("/development").WithTags("Development");
        d.MapGet("/site", (DevelopmentService s, CancellationToken ct) => s.SiteAsync(ct)).WithSummary("Version, modules and health of this site");
        d.MapGet("/extensions", (DevelopmentService s, CancellationToken ct) => s.ExtensionsAsync(ct)).WithSummary("Functions, workflows, reports, pages, web parts and custom fields");
        d.MapGet("/event-names", (DevelopmentService s, ErpContext c) => { c.Require(DevelopmentService.Read); return s.EventNames(); }).WithSummary("Event names for webhooks and workflows");
        d.MapGet("/events", async (DevelopmentService s, string? status, string? type, int? take, CancellationToken ct) =>
            Results.Json(await s.EventsAsync(string.IsNullOrEmpty(status) ? null : Enum.TryParse<OutboxStatus>(status, true, out var x) ? x : throw new ValidationException($"Unknown status '{status}'."), type, take ?? 50, ct), RecordBinder.Json)).WithSummary("Latest events in the outbox");
        d.MapPost("/events/{id:guid}/retry", async (DevelopmentService s, Guid id, CancellationToken ct) => { await s.RetryAsync(id, ct); return Results.Accepted(); }).WithSummary("Deliver a failed event again");

        var p = api.MapGroup("/plugins").WithTags("Plugins");
        p.MapGet("/", (PluginStore s) => s.List()).WithSummary("Installed and staged plugins");
        p.MapGet("/catalog", (PluginCatalog c, CancellationToken ct) => c.ListAsync(ct)).WithSummary("Plugins offered by the catalogue, with their state here");
        p.MapPost("/catalog/{name}", (PluginCatalog c, string name, CancellationToken ct) => c.InstallAsync(name, ct)).WithSummary("Download a plugin of the catalogue and stage it for the next start");
        p.MapPost("/{name}", async (PluginStore s, string name, IFormFile file, CancellationToken ct) => { await using var data = file.OpenReadStream(); return await s.StageAsync(name, data, ct); }).WithSummary("Stage a plugin (zip of the publish folder) for the next start");
        p.MapPost("/{name}/rollback", async (PluginStore s, string name, CancellationToken ct) => { await s.RollbackAsync(name, ct); return Results.Accepted(); }).WithSummary("Stage the previous version");
        p.MapDelete("/{name}", async (PluginStore s, string name, CancellationToken ct) => { await s.RemoveAsync(name, ct); return Results.Accepted(); }).WithSummary("Take a plugin out at the next start");
        p.MapPost("/restart", (PluginStore s) => { s.Restart(); return Results.Accepted(); }).WithSummary("Stop the host so that its service manager starts it again");
    }

    /// <summary>Lets another system start a workflow. The key in the address is the only credential, so it starts this one workflow and tells nothing.</summary>
    public static void MapWorkflowHooks(this IEndpointRouteBuilder app) => app.MapPost("/api/v1/hooks/{key}", async (HttpContext http, string key, ErpScopeFactory scopes, CancellationToken ct) =>
    {
        const int max = 256 * 1024;
        if (key.Length is < 32 or > 64) return Results.NotFound();
        var body = new MemoryStream();
        var buffer = new byte[8192];
        for (int n; (n = await http.Request.Body.ReadAsync(buffer, ct)) > 0;) { body.Write(buffer, 0, n); if (body.Length > max) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge); }
        JsonNode? json;
        try { json = body.Length == 0 ? new JsonObject() : JsonNode.Parse(body.ToArray()); } catch (System.Text.Json.JsonException) { return Results.Problem("Send JSON.", statusCode: 400); }
        WorkflowDefinition? w;
        await using (var all = scopes.CreateSystem())
            w = await all.ServiceProvider.GetRequiredService<ErpDbContext>().Set<WorkflowDefinition>().IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(x => x.HookKey == key && x.Active && x.Trigger == WorkflowTrigger.Webhook, ct);
        if (w is null) return Results.NotFound();
        await using var scope = scopes.CreateSystem(w.TenantId, w.CompanyId);
        var db = scope.ServiceProvider.GetRequiredService<ErpDbContext>();
        // A sender that repeats a delivery sends the same key again; it then starts nothing.
        var trigger = http.Request.Headers["Idempotency-Key"].ToString() is { Length: > 0 } repeat ? new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(repeat)).AsSpan(0, 16)) : SequentialId.Next();
        if (await db.Set<WorkflowRun>().Where(r => r.WorkflowId == w.Id && r.TriggerId == trigger).Select(r => (Guid?)r.Id).FirstOrDefaultAsync(ct) is { } known) return Results.Accepted(null, new { runId = known });
        return Results.Accepted(null, new { runId = await WorkflowTriggers.QueueAsync(db, w, trigger, "webhook", json as JsonObject ?? new JsonObject { ["items"] = json }, 0, ct) });
    }).AllowAnonymous().DisableAntiforgery().WithTags("Workflows").WithSummary("Start a webhook workflow");
}
