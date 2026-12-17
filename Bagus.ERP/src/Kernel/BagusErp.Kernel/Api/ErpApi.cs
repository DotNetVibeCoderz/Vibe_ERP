using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using BagusErp.Abstractions;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Documents;
using BagusErp.Kernel.Email;
using BagusErp.Kernel.Extending;
using BagusErp.Kernel.Metadata;
using BagusErp.Kernel.Platform;
using BagusErp.Kernel.Reporting;
using BagusErp.Kernel.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace BagusErp.Kernel.Api;

public sealed record ActionRequest(string? Reason = null);
public sealed record CommentRequest(string Text);
/// <param name="Role">Name of a role. With <paramref name="Permissions"/>, a role of this name is created and must not exist yet.</param>
public sealed record ClientRequest(string Name, string Role, string[]? Permissions = null);
/// <summary>Marks an endpoint whose answer holds a secret: the answer is not kept for replays.</summary>
public sealed class SecretAnswer;
public sealed record FieldSchema(string Name, string Label, string Type, bool Required, bool ReadOnly, string? Ref, string[] Choices);
public sealed record TypeSchema(string Key, string Title, string Module, bool Document, FieldSchema[] Fields, FieldSchema[] Lines);

/// <summary>REST endpoints derived from the registered types. Every endpoint calls the same services as the UI.</summary>
public static class ErpApi
{
    public static RouteGroupBuilder MapErpApi(this IEndpointRouteBuilder app, ModuleCatalog modules, TypeRegistry types)
    {
        var api = app.MapGroup("/api/v1").RequireAuthorization().DisableAntiforgery().AddEndpointFilter<IdempotencyFilter>();
        api.MapGet("/meta/types", (TypeRegistry t, ErpContext c) => t.All.Where(x => c.Can(x.Permission("read"))).Select(Schema)).WithTags("Meta").WithSummary("Types the caller can read, with their fields");
        api.MapGet("/meta/me", (ErpContext c) => new { c.UserName, c.DisplayName, c.CompanyId, c.BranchId, c.Permissions, c.ApprovalLimit }).WithTags("Meta").WithSummary("The caller and its permissions");
        foreach (var t in types.All) MapType(api, t);
        MapPlatform(api);
        api.MapReportSchedules();
        api.MapExtending();
        app.MapWorkflowHooks();
        foreach (var m in modules.Modules) m.MapEndpoints(api);
        return api;
    }

    private static TypeSchema Schema(ErpTypeDescriptor t) => new(t.Key, t.Meta.Title, t.Module, t.IsDocument, [.. t.Fields.Select(Schema)], [.. t.LineFields.Select(Schema)]);
    private static FieldSchema Schema(FieldDescriptor f) => new(f.Name, f.Meta.Label, f.Kind.ToString(), f.Meta.Required, f.Meta.ReadOnly, f.Meta.Ref, f.Choices);

    private static Dictionary<string, string> Filters(HttpRequest r) => r.Query.Where(q => q.Key.StartsWith("f.")).ToDictionary(q => q.Key[2..], q => q.Value.ToString());
    private static IResult File(ExportFile f) => Results.File(f.Data, f.ContentType, f.FileName);

