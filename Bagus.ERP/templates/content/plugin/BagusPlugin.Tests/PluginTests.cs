using BagusErp.Abstractions;
using BagusErp.Testing;

namespace BagusPlugin.Tests;

/// <summary>One ERP with a throwaway database for all tests of a class.</summary>
public sealed class ErpFixture : IAsyncLifetime
{
    public ErpTestHost Erp { get; private set; } = null!;
    public async ValueTask InitializeAsync() => Erp = await ErpTestHost.StartAsync([new PluginModule()]);
    public ValueTask DisposeAsync() => Erp.DisposeAsync();
}

public class PluginTests(ErpFixture f) : IClassFixture<ErpFixture>
{
    private Task<Guid> AddAsync(string code, decimal capacity) => f.Erp.CreateAsync("bagusplugin-vehicles", new { code, name = code, plateNumber = "B " + code, capacityKg = capacity });

    [Fact]
    public async Task Picks_the_smallest_vehicle_that_fits()
    {
        await AddAsync("BIG", 8000);
        await AddAsync("SMALL", 1500);
        Assert.Equal("B SMALL", (string?)(await f.Erp.CallAsync("bagusplugin-pick-vehicle", new { weightKg = 1200 }))!["plateNumber"]);
        Assert.Equal("B BIG", (string?)(await f.Erp.CallAsync("bagusplugin-pick-vehicle", new { weightKg = 1600 }))!["plateNumber"]);
    }

    [Fact]
    public Task Refuses_a_vehicle_without_capacity() => Assert.ThrowsAsync<ValidationException>(() => AddAsync("NONE", 0));

    [Fact]
    public Task Needs_permission() => Assert.ThrowsAsync<ForbiddenException>(() => f.Erp.CallAsync("bagusplugin-pick-vehicle", new { weightKg = 1 }, f.Erp.User("guest")));
}
