using System.Net;
using System.Net.Sockets;
using BagusErp.Abstractions;
using BagusErp.Caching;
using BagusErp.Finance.Contracts;
using BagusErp.Finance.Domain;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Documents;
using BagusErp.Kernel.Reporting;
using Garnet;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace BagusErp.Tests;

/// <summary>Garnet speaks the Redis protocol, so the tests use a real server without Docker.</summary>
public sealed class RedisServer : IDisposable
{
    private readonly GarnetServer _server;
    public string Address { get; }

    public RedisServer()
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        _server = new GarnetServer(["--port", port.ToString(), "--bind", "127.0.0.1", "--memory", "64m", "--index", "8m"]);
        _server.Start();
        Address = $"127.0.0.1:{port}";
    }

    public void Dispose() => _server.Dispose();
}

public abstract class CacheTests<TFixture>(TFixture erp) : IClassFixture<TFixture> where TFixture : ErpFixture
{
    private Task<decimal> TaxAsync() => erp.Run<ITaxCalculator, decimal>(async t => (await t.CalculateAsync("CACHED", 1_000_000, ErpFixture.Today, "IDR")).Tax);

    [Fact]
    public async Task Edits_are_visible_at_once_and_direct_changes_prove_the_cache_is_used()
    {
        Assert.True(erp.Services.GetRequiredService<ErpCache>().Enabled);
        var id = await erp.MasterAsync("tax-rules", new { code = "CACHED", name = "x", kind = "Vat", lines = new[] { new { effectiveFrom = "2020-01-01", rate = 10 } } });
        Assert.Equal(100_000, await TaxAsync());

        // Behind the application's back: the cached rule still answers
        await erp.As(erp.Admin, sp => sp.GetRequiredService<ErpDbContext>().Set<TaxRule>().Where(r => r.Id == id).ExecuteUpdateAsync(s => s.SetProperty(r => r.Code, "MOVED")));
        Assert.Equal(100_000, await TaxAsync());
        await erp.As(erp.Admin, sp => sp.GetRequiredService<ErpDbContext>().Set<TaxRule>().Where(r => r.Id == id).ExecuteUpdateAsync(s => s.SetProperty(r => r.Code, "CACHED")));

        // Through the application: the tag is invalidated after commit
        await erp.Run<EntityService>(s => s.SaveAsync("tax-rules", id, ErpFixture.Json(new { lines = new[] { new { effectiveFrom = "2020-01-01", rate = 20 } } })));
        Assert.Equal(200_000, await TaxAsync());
    }

    [Fact]
    public async Task Dashboards_survive_the_cache_unchanged()
    {
        DateOnly from = ErpFixture.Today.AddMonths(-3), to = ErpFixture.Today;
        async Task<string> Build() => string.Join("\n", (await erp.Run<DashboardService, DashboardModel>(s => s.BuildAsync("executive", from, to))).Tables.SelectMany(t => t.Rows).SelectMany(r => r).Select(c => $"{c?.GetType().Name}:{c}"));
        await erp.BuyAsync(erp.Item, 1, 60_000);
        await erp.MasterAsync("items", new { code = "LOW", name = "Hampir habis", reorderPoint = 5 });
        await erp.BuyAsync((await erp.Run<EntityService, List<LookupItem>>(s => s.LookupAsync("items", "LOW")))[0].Id, 2, 1_000);
        var first = await Build();
        Assert.Contains("Decimal:", first);
        Assert.Equal(first, await Build());
    }
}

public sealed class HybridFixture : ErpFixture { protected override Dictionary<string, string?> Settings => new() { ["Cache:Provider"] = "Hybrid" }; }
public sealed class FusionFixture : ErpFixture { protected override Dictionary<string, string?> Settings => new() { ["Cache:Provider"] = "Fusion" }; }
public sealed class FusionRedisFixture : ErpFixture
{
    private readonly RedisServer _redis = new();
    protected override Dictionary<string, string?> Settings => new() { ["Cache:Provider"] = "Fusion", ["Cache:Redis"] = _redis.Address };
    public override async ValueTask DisposeAsync() { await base.DisposeAsync(); _redis.Dispose(); }
}
public sealed class HybridRedisFixture : ErpFixture
{
    private readonly RedisServer _redis = new();
    protected override Dictionary<string, string?> Settings => new() { ["Cache:Provider"] = "Hybrid", ["Cache:Redis"] = _redis.Address };
    public override async ValueTask DisposeAsync() { await base.DisposeAsync(); _redis.Dispose(); }
}

public sealed class HybridCacheTests(HybridFixture f) : CacheTests<HybridFixture>(f);
public sealed class HybridRedisCacheTests(HybridRedisFixture f) : CacheTests<HybridRedisFixture>(f);
public sealed class FusionCacheTests(FusionFixture f) : CacheTests<FusionFixture>(f);
public sealed class FusionRedisCacheTests(FusionRedisFixture f) : CacheTests<FusionRedisFixture>(f);

public class CacheNodeTests
{
    private static ServiceProvider Node(string provider, string redis)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Cache:Provider"] = provider, ["Cache:Redis"] = redis }).Build();
        return new ServiceCollection().AddLogging().AddErpCaching(config).AddSingleton<ErpCache>().BuildServiceProvider();
    }

    private static readonly ErpContext Tenant = new() { TenantId = Guid.NewGuid() };
    private static Task<string> Read(ServiceProvider node, string value) => node.GetRequiredService<ErpCache>().GetAsync(Tenant, "k", [typeof(TaxRule)], TimeSpan.FromMinutes(10), () => Task.FromResult(value));

    [Fact]
    public async Task With_fusion_and_redis_one_node_clears_the_memory_of_the_other()
    {
        using var redis = new RedisServer();
        await using ServiceProvider a = Node("Fusion", redis.Address), b = Node("Fusion", redis.Address);
        Assert.Equal("old", await Read(a, "old"));
        await Task.Delay(300); // Redis is written in the background
        Assert.Equal("old", await Read(b, "new")); // comes from Redis
        await a.GetRequiredService<ErpCache>().InvalidateAsync([ErpCache.Tag(Tenant.TenantId, typeof(TaxRule))]);
        var seen = "";
        for (var i = 0; i < 40 && seen != "new"; i++) { await Task.Delay(50); seen = await Read(b, "new"); }
        Assert.Equal("new", seen);
    }

    [Fact]
    public async Task Tenants_never_share_entries()
    {
        await using var node = Node("Fusion", "");
        await Read(node, "mine");
        var other = new ErpContext { TenantId = Guid.NewGuid() };
        Assert.Equal("theirs", await node.GetRequiredService<ErpCache>().GetAsync(other, "k", [], TimeSpan.FromMinutes(1), () => Task.FromResult("theirs")));
    }

    [Fact]
    public async Task A_dead_redis_does_not_stop_the_application()
    {
        await using var node = Node("Fusion", "127.0.0.1:1,abortConnect=false,connectTimeout=200,syncTimeout=200");
        Assert.Equal("value", await Read(node, "value"));
        Assert.Equal("value", await Read(node, "other"));
    }
}