    private static void MapType(RouteGroupBuilder api, ErpTypeDescriptor t)
    {
        var key = t.Key;
        var g = api.MapGroup("/" + key).WithTags(t.Meta.Title);
        g.MapGet("/", (HttpRequest req, EntityService s, string? search, Guid? cursor, int? take, int? skip, string? sort, bool? desc, bool? total, DateOnly? from, DateOnly? to, CancellationToken ct) =>
            s.ListAsync(key, new ListQuery
            {
                Search = search, Cursor = cursor, Take = take ?? 50, Skip = skip ?? 0, Sort = sort, Desc = desc ?? false, WithTotal = total ?? false, From = from, To = to,
                Filters = Filters(req)
            }, ct)).WithSummary($"List {t.Meta.Title.ToLowerInvariant()}. Filter with f.{{field}}=value").WithName($"list-{key}");
        g.MapGet("/groups", (HttpRequest req, EntityService s, string by, string? search, DateOnly? from, DateOnly? to, CancellationToken ct) =>
            s.GroupAsync(key, by, new ListQuery { Search = search, From = from, To = to, Filters = Filters(req) }, ct)).WithSummary("Count the rows per value of a field; dates per month");
        g.MapGet("/lookup", (EntityService s, string? search, CancellationToken ct) => s.LookupAsync(key, search, 20, ct)).WithSummary("Search by code or name");
        g.MapGet("/{id:guid}", (EntityService s, Guid id, CancellationToken ct) => s.GetAsync(key, id, ct)).WithSummary("Get one record").WithName($"get-{key}");
        g.MapGet("/{id:guid}/pdf", async (PrintService s, Guid id, CancellationToken ct) => File(await s.PdfAsync(key, id, ct))).WithSummary("The record as a PDF in the standard layout");
        g.MapGet("/views", async (ViewService s, CancellationToken ct) => Results.Json(await s.ListAsync(key, ct), RecordBinder.Json)).WithSummary("Saved list views of the caller and shared ones");
        g.MapGet("/{id:guid}/comments", (CollaborationService s, Guid id, CancellationToken ct) => s.CommentsAsync(key, id, ct));
        g.MapPost("/{id:guid}/comments", (CollaborationService s, Guid id, CommentRequest r, CancellationToken ct) => s.CommentAsync(key, id, r.Text, ct));
        g.MapGet("/{id:guid}/history", (CollaborationService s, Guid id, CancellationToken ct) => s.HistoryAsync(key, id, ct));
        g.MapGet("/{id:guid}/attachments", (CollaborationService s, Guid id, CancellationToken ct) => s.AttachmentsAsync(key, id, ct));
        g.MapPost("/{id:guid}/attachments", async (CollaborationService s, Guid id, IFormFile file, CancellationToken ct) =>
        {
            await using var data = file.OpenReadStream();
            return await s.AttachAsync(key, id, file.FileName, file.ContentType, data, file.Length, ct);
        });
        if (!t.IsDocument)
            g.MapGet("/export", async (HttpRequest req, DataTransferService s, string? format, string? search, string? sort, bool? desc, CancellationToken ct) => File(await s.ExportAsync(key, Format(FileFormat.Xlsx, format), new ListQuery { Search = search, Sort = sort, Desc = desc ?? false, Filters = Filters(req) }, ct))).WithSummary("Export as Excel or CSV, with the filters and order of the list");
        if (t.Meta.ReadOnly) return;

        if (t.IsDocument)
        {
            g.MapPost("/", async (DocumentService s, JsonObject body, CancellationToken ct) => { var r = await s.CreateAsync(key, body, ct); return Results.Created($"/api/v1/{key}/{(Guid)r["id"]!}", r); }).WithSummary("Create a draft").WithName($"create-{key}");
            g.MapPut("/{id:guid}", (DocumentService s, Guid id, JsonObject body, CancellationToken ct) => s.UpdateAsync(key, id, body, (int?)body["version"], ct)).WithSummary("Update a draft");
            foreach (var action in Enum.GetValues<DocumentAction>())
                g.MapPost($"/{{id:guid}}/{action.ToString().ToLowerInvariant()}", (DocumentService s, Guid id, [FromBody] ActionRequest? body, CancellationToken ct) => s.TransitionAsync(key, id, action, body?.Reason, ct)).WithSummary($"{action} the document");
            g.MapPost("/{id:guid}/convert/{target}", (DocumentService s, Guid id, string target, CancellationToken ct) => s.ConvertAsync(key, id, target, ct)).WithSummary("Create the follow-up document as a draft");
        }
        else
        {
            g.MapPost("/", async (EntityService s, JsonObject body, CancellationToken ct) => { var r = await s.SaveAsync(key, null, body, null, ct); return Results.Created($"/api/v1/{key}/{(Guid)r["id"]!}", r); }).WithSummary("Create a record").WithName($"create-{key}");
            g.MapPut("/{id:guid}", (EntityService s, Guid id, JsonObject body, CancellationToken ct) => s.SaveAsync(key, id, body, (int?)body["version"], ct)).WithSummary("Update a record");
            g.MapDelete("/{id:guid}", async (EntityService s, Guid id, CancellationToken ct) => { await s.DeactivateAsync(key, id, ct); return Results.NoContent(); }).WithSummary("Deactivate a record");
            g.MapGet("/import-template", async (DataTransferService s, string? format, CancellationToken ct) => File(await s.TemplateAsync(key, Format(FileFormat.Xlsx, format), ct))).WithSummary("Empty import file with the expected columns");
            g.MapPost("/import", async (DataTransferService s, IFormFile file, bool? dryRun, CancellationToken ct) =>
            {
                await using var data = file.OpenReadStream();
                var r = await s.ImportAsync(key, data, file.FileName.EndsWith(".csv", StringComparison.OrdinalIgnoreCase) ? FileFormat.Csv : FileFormat.Xlsx, dryRun ?? false, ct);
                return r.Errors.Count == 0 ? Results.Ok(r) : Results.UnprocessableEntity(r);
            }).WithSummary("Import Excel or CSV. All rows or none; use dryRun=true to check first");
        }
    }

