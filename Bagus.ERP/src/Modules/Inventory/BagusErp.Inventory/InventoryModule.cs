using BagusErp.Abstractions;
using BagusErp.Inventory.Application;
using BagusErp.Inventory.Contracts;
using BagusErp.Inventory.Domain;
using BagusErp.Kernel;
using BagusErp.Kernel.Reporting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace BagusErp.Inventory;

public sealed class InventoryModule : IErpModule
{
    public ModuleManifest Manifest { get; } = new("inventory", "Inventory", "1.2.0", "finance") { Icon = "Inventory2", Order = 40 };

    public void ConfigureServices(IServiceCollection s, IConfiguration config)
    {
        s.AddScoped<IStockLedger, StockLedger>().AddScoped<InventoryQueries>().AddScoped<IItemCatalog>(sp => sp.GetRequiredService<InventoryQueries>()).AddScoped<IStockQueries>(sp => sp.GetRequiredService<InventoryQueries>());
        s.AddDocumentHandler<StockTransfer, StockTransferHandler>().AddDocumentHandler<StockCount, StockCountHandler>().AddRecordRule<Item, ItemRule>().AddRecordRule<ItemUnit, ItemUnitRule>().AddScoped<VariantService>().AddScoped<ScannerService>();
        const string read = "inventory.reports.read";
        s.AddFunction<StockOnHandFunction>();
        s.AddReport<InventoryQueries>("stock-valuation", "Stock valuation", read, (r, f, t, c) => r.ValuationAsync(f, t, c));
        s.AddReport<InventoryQueries>("stock-card", "Stock card", read, (r, f, t, c) => r.StockCardAsync(f, t, c));
        s.AddReport<InventoryQueries>("available-stock", "Stock free to promise", read, (r, _, _, c) => r.AvailableAsync(c));
        s.AddReport<InventoryQueries>("reorder", "Items to reorder", read, (r, _, _, c) => r.ReorderAsync(c));
        s.AddDashboard<InventoryQueries>("inventory", "Inventory", read, 40, (r, f, t, c) => r.DashboardAsync(f, t, c));
    }

    public void ConfigureModel(ModelBuilder m)
    {
        m.Entity<StockMove>(b => { b.ToTable("stock_moves"); b.HasIndex(x => new { x.TenantId, x.ItemId, x.WarehouseId, x.BatchNo }); b.HasIndex(x => new { x.TenantId, x.CompanyId, x.Date }); b.HasIndex(x => x.SourceId); });
        m.Entity<SerialNumber>().HasIndex(x => new { x.TenantId, x.ItemId, x.Serial });
        m.Entity<StockBalance>(b => { b.ToTable("stock_balances"); b.HasIndex(x => new { x.TenantId, x.ItemId, x.WarehouseId }).IsUnique(); });
        m.Entity<StockLayer>(b => { b.ToTable("stock_layers"); b.HasIndex(x => new { x.TenantId, x.ItemId, x.WarehouseId, x.Remaining }); b.HasIndex(x => x.MoveId); });
        m.Entity<StockReservation>(b => { b.ToTable("stock_reservations"); b.HasIndex(x => new { x.TenantId, x.ItemId, x.WarehouseId }); b.HasIndex(x => x.OrderId); });
    }

    public void ContributeUi(IUiRegistry ui) => ui.AddMenu(new("inventory", "Barcode screen", "/scan", "QrCodeScanner", "inventory.stock-counts.create", 90));

    public void MapEndpoints(IEndpointRouteBuilder r)
    {
        r.MapGet("/inventory/levels", (IStockQueries q, ErpContext c, Guid? warehouseId, CancellationToken ct) => { c.Require("inventory.reports.read"); return q.LevelsAsync(warehouseId, ct); }).WithTags("Inventory").WithSummary("Current stock per item and warehouse");
        r.MapGet("/inventory/scan-catalog", (ScannerService s, CancellationToken ct) => s.CatalogAsync(ct)).WithTags("Inventory").WithSummary("Barcodes, items and warehouses for the barcode screen");
        r.MapPost("/inventory/items/{id:guid}/variants", async (VariantService v, Guid id, Dictionary<string, string[]> attributes, CancellationToken ct) => new { Made = await v.MakeAsync(id, attributes, ct) }).WithTags("Inventory").WithSummary("Make the variants of an item from lists of values");
    }
}
