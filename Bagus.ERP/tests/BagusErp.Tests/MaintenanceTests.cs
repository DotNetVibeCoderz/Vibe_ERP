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

public class SubcontractTests(ErpFixture erp) : IClassFixture<ErpFixture>
{
    [Fact]
    public async Task A_subcontractor_uses_materials_at_their_site_and_its_fee_becomes_a_bill()
    {
        var site = await erp.MasterAsync("warehouses", new { code = "W-SUB", name = "Gudang di penjahit" });
        var tailor = await erp.MasterAsync("partners", new { code = "V-TAILOR", name = "Penjahit", isVendor = true, isCustomer = false });
        var cloth = await erp.MasterAsync("items", new { code = "SB-CLOTH", name = "Kain", purchasePrice = 20_000 });
        var shirt = await erp.MasterAsync("items", new { code = "SB-SHIRT", name = "Kemeja", purchasePrice = 1 });
        await erp.BuyAsync(cloth, 10, 20_000);
        await erp.PostAsync("stock-transfers", await erp.DraftAsync("stock-transfers", new { fromWarehouseId = erp.Warehouse, toWarehouseId = site, lines = new[] { new { itemId = cloth, qty = 10 } } }));
        var bom = await erp.MasterAsync("boms", new { code = "BOM-SHIRT", name = "Kemeja", itemId = shirt, lines = new[] { new { itemId = cloth, qty = 2 } } });
        var wo = await erp.PostAsync("work-orders", await erp.DraftAsync("work-orders", new { bomId = bom, qty = 5, warehouseId = erp.Warehouse, subcontractorId = tailor, subcontractFee = 30_000, materialsWarehouseId = site }));
        Assert.Equal((5m, 350_000m), await erp.StockAsync(shirt)); // 10 × 20 000 of cloth and 5 × 30 000 of sewing
        Assert.Equal(150_000, await erp.Run<BagusErp.Finance.Contracts.ISubledger, decimal>(s => s.ExposureAsync(tailor, BagusErp.Finance.Contracts.OpenItemKind.Payable)));
        await erp.ActAsync("work-orders", wo, DocumentAction.Cancel, "salah");
        Assert.Equal(0, await erp.Run<BagusErp.Finance.Contracts.ISubledger, decimal>(s => s.ExposureAsync(tailor, BagusErp.Finance.Contracts.OpenItemKind.Payable)));
        Assert.Equal(0, await erp.OutOfBalanceAsync());
    }
}

public class EngineeringTests(ErpFixture erp) : IClassFixture<ErpFixture>
{
    [Fact]
    public async Task A_change_replaces_the_materials_and_keeps_the_old_revision_and_plans_count_in_mrp()
    {
        var oak = await erp.MasterAsync("items", new { code = "EC-OAK", name = "Kayu jati", purchasePrice = 100 });
        var pine = await erp.MasterAsync("items", new { code = "EC-PINE", name = "Kayu pinus", purchasePrice = 50 });
        var table = await erp.MasterAsync("items", new { code = "EC-TABLE", name = "Meja", purchasePrice = 1 });
        var bom = await erp.MasterAsync("boms", new { code = "BOM-TABLE", name = "Meja", itemId = table, lines = new[] { new { itemId = oak, qty = 3 } } });
        var eco = await erp.DraftAsync("engineering-changes", new { bomId = bom, reason = "Jati sulit didapat" });
        var d = await erp.GetAsync("engineering-changes", eco);
        Assert.Single(d["lines"]!.AsArray()); // starts from the bill as it is
        d["lines"]![0]!["itemId"] = pine.ToString(); d["lines"]![0]!["qty"] = 4;
        await erp.Run<DocumentService, JsonObject>(s => s.UpdateAsync("engineering-changes", eco, d, (int)d["version"]!));
        await erp.PostAsync("engineering-changes", eco);
        var now = await erp.GetAsync("boms", bom);
        Assert.Equal((1, pine.ToString(), 4m), ((int)now["revision"]!, now["lines"]![0]!["itemId"]!.ToString(), (decimal)now["lines"]![0]!["qty"]!));
        var old = await erp.As(erp.Admin, sp => sp.GetRequiredService<ErpDbContext>().Set<Bom>().AsNoTracking().SingleAsync(b => b.Code == "BOM-TABLE-R0"));
        Assert.Equal((false, oak), (old.Active, old.Lines.Single().ItemId));

        await erp.MasterAsync("production-plans", new { code = "MPS-1", name = "Musim sekolah", itemId = table, from = ErpFixture.Today, to = ErpFixture.Today.AddDays(30), qty = 10 });
        var plan = await erp.Run<BagusErp.Manufacturing.Application.MrpService, List<BagusErp.Manufacturing.Application.MrpRow>>(m => m.PlanAsync());
        Assert.Equal(40m, plan.Single(r => r.ItemId == pine).Demand); // 10 tables of 4 pine each
    }
}

public class ShopFloorTests(ErpFixture erp) : IClassFixture<ErpFixture>
{
    [Fact]
    public async Task A_released_order_shows_its_operations_in_order_and_records_the_time()
    {
        var saw = await erp.MasterAsync("work-centers", new { code = "WC-SAW", name = "Gergaji", hourlyRate = 50_000 });
        var paint = await erp.MasterAsync("work-centers", new { code = "WC-PAINT", name = "Cat", hourlyRate = 40_000 });
        var routing = await erp.MasterAsync("routings", new { code = "RT-SF", name = "Rak", lines = new object[] { new { operation = "Potong", workCenterId = saw, setupHours = 1, hoursPerUnit = 0.5 }, new { operation = "Cat", workCenterId = paint, hoursPerUnit = 0.25 } } });
        var shelf = await erp.MasterAsync("items", new { code = "SF-SHELF", name = "Rak", purchasePrice = 1 });
        var bom = await erp.MasterAsync("boms", new { code = "BOM-SF", name = "Rak", itemId = shelf, routingId = routing, lines = new[] { new { itemId = erp.Item, qty = 1 } } });
        var wo = await erp.DraftAsync("work-orders", new { bomId = bom, qty = 4, warehouseId = erp.Warehouse });
        await erp.ActAsync("work-orders", wo, DocumentAction.Submit);
        var s = erp.Services; // the service runs as the admin
        var cut = (await erp.Run<BagusErp.Manufacturing.Application.ShopFloorService, List<BagusErp.Manufacturing.Application.JobView>>(f => f.CardsAsync(saw))).Single();
        var painting = (await erp.Run<BagusErp.Manufacturing.Application.ShopFloorService, List<BagusErp.Manufacturing.Application.JobView>>(f => f.CardsAsync(paint))).Single();
        Assert.Equal((3m, true, false, "Rak"), (cut.PlannedHours, cut.Ready, painting.Ready, cut.Item));
        await erp.Run<BagusErp.Manufacturing.Application.ShopFloorService>(f => f.StartAsync(cut.Id));
        await Assert.ThrowsAsync<BusinessRuleException>(() => erp.Run<BagusErp.Manufacturing.Application.ShopFloorService>(f => f.StartAsync(cut.Id)));
        await erp.Run<BagusErp.Manufacturing.Application.ShopFloorService>(f => f.DoneAsync(cut.Id, 4));
        Assert.Empty(await erp.Run<BagusErp.Manufacturing.Application.ShopFloorService, List<BagusErp.Manufacturing.Application.JobView>>(f => f.CardsAsync(saw)));
        Assert.True((await erp.Run<BagusErp.Manufacturing.Application.ShopFloorService, List<BagusErp.Manufacturing.Application.JobView>>(f => f.CardsAsync(paint))).Single().Ready);
    }
}