    private static void MapPlatform(RouteGroupBuilder api)
    {
        api.MapGet("/attachments/{id:guid}", async (CollaborationService s, Guid id, CancellationToken ct) => { var (info, data) = await s.OpenAsync(id, ct); return Results.File(data, info.ContentType, info.FileName); }).WithTags("Attachments");
        api.MapPost("/signatures", (SignatureService s, string type, Guid id, string signer, string? email, int? days, CancellationToken ct) => s.RequestAsync(type, id, signer, email, days ?? 14, ct)).WithTags("Signatures").WithSummary("Ask someone outside to sign a document through a link");
        // Public: the signer is not a user. The token is the key; the page shows the document as its type allows anyone to read it.
        api.MapGet("/sign/{token}", (SignaturePages p, string token, HttpContext http, CancellationToken ct) => p.PageAsync(token, http, ct)).AllowAnonymous().RequireRateLimiting("login").ExcludeFromDescription();
        api.MapPost("/sign/{token}", (SignaturePages p, string token, HttpContext http, CancellationToken ct) => p.SubmitAsync(token, http, ct)).AllowAnonymous().RequireRateLimiting("login").ExcludeFromDescription();
        api.MapOData();
        var keys = api.MapGroup("/me/passkeys").WithTags("Passkeys");
        static string Origin(HttpRequest r) => $"{r.Scheme}://{r.Host}";
        keys.MapGet("", (PasskeyService s, ErpContext ctx, CancellationToken ct) => s.ListAsync(ctx, ct)).WithSummary("Your passkeys");
        keys.MapPost("/options", (PasskeyService s, ErpContext ctx, HttpRequest r, CancellationToken ct) => s.BeginAddAsync(ctx, Origin(r), ct)).WithSummary("Options for adding a passkey");
        keys.MapPost("", (PasskeyService s, ErpContext ctx, HttpRequest r, NewPasskey body, CancellationToken ct) => s.FinishAddAsync(ctx, Origin(r), body.Ticket, body.Answer, body.Name, ct)).WithSummary("Save a new passkey");
        keys.MapDelete("/{id:guid}", async (PasskeyService s, ErpContext ctx, Guid id, CancellationToken ct) => { await s.RemoveAsync(ctx, id, ct); return Results.NoContent(); }).WithSummary("Remove a passkey");
        api.MapGet("/knowledge", (KnowledgeService s, string? q, CancellationToken ct) => s.SearchAsync(q, false, ct)).WithTags("Knowledge base").WithSummary("Search published articles");
        api.MapGet("/approvals", (DocumentService s, CancellationToken ct) => s.MyApprovalsAsync(ct)).WithTags("Approvals").WithSummary("Documents waiting for the caller");

        var d = api.MapGroup("/dashboards").WithTags("Dashboards");
        d.MapGet("/", async (DashboardService s, CancellationToken ct) => (await s.ListAsync(ct)).Select(x => new { x.Key, x.Title }));
        d.MapGet("/{key}", (DashboardService s, ErpContext c, string key, DateOnly? from, DateOnly? to, CancellationToken ct) => s.BuildAsync(key, From(from, c), To(to, c), ct));
        d.MapGet("/{key}/export", async (DashboardService s, Exporter x, ErpDbContext db, ErpContext c, string key, string? format, DateOnly? from, DateOnly? to, CancellationToken ct) =>
        {
            var company = await db.Set<Company>().Where(o => o.Id == c.CompanyId).Select(o => o.Name).FirstOrDefaultAsync(ct);
            return File(x.Dashboard(await s.BuildAsync(key, From(from, c), To(to, c), ct), Format(ExportFormat.Pdf, format), company));
        }).WithSummary("Export a dashboard as PDF or Excel");

        var r = api.MapGroup("/reports").WithTags("Reports");
        r.MapGet("/", async (IEnumerable<IReportProvider> built, ReportEngine e, ErpContext c, CancellationToken ct) =>
            built.Where(p => c.Can(p.Permission)).Select(p => new { p.Key, p.Title }).Concat((await e.SavedAsync(ct)).Select(s => new { Key = s.Id.ToString(), Title = s.Name })));
        r.MapGet("/{key}", (ReportRunner s, ErpContext c, string key, DateOnly? from, DateOnly? to, CancellationToken ct) => s.RunAsync(key, From(from, c), To(to, c), ct));
        r.MapGet("/{key}/export", async (ReportRunner s, Exporter x, ErpContext c, string key, string? format, DateOnly? from, DateOnly? to, CancellationToken ct) =>
            File(x.Table(await s.RunAsync(key, From(from, c), To(to, c), ct), Format(ExportFormat.Xlsx, format), $"{From(from, c):dd MMM yyyy} – {To(to, c):dd MMM yyyy}"))).WithSummary("Export a report as PDF, Excel or CSV");
        r.MapPost("/preview", (ReportEngine e, ReportSpec spec, DateOnly? from, DateOnly? to, CancellationToken ct) => e.RunAsync("Preview", spec, from, to, ct)).WithSummary("Run an ad-hoc report");

        var m = api.MapGroup("/custom/{key}").WithTags("Custom entities");
        m.MapGet("/", (DynamicEntityService s, string key, int? skip, int? take, CancellationToken ct) => s.ListAsync(key, skip ?? 0, take ?? 50, ct));
        m.MapPost("/", (DynamicEntityService s, string key, JsonObject body, CancellationToken ct) => s.SaveAsync(key, null, body, ct));
        m.MapPut("/{id:guid}", (DynamicEntityService s, string key, Guid id, JsonObject body, CancellationToken ct) => s.SaveAsync(key, id, body, ct));
        m.MapDelete("/{id:guid}", async (DynamicEntityService s, string key, Guid id, CancellationToken ct) => { await s.DeleteAsync(key, id, ct); return Results.NoContent(); });

        api.MapPost("/api-clients", async (UserService s, ClientRequest q, CancellationToken ct) => { var (id, secret) = await s.CreateClientAsync(q.Name, q.Role, q.Permissions, ct); return Results.Json(new { ClientId = id, ClientSecret = secret }, RecordBinder.Json, statusCode: 201); })
            .WithTags("Platform").WithSummary("Create an API client. The secret is shown once").WithMetadata(new SecretAnswer());
        api.MapGet("/audit/verify", (AuditService s, CancellationToken ct) => s.VerifyAsync(ct)).WithTags("Audit").WithSummary("Check the audit hash chain");
    }

