using System.Text.Json.Nodes;
using BagusErp.Abstractions;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Documents;
using BagusErp.Kernel.Email;
using BagusErp.Manufacturing.Domain;
using Microsoft.EntityFrameworkCore;

namespace BagusErp.Tests;

/// <summary>Equipment maintenance and non-conformances.</summary>
public class MaintenanceTests(ErpFixture erp) : IClassFixture<ErpFixture>
{
    [Fact]
    public async Task Due_equipment_gets_a_draft_order_and_posting_it_moves_the_next_date()
    {
        var press = await erp.MasterAsync("equipment", new { code = "EQ-PRESS", name = "Mesin press", everyDays = 30 });
        await erp.As(erp.Admin, async sp => { var db = sp.GetRequiredService<ErpDbContext>(); var e = await db.Set<Equipment>().FirstAsync(x => x.Id == press); e.NextDue = ErpFixture.Today.AddDays(-2); await db.SaveChangesAsync(); return true; });
        var made = await erp.As(erp.Admin, async sp => { var n = 0; foreach (var j in sp.GetServices<IScheduledJob>().Where(j => j.GetType().Name == "MaintenanceJob")) n += await j.RunAsync(DateTime.UtcNow, default); return n; });
        Assert.Equal(1, made);
        var order = await erp.As(erp.Admin, sp => sp.GetRequiredService<ErpDbContext>().Set<MaintenanceOrder>().Where(m => m.EquipmentId == press).Select(m => m.Id).SingleAsync());
        var oil = await erp.MasterAsync("items", new { code = "MT-OIL", name = "Oli", purchasePrice = 40_000 });
        await erp.BuyAsync(oil, 5, 40_000);
        var d = await erp.GetAsync("maintenance-orders", order);
        (d["warehouseId"], d["downtimeHours"], d["lines"]) = (erp.Warehouse.ToString(), 3, new JsonArray(new JsonObject { ["itemId"] = oil.ToString(), ["qty"] = 2 }));
        await erp.Run<DocumentService, JsonObject>(s => s.UpdateAsync("maintenance-orders", order, d, (int)d["version"]!));
        await erp.PostAsync("maintenance-orders", order);
        Assert.Equal(80_000m, (decimal)(await erp.GetAsync("maintenance-orders", order))["partsCost"]!);
        Assert.Equal(ErpFixture.Today.AddDays(30).ToString("yyyy-MM-dd"), (await erp.GetAsync("equipment", press))["nextDue"]!.ToString());
        Assert.Equal(3m, (await erp.StockAsync(oil)).Qty);
    }

    [Fact]
    public async Task A_failed_inspection_opens_a_non_conformance_that_closes_only_with_cause_and_prevention()
    {
        var item = await erp.MasterAsync("items", new { code = "NC-ITEM", name = "Rak", purchasePrice = 1 });
        var bom = await erp.MasterAsync("boms", new { code = "BOM-NC", name = "Resep rak", itemId = item, lines = new[] { new { itemId = erp.Item, qty = 1 } } });
        var wo = await erp.DraftAsync("work-orders", new { bomId = bom, qty = 1, warehouseId = erp.Warehouse });
        var qc = await erp.PostAsync("inspections", await erp.DraftAsync("inspections", new { workOrderId = wo, sampleSize = 10, defects = 3, allowed = 1 }));
        var ncr = await erp.As(erp.Admin, sp => sp.GetRequiredService<ErpDbContext>().Set<NonConformance>().Where(n => n.InspectionId == qc).Select(n => n.Id).SingleAsync());
        await Assert.ThrowsAsync<ValidationException>(() => erp.PostAsync("non-conformances", ncr));
        var d = await erp.GetAsync("non-conformances", ncr);
        (d["cause"], d["prevention"]) = ("Mal las aus", "Ganti mal tiap 5 000 unit");
        await erp.Run<DocumentService, JsonObject>(s => s.UpdateAsync("non-conformances", ncr, d, (int)d["version"]!));
        await erp.PostAsync("non-conformances", ncr);
    }
}

/// <summary>By-products and disassembly.</summary>
public class ByProductTests(ErpFixture erp) : IClassFixture<ErpFixture>
{
    [Fact]
    public async Task By_products_take_their_share_and_disassembly_gives_the_parts_back()
    {
        var log = await erp.MasterAsync("items", new { code = "BP-LOG", name = "Kayu gelondong", purchasePrice = 100_000 });
        var plank = await erp.MasterAsync("items", new { code = "BP-PLANK", name = "Papan", purchasePrice = 1 });
        var dust = await erp.MasterAsync("items", new { code = "BP-DUST", name = "Serbuk kayu", purchasePrice = 1 });
        await erp.BuyAsync(log, 10, 100_000);
        await Assert.ThrowsAsync<ValidationException>(() => erp.MasterAsync("boms", new { code = "BOM-BAD", name = "Salah", itemId = plank, lines = new object[] { new { itemId = log, qty = 1, costSharePct = 10 } } }));
        var bom = await erp.MasterAsync("boms", new { code = "BOM-PLANK", name = "Papan", itemId = plank, outputQty = 10, lines = new object[] { new { itemId = log, qty = 1 }, new { itemId = dust, qty = 5, byProduct = true, costSharePct = 10 } } });
        var wo = await erp.PostAsync("work-orders", await erp.DraftAsync("work-orders", new { bomId = bom, qty = 20, warehouseId = erp.Warehouse }));
        Assert.Equal((8m, 800_000m), await erp.StockAsync(log));
        Assert.Equal((10m, 20_000m), await erp.StockAsync(dust));
        Assert.Equal((20m, 180_000m), await erp.StockAsync(plank));

        var back = await erp.PostAsync("work-orders", await erp.DraftAsync("work-orders", new { bomId = bom, qty = 10, warehouseId = erp.Warehouse, disassemble = true, lines = new[] { new { itemId = log, qty = 1 } } }));
        Assert.Equal((10m, 90_000m), await erp.StockAsync(plank));
        Assert.Equal((9m, 890_000m), await erp.StockAsync(log));
        Assert.Equal(0, await erp.OutOfBalanceAsync());
    }
}
