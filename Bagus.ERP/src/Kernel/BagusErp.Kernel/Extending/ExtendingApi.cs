using System.Text.Json.Nodes;
using BagusErp.Abstractions;
using BagusErp.Kernel.Metadata;
using BagusErp.Kernel.Platform;
using BagusErp.Kernel.Plugins;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace BagusErp.Kernel.Extending;

public sealed record WorkflowRequest(Guid? RecordId = null, JsonObject? Input = null);

public static class ExtendingApi
{
    public static void MapExtending(this RouteGroupBuilder api)
    {
        var f = api.MapGroup("/functions").WithTags("Functions");
        f.MapGet("/", (FunctionService s) => Results.Json(s.List(), RecordBinder.Json)).WithSummary("Functions the caller may use, with the JSON schema of their input and output");
        f.MapPost("/{key}", async (FunctionService s, string key, JsonObject? input, CancellationToken ct) => Results.Json(await s.InvokeAsync(key, input, ct), RecordBinder.Json)).WithSummary("Call a function");

        var w = api.MapGroup("/workflows").WithTags("Workflows");
        w.MapGet("/runs", (WorkflowService s, Guid? workflowId, int? take, CancellationToken ct) => s.RunsAsync(workflowId, take ?? 50, ct)).WithSummary("Latest runs");
        w.MapPost("/{id:guid}/start", (WorkflowService s, Guid id, WorkflowRequest? r, CancellationToken ct) => s.StartAsync(id, r?.RecordId, r?.Input, ct)).WithSummary("Start a manual workflow with the rights of the caller");
        w.MapPost("/{id:guid}/try", (WorkflowService s, Guid id, WorkflowRequest? r, CancellationToken ct) => s.TryAsync(id, r?.RecordId, r?.Input, ct)).WithSummary("Run the steps and roll everything back");

        var d = api.MapGroup("/development").WithTags("Development");
        d.MapGet("/site", (DevelopmentService s, CancellationToken ct) => s.SiteAsync(ct)).WithSummary("Version, modules and health of this site");
        d.MapGet("/extensions", (DevelopmentService s, CancellationToken ct) => s.ExtensionsAsync(ct)).WithSummary("Functions, workflows, reports, pages, web parts and custom fields");
        d.MapGet("/event-names", (DevelopmentService s, ErpContext c) => { c.Require(DevelopmentService.Read); return s.EventNames(); }).WithSummary("Event names for webhooks and workflows");
        d.MapGet("/events", async (DevelopmentService s, string? status, string? type, int? take, CancellationToken ct) =>
            Results.Json(await s.EventsAsync(string.IsNullOrEmpty(status) ? null : Enum.TryParse<OutboxStatus>(status, true, out var x) ? x : throw new ValidationException($"Unknown status '{status}'."), type, take ?? 50, ct), RecordBinder.Json)).WithSummary("Latest events in the outbox");
        d.MapPost("/events/{id:guid}/retry", async (DevelopmentService s, Guid id, CancellationToken ct) => { await s.RetryAsync(id, ct); return Results.Accepted(); }).WithSummary("Deliver a failed event again");

        var p = api.MapGroup("/plugins").WithTags("Plugins");
        p.MapGet("/", (PluginStore s) => s.List()).WithSummary("Installed and staged plugins");
        p.MapPost("/{name}", async (PluginStore s, string name, IFormFile file, CancellationToken ct) => { await using var data = file.OpenReadStream(); return await s.StageAsync(name, data, ct); }).WithSummary("Stage a plugin (zip of the publish folder) for the next start");
        p.MapPost("/{name}/rollback", async (PluginStore s, string name, CancellationToken ct) => { await s.RollbackAsync(name, ct); return Results.Accepted(); }).WithSummary("Stage the previous version");
        p.MapDelete("/{name}", async (PluginStore s, string name, CancellationToken ct) => { await s.RemoveAsync(name, ct); return Results.Accepted(); }).WithSummary("Take a plugin out at the next start");
        p.MapPost("/restart", (PluginStore s) => { s.Restart(); return Results.Accepted(); }).WithSummary("Stop the host so that its service manager starts it again");
    }
}