    /// <summary>Accepts "csv", "Csv" or "CSV".</summary>
    private static T Format<T>(T fallback, string? value) where T : struct, Enum =>
        string.IsNullOrEmpty(value) ? fallback : Enum.TryParse<T>(value, true, out var f) && Enum.IsDefined(f) ? f : throw new ValidationException($"'{value}' is not a supported format.");
    private static DateOnly From(DateOnly? d, ErpContext c) => d ?? new DateOnly(c.Today.Year, 1, 1);
    private static DateOnly To(DateOnly? d, ErpContext c) => d ?? c.Today;
}

/// <summary>Runs built-in and saved reports by key.</summary>
public sealed class ReportRunner(IEnumerable<IReportProvider> built, ReportEngine engine, ErpContext ctx)
{
    public async Task<TableModel> RunAsync(string key, DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        if (to < from) throw new ValidationException("The end date is before the start date.");
        if (built.FirstOrDefault(p => p.Key == key) is { } p) { ctx.Require(p.Permission); return await p.BuildAsync(from, to, ct); }
        return Guid.TryParse(key, out var id) ? await engine.RunSavedAsync(id, from, to, ct) : throw new NotFoundException("Report was not found.");
    }
}

/// <summary>Fills the scoped context from the signed-in principal.</summary>
public sealed class ErpContextMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext http, AuthService auth, ErpContext ctx)
    {
        if (http.User.Identity?.IsAuthenticated == true)
        {
            var found = await auth.ResolveAsync(http.User, http.Request.Path.StartsWithSegments("/api") ? "api" : "web", http.RequestAborted);
            if (found is not null) ctx.CopyFrom(found);
            else http.User = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity());
        }
        await next(http);
    }
}

