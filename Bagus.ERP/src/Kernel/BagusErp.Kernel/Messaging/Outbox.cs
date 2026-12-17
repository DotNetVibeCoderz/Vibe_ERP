using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using BagusErp.Abstractions;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Email;
using BagusErp.Kernel.Extending;
using BagusErp.Kernel.Platform;
using BagusErp.Kernel.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace BagusErp.Kernel.Messaging;

/// <summary>In-process feed of committed events for live screens and SignalR.</summary>
public sealed class LiveFeed
{
    public event Action<ErpEvent>? Received;
    internal void Raise(ErpEvent e) => Received?.Invoke(e);
}

/// <summary>
/// Follows the outbox on every web node, so live screens update no matter which node saved the change or whether the worker runs elsewhere.
/// It reads only: delivery to handlers and webhooks stays with <see cref="OutboxDispatcher"/>.
/// </summary>
public sealed class LiveTail(ErpScopeFactory scopes, LiveFeed feed, ILogger<LiveTail> log) : BackgroundService
{
    // Events become visible when their transaction commits, so ids can appear slightly out of order. Looking back covers that and small clock differences.
    private static readonly TimeSpan Lookback = TimeSpan.FromSeconds(15);
    private HashSet<Guid>? _seen;

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try { await PollAsync(ct); }
            catch (Exception e) when (e is not OperationCanceledException) { log.LogError(e, "Live updates could not be read"); }
            await Task.Delay(TimeSpan.FromSeconds(1), ct).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    /// <summary>Raises events not seen before. The first call only marks where to start.</summary>
    public async Task PollAsync(CancellationToken ct = default)
    {
        await using var scope = scopes.CreateSystem();
        var outbox = scope.ServiceProvider.GetRequiredService<ErpDbContext>().Set<OutboxMessage>().IgnoreQueryFilters().AsNoTracking();
        var from = SequentialId.At(DateTime.UtcNow - Lookback);
        var window = await outbox.Where(m => m.Id.CompareTo(from) > 0).Select(m => m.Id).ToListAsync(ct);
        var fresh = _seen is null ? [] : window.Where(id => !_seen.Contains(id)).ToList();
        _seen = [.. window];
        if (fresh.Count == 0) return;
        foreach (var m in await outbox.Where(m => fresh.Contains(m.Id)).OrderBy(m => m.Id).ToListAsync(ct))
            feed.Raise(new ErpEvent(m.Id, m.TenantId, m.CompanyId, m.Type, m.Payload, m.OccurredAt, m.Depth));
    }
}

