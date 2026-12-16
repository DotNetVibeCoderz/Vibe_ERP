using System.Text.Json;
using System.Text.Json.Nodes;
using BagusErp.Abstractions;
using BagusErp.Kernel.Documents;
using BagusErp.Kernel.Messaging;
using BagusErp.Kernel.Metadata;
using BagusErp.Kernel.Security;
using BagusErp.Web.Grpc;
using Google.Protobuf;
using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using Grpc.Core.Interceptors;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace BagusErp.Web.Services;

/// <summary>Pushes business events to clients of the same company. Clients listen to "event".</summary>
[Authorize]
public sealed class LiveHub(AuthService auth) : Hub
{
    public static string Group(Guid tenant, Guid company) => $"{tenant:N}:{company:N}";

    public override async Task OnConnectedAsync()
    {
        if (Context.User is null || await auth.ResolveAsync(Context.User, "signalr") is not { } ctx) { Context.Abort(); return; }
        await Groups.AddToGroupAsync(Context.ConnectionId, Group(ctx.TenantId, ctx.CompanyId));
    }
}

/// <summary>Forwards outbox events to the hub. Only type and number are sent; details need a permission-checked call.</summary>
public sealed class LiveRelay(LiveFeed feed, IHubContext<LiveHub> hub, ILogger<LiveRelay> log) : IHostedService
{
    public Task StartAsync(CancellationToken ct) { feed.Received += Send; return Task.CompletedTask; }
    public Task StopAsync(CancellationToken ct) { feed.Received -= Send; return Task.CompletedTask; }

    private void Send(ErpEvent e) => _ = Task.Run(async () =>
    {
        try
        {
            var p = JsonNode.Parse(e.Payload);
            await hub.Clients.Group(LiveHub.Group(e.TenantId, e.CompanyId)).SendAsync("event", new { e.Id, e.Type, e.OccurredAt, DocumentId = p?["id"]?.ToString(), DocNo = p?["docNo"]?.ToString() });
        }
        catch (Exception x) { log.LogWarning(x, "Live update {Type} was not sent", e.Type); }
    });
}

[Authorize]
public sealed class ErpGrpcService(EntityService entities, DocumentService documents, TypeRegistry types) : Erp.ErpBase
{
    private static readonly JsonParser Parser = new(JsonParser.Settings.Default);
    private static Struct ToStruct(object value) => Parser.Parse<Struct>(value is JsonNode n ? n.ToJsonString() : JsonSerializer.Serialize(value, RecordBinder.Json));
    private static JsonObject ToJson(Struct s) => JsonNode.Parse(JsonFormatter.Default.Format(s))!.AsObject();
    private static Guid Id(string s) => Guid.TryParse(s, out var id) ? id : throw new ValidationException("The id is not valid.");

    public override async Task<Struct> Get(GetRequest r, ServerCallContext c) => ToStruct(await entities.GetAsync(r.Type, Id(r.Id), c.CancellationToken));

    public override async Task List(ListRequest r, IServerStreamWriter<Struct> stream, ServerCallContext c)
    {
        foreach (var row in (await entities.ListAsync(r.Type, new ListQuery { Search = r.Search, Filters = r.Filters, Take = r.Limit == 0 ? 100 : r.Limit }, c.CancellationToken)).Items)
            await stream.WriteAsync(ToStruct(row), c.CancellationToken);
    }

    public override async Task<Struct> Save(SaveRequest r, ServerCallContext c)
    {
        Guid? id = r.Id.Length == 0 ? null : Id(r.Id);
        var data = ToJson(r.Data);
        if (!types.Get(r.Type).IsDocument) return ToStruct(await entities.SaveAsync(r.Type, id, data, null, c.CancellationToken));
        return ToStruct(id is { } x ? await documents.UpdateAsync(r.Type, x, data, null, c.CancellationToken) : await documents.CreateAsync(r.Type, data, c.CancellationToken));
    }

    public override async Task<Struct> Transition(TransitionRequest r, ServerCallContext c) =>
        System.Enum.TryParse<DocumentAction>(r.Action, true, out var a) ? ToStruct(await documents.TransitionAsync(r.Type, Id(r.Id), a, r.Reason, c.CancellationToken)) : throw new ValidationException($"Unknown action '{r.Action}'.");
}

public sealed class GrpcErrors : Interceptor
{
    private static RpcException Map(Exception e) => new(new Status(e switch
    {
        ForbiddenException => StatusCode.PermissionDenied, NotFoundException => StatusCode.NotFound, ConflictException => StatusCode.Aborted,
        ValidationException => StatusCode.InvalidArgument, ErpException => StatusCode.FailedPrecondition, _ => StatusCode.Internal
    }, e is ErpException ? e.Message : "Unexpected error."));

    public override async Task<TResponse> UnaryServerHandler<TRequest, TResponse>(TRequest r, ServerCallContext c, UnaryServerMethod<TRequest, TResponse> next)
    {
        try { return await next(r, c); } catch (Exception e) when (e is not RpcException) { throw Map(e); }
    }

    public override async Task ServerStreamingServerHandler<TRequest, TResponse>(TRequest r, IServerStreamWriter<TResponse> s, ServerCallContext c, ServerStreamingServerMethod<TRequest, TResponse> next)
    {
        try { await next(r, s, c); } catch (Exception e) when (e is not RpcException) { throw Map(e); }
    }
}
