using BagusErp.Abstractions;
using BagusErp.Inventory.Contracts;
using BagusErp.Kernel.Documents;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;

namespace BagusErp.Visual3D;

public sealed record SceneBin(Guid Id, string Code, int X, int Y, int Z, string? Item, decimal Qty, decimal Capacity);
public sealed record Scene(string Warehouse, SceneBin[] Bins);

/// <summary>Combines rack positions with live stock for the three.js view. Stock is spread over the bins assigned to an item.</summary>
public sealed class SceneService(ErpContext ctx, EntityService entities, IStockQueries stock)
{
    public async Task<Scene> BuildAsync(Guid warehouseId, CancellationToken ct = default)
    {
        ctx.Require("inventory.bins.read");
        var bins = await entities.ListAsync("bins", new ListQuery { Take = 500, Filters = new Dictionary<string, string> { ["warehouseId"] = warehouseId.ToString(), ["active"] = "true" } }, ct);
        var levels = (await stock.LevelsAsync(warehouseId, ct)).ToDictionary(l => l.ItemId);
        var left = levels.ToDictionary(l => l.Key, l => l.Value.Qty);
        var result = new List<SceneBin>();
        foreach (var b in bins.Items)
        {
            var item = b["itemId"] as Guid?;
            var capacity = (decimal)b["capacity"]!;
            var qty = item is { } id && left.TryGetValue(id, out var available) ? Math.Min(available, capacity) : 0;
            if (item is { } used && qty > 0) left[used] -= qty;
            result.Add(new((Guid)b["id"]!, (string)b["code"]!, (int)b["x"]!, (int)b["y"]!, (int)b["z"]!, item is { } i ? levels.GetValueOrDefault(i)?.Name : null, qty, capacity));
        }
        var name = (await entities.ResolveAsync("warehouses", [warehouseId], ct)).GetValueOrDefault(warehouseId)?.Name ?? throw new NotFoundException("The warehouse was not found.");
        return new Scene(name, [.. result]);
    }
}

public sealed class Visual3DModule : IErpModule
{
    public ModuleManifest Manifest { get; } = new("visual3d", "3D warehouse", "0.1.0", "inventory") { Icon = "ViewInAr", Order = 110 };
    public void ConfigureServices(IServiceCollection s, IConfiguration config) => s.AddScoped<SceneService>();
    public void MapEndpoints(IEndpointRouteBuilder r) => r.MapGet("/visual3d/warehouses/{id:guid}", (SceneService s, Guid id, CancellationToken ct) => s.BuildAsync(id, ct)).WithTags("3D").WithSummary("Rack positions with stock");
    public void ContributeUi(IUiRegistry ui) => ui.AddMenu(new("inventory", "3D warehouse", "/warehouse-3d", "ViewInAr", "inventory.bins.read", 6));
}