/// <summary>Maps business exceptions to RFC 9457 problem details.</summary>
public sealed class ErpExceptionHandler(ILogger<ErpExceptionHandler> log) : Microsoft.AspNetCore.Diagnostics.IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext http, Exception e, CancellationToken ct)
    {
        // The middleware has already rewritten Request.Path to the error page.
        PathString path = http.Features.Get<Microsoft.AspNetCore.Diagnostics.IExceptionHandlerPathFeature>()?.Path ?? http.Request.Path;
        // A form that was open while the session changed: start again instead of showing an error.
        if (e is BadHttpRequestException && path.StartsWithSegments("/account")) { http.Response.Redirect("/login"); return true; }
        if (!path.StartsWithSegments("/api")) return false;
        var (status, code, detail) = e switch
        {
            ForbiddenException x => (403, x.Code, x.Message),
            NotFoundException x => (404, x.Code, x.Message),
            ConflictException x => (409, x.Code, x.Message),
            ErpException x => (422, x.Code, x.Message),
            DbUpdateConcurrencyException => (409, "conflict", "The record was changed by someone else. Reload and try again."),
            BadHttpRequestException x => (x.StatusCode, "bad_request", "The request is not valid."),
            _ => (500, "internal", "Unexpected error.")
        };
        if (status == 500) log.LogError(e, "Unhandled error on {Path}", path);
        http.Response.StatusCode = status;
        await http.Response.WriteAsJsonAsync(new ProblemDetails { Status = status, Title = code, Detail = detail, Instance = path, Extensions = { ["traceId"] = http.TraceIdentifier } }, (JsonSerializerOptions?)null, "application/problem+json", ct);
        return true;
    }
}

/// <summary>Replays the stored response when a POST is repeated with the same Idempotency-Key.</summary>
public sealed class IdempotencyFilter : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext c, EndpointFilterDelegate next)
    {
        var http = c.HttpContext;
        if (!HttpMethods.IsPost(http.Request.Method) || http.Request.Headers["Idempotency-Key"].ToString() is not { Length: > 0 } header || http.GetEndpoint()?.Metadata.GetMetadata<SecretAnswer>() is not null) return await next(c);
        if (header.Length > 100) throw new ValidationException("Idempotency-Key is too long.");
        var ctx = http.RequestServices.GetRequiredService<ErpContext>();
        var key = $"{ctx.UserId:N}:{header}";
        var body = c.Arguments.OfType<JsonObject>().FirstOrDefault()?.ToJsonString() ?? JsonSerializer.Serialize(c.Arguments.FirstOrDefault(a => a is ActionRequest or CommentRequest or Extending.WorkflowRequest));
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{http.Request.Path}\n{body}")));

        // Own scope: the record must survive a rollback of the business transaction.
        await using var scope = http.RequestServices.GetRequiredService<ErpScopeFactory>().Create(ctx);
        var db = scope.ServiceProvider.GetRequiredService<ErpDbContext>();
        var found = await db.Set<IdempotencyRecord>().AsNoTracking().FirstOrDefaultAsync(r => r.Key == key);
        if (found is null)
        {
            db.Add(new IdempotencyRecord { Key = key, RequestHash = hash, At = DateTime.UtcNow });
            try { await db.SaveChangesAsync(); }
            catch (DbUpdateException) { throw new ConflictException("A request with this Idempotency-Key is still running."); }
            var row = db.Set<IdempotencyRecord>().Where(r => r.Key == key);
            try
            {
                var result = await next(c);
                var value = result is IValueHttpResult v ? v.Value : result;
                var status = (result as IStatusCodeHttpResult)?.StatusCode ?? 200;
                var json = JsonSerializer.Serialize(value, RecordBinder.Json);
                await row.ExecuteUpdateAsync(s => s.SetProperty(x => x.StatusCode, status).SetProperty(x => x.Response, json));
                return result;
            }
            catch
            {
                await row.ExecuteDeleteAsync(); // failed requests may be retried with the same key
                throw;
            }
        }
        if (found.RequestHash != hash) throw new ValidationException("This Idempotency-Key was used for a different request.");
        if (found.StatusCode == 0) throw new ConflictException("A request with this Idempotency-Key is still running.");
        http.Response.Headers["Idempotent-Replay"] = "true";
        return Results.Content(found.Response, "application/json", Encoding.UTF8, found.StatusCode);
    }
}
