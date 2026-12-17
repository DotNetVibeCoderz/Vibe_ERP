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