/// <summary>Delivers outbox events to handlers and webhooks with retry and dead-lettering.</summary>
public sealed class OutboxDispatcher(ErpScopeFactory scopes, IHttpClientFactory http, ILogger<OutboxDispatcher> log) : BackgroundService
{
    private const int MaxAttempts = 8;

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var busy = false;
            try { busy = await DispatchAsync(ct) > 0; }
            catch (Exception e) when (e is not OperationCanceledException) { log.LogError(e, "Outbox dispatch failed"); }
            if (!busy) await Task.Delay(TimeSpan.FromSeconds(1), ct).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    public async Task<int> DispatchAsync(CancellationToken ct = default)
    {
        await using var scope = scopes.CreateSystem();
        var db = scope.ServiceProvider.GetRequiredService<ErpDbContext>();
        var now = DateTime.UtcNow;
        var due = await db.Set<OutboxMessage>().IgnoreQueryFilters().AsNoTracking().Where(m => m.Status == OutboxStatus.Pending && m.AvailableAt <= now).OrderBy(m => m.Id).Take(50).ToListAsync(ct);
        foreach (var m in due)
        {
            var row = db.Set<OutboxMessage>().IgnoreQueryFilters().Where(x => x.Id == m.Id);
            // Claim: another instance sees AvailableAt in the future and skips it.
            var claimed = await row.Where(x => x.Status == OutboxStatus.Pending && x.AvailableAt <= now)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.AvailableAt, now.AddMinutes(2)).SetProperty(x => x.Attempts, x => x.Attempts + 1), ct);
            if (claimed == 0) continue;
            try
            {
                await DeliverAsync(new ErpEvent(m.Id, m.TenantId, m.CompanyId, m.Type, m.Payload, m.OccurredAt, m.Depth), ct);
                await row.ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, OutboxStatus.Done).SetProperty(x => x.Error, (string?)null), ct);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                var attempts = m.Attempts + 1;
                var status = attempts >= MaxAttempts ? OutboxStatus.DeadLetter : OutboxStatus.Pending;
                var next = DateTime.UtcNow.AddSeconds(5 * Math.Pow(2, attempts));
                log.LogWarning(e, "Event {Type} {Id} failed on attempt {Attempt}", m.Type, m.Id, attempts);
                await row.ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, status).SetProperty(x => x.AvailableAt, next).SetProperty(x => x.Error, e.Message), ct);
            }
        }
        return due.Count;
    }

    private async Task DeliverAsync(ErpEvent e, CancellationToken ct)
    {
        await using var scope = scopes.CreateSystem(e.TenantId, e.CompanyId);
        if (await scope.ServiceProvider.GetRequiredService<ErpDbContext>().Set<Company>().Where(c => c.Id == e.CompanyId).Select(c => c.TimeZone).FirstOrDefaultAsync(ct) is { } zone)
            scope.ServiceProvider.GetRequiredService<ErpContext>().TimeZone = zone;
        foreach (var h in scope.ServiceProvider.GetServices<IEventHandler>().Where(h => h.Handles(e.Type))) await h.HandleAsync(e, ct);
        if (e.Type.StartsWith(InternalEvents.Prefix)) return;
        var hooks = await scope.ServiceProvider.GetRequiredService<ErpDbContext>().Set<WebhookSubscription>().AsNoTracking().Where(w => w.Active).ToListAsync(ct);
        foreach (var w in hooks.Where(w => Matches(w.EventPattern, e.Type))) await SendAsync(w, e, ct);
    }

    public static bool Matches(string pattern, string type) =>
        pattern.EndsWith('*') ? type.StartsWith(pattern[..^1], StringComparison.OrdinalIgnoreCase) : type.Equals(pattern, StringComparison.OrdinalIgnoreCase);

    private async Task SendAsync(WebhookSubscription hook, ErpEvent e, CancellationToken ct)
    {
        var body = $$"""{"id":"{{e.Id}}","type":"{{e.Type}}","occurredAt":"{{e.OccurredAt:O}}","data":{{e.Payload}}}""";
        var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();
        using var request = new HttpRequestMessage(HttpMethod.Post, hook.Url) { Content = new StringContent(body, Encoding.UTF8, new MediaTypeHeaderValue("application/json")) };
        request.Headers.Add("X-Bagus-Event", e.Type);
        request.Headers.Add("X-Bagus-Delivery", e.Id.ToString());
        request.Headers.Add("X-Bagus-Timestamp", timestamp);
        request.Headers.Add("X-Bagus-Signature", "sha256=" + Sign(hook.Secret, timestamp, body));
        using var response = await http.CreateClient("webhooks").SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
    }

    /// <summary>HMAC-SHA256 over "timestamp.body". The timestamp lets receivers reject replays.</summary>
    public static string Sign(string secret, string timestamp, string body) =>
        Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes($"{timestamp}.{body}")));
}

/// <summary>Seals audit entries and removes expired technical records.</summary>
public sealed class HousekeepingService(ErpScopeFactory scopes, ILogger<HousekeepingService> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                List<Guid> tenants;
                await using (var scope = scopes.CreateSystem())
                {
                    var db = scope.ServiceProvider.GetRequiredService<ErpDbContext>();
                    tenants = await db.Set<Tenant>().Select(t => t.Id).ToListAsync(ct);
                    var old = DateTime.UtcNow.AddDays(-7);
                    await db.Set<IdempotencyRecord>().IgnoreQueryFilters().Where(r => r.At < old).ExecuteDeleteAsync(ct);
                    await db.Set<OutboxMessage>().IgnoreQueryFilters().Where(r => r.Status == OutboxStatus.Done && r.OccurredAt < old).ExecuteDeleteAsync(ct);
                    var oldRuns = DateTime.UtcNow.AddDays(-90);
                    var ended = db.Set<WorkflowRun>().IgnoreQueryFilters().Where(r => r.FinishedAt < oldRuns).Select(r => r.Id);
                    await db.Set<WorkflowAssignment>().IgnoreQueryFilters().Where(a => db.Set<WorkflowTask>().IgnoreQueryFilters().Any(t => t.Id == a.TaskId && ended.Contains(t.RunId))).ExecuteDeleteAsync(ct);
                    await db.Set<WorkflowTask>().IgnoreQueryFilters().Where(t => ended.Contains(t.RunId)).ExecuteDeleteAsync(ct);
                    await db.Set<WorkflowRun>().IgnoreQueryFilters().Where(r => r.FinishedAt < oldRuns).ExecuteDeleteAsync(ct);
                }
                foreach (var t in tenants)
                {
                    await using var scope = scopes.CreateSystem(t);
                    while (await scope.ServiceProvider.GetRequiredService<AuditService>().SealAsync(ct: ct) == 1000) { }
                }
            }
            catch (Exception e) when (e is not OperationCanceledException) { log.LogError(e, "Housekeeping failed"); }
            await Task.Delay(TimeSpan.FromSeconds(15), ct).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }
}
