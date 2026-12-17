using System.Text.Json.Nodes;
using BagusErp.Abstractions;
using BagusErp.Inventory.Application;
using BagusErp.Inventory.Contracts;
using BagusErp.Inventory.Domain;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Documents;
using BagusErp.Kernel.Platform;
using BagusErp.Manufacturing.Application;
using Microsoft.EntityFrameworkCore;

namespace BagusErp.Tests;

/// <summary>Serial numbers, landed cost and the production schedule.</summary>
public class StockDeepTests(ErpFixture erp) : IClassFixture<ErpFixture>
{
    private static DateOnly Today => ErpFixture.Today;

    private async Task<Guid> ReceiveAsync(Guid item, decimal qty, decimal price, string? serials = null)
    {
        var po = await erp.PostAsync("purchase-orders", await erp.DraftAsync("purchase-orders", new { partnerId = erp.Vendor, warehouseId = erp.Warehouse, lines = new[] { new { itemId = item, qty, unitPrice = price } } }));
        var gr = await erp.ConvertAsync("purchase-orders", po, "goods-receipts");
        if (serials is not null) await EditAsync("goods-receipts", gr, d => d["lines"]![0]!["serials"] = serials);
        return await erp.PostAsync("goods-receipts", gr);
    }

    private async Task EditAsync(string type, Guid id, Action<JsonObject> change)
    {
        var d = await erp.GetAsync(type, id);
        change(d);
        await erp.Run<DocumentService, JsonObject>(s => s.UpdateAsync(type, id, d, (int)d["version"]!));
    }

    private Task<List<string>> InStockAsync(Guid item) => erp.As(erp.Admin, sp => sp.GetRequiredService<ErpDbContext>().Set<SerialNumber>().Where(s => s.ItemId == item && s.WarehouseId != null).OrderBy(s => s.Serial).Select(s => s.Serial).ToListAsync());
    private async Task<Guid> DeliveryAsync(Guid item, decimal qty, string? serials) => await erp.DraftAsync("deliveries", new { partnerId = erp.Customer, warehouseId = erp.Warehouse, lines = new[] { new { itemId = item, qty, serials } } });

    [Fact]
    public async Task Serial_numbers_follow_each_unit_in_and_out()
    {
        var item = await erp.MasterAsync("items", new { code = "LAPTOP", name = "Laptop", purchasePrice = 5_000_000, trackSerial = true });
        await Assert.ThrowsAsync<ValidationException>(() => ReceiveAsync(item, 3, 5_000_000, "SN1, SN2")); // one is missing
        var receipt = await ReceiveAsync(item, 3, 5_000_000, "SN001..SN003");
        Assert.Equal(["SN001", "SN002", "SN003"], await InStockAsync(item));
        await Assert.ThrowsAsync<BusinessRuleException>(() => ReceiveAsync(item, 1, 5_000_000, "sn002")); // already here

        await Assert.ThrowsAsync<BusinessRuleException>(async () => await erp.PostAsync("deliveries", await DeliveryAsync(item, 1, "SN009")));
        var delivery = await erp.PostAsync("deliveries", await DeliveryAsync(item, 2, "SN001\nSN003"));
        Assert.Equal(["SN002"], await InStockAsync(item));
        await Assert.ThrowsAsync<BusinessRuleException>(() => erp.ActAsync("goods-receipts", receipt, DocumentAction.Cancel, "salah"));

        // The return knows which units left.
        var back = await erp.ConvertAsync("deliveries", delivery, "sales-returns");
        Assert.Equal("SN001\nSN003", (await erp.GetAsync("sales-returns", back))["lines"]![0]!["serials"]!.ToString());
        await EditAsync("sales-returns", back, d => { d["lines"]![0]!["qty"] = 1; d["lines"]![0]!["serials"] = "SN003"; });
        await erp.PostAsync("sales-returns", back);
        Assert.Equal(["SN002", "SN003"], await InStockAsync(item));

        var other = await erp.MasterAsync("warehouses", new { code = "W-SN", name = "Cabang" });
        var transfer = await erp.PostAsync("stock-transfers", await erp.DraftAsync("stock-transfers", new { fromWarehouseId = erp.Warehouse, toWarehouseId = other, lines = new[] { new { itemId = item, qty = 1, serials = "SN002" } } }));
        await Assert.ThrowsAsync<BusinessRuleException>(async () => await erp.PostAsync("deliveries", await DeliveryAsync(item, 1, "SN002"))); // it is in the branch now
        await erp.ActAsync("stock-transfers", transfer, DocumentAction.Cancel, "salah");
        await erp.PostAsync("deliveries", await DeliveryAsync(item, 1, "SN002"));
        Assert.Equal(["SN003"], await InStockAsync(item));
        await Assert.ThrowsAsync<BusinessRuleException>(async () => { var i = await erp.GetAsync("items", item); i["trackSerial"] = false; await erp.Run<EntityService, JsonObject>(s => s.SaveAsync("items", item, i)); });
    }

    [Theory]
    [InlineData("A1, A2; A3\nA4", 4)]
    [InlineData("AB-098..AB-101", 4)]
    [InlineData("", 0)]
    [InlineData("A1, a1", -1)]
    [InlineData("A5..A1", -1)]
    [InlineData("A1..B2", -1)]
    [InlineData("A1..A99999", -1)]
    public void Serial_numbers_can_be_typed_as_lists_and_ranges(string text, int count)
    {
        if (count < 0) { Assert.Throws<ValidationException>(() => SerialText.Parse(text)); return; }
        var all = SerialText.Parse(text);
        Assert.Equal(count, all.Count);
        if (text.StartsWith("AB", StringComparison.Ordinal)) Assert.Equal(["AB-098", "AB-099", "AB-100", "AB-101"], all);
    }

    [Theory]
    [InlineData("Average")]
    [InlineData("Fifo")]
    public async Task Landed_cost_goes_to_the_stock_that_is_left_and_to_the_cost_of_what_was_sold(string costing)
    {
        var item = await erp.MasterAsync("items", new { code = "IMP-" + costing, name = "Barang impor", purchasePrice = 1_000, costing });
        var receipt = await ReceiveAsync(item, 10, 1_000);
        await erp.PostAsync("deliveries", await DeliveryAsync(item, 4, null));
        decimal cogs = await erp.BalanceAsync("cogs"), expense = await erp.BalanceAsync("expense"), inventory = await erp.BalanceAsync("inventory");
        var draft = await erp.ConvertAsync("goods-receipts", receipt, "landed-costs");
        await EditAsync("landed-costs", draft, d => d["lines"] = new JsonArray(new JsonObject { ["description"] = "Bea masuk", ["amount"] = 1_500 }, new JsonObject { ["description"] = "Ongkos kapal", ["amount"] = 501 }));
        var id = await erp.PostAsync("landed-costs", draft);
        Assert.Equal((6m, 7_201m), await erp.StockAsync(item)); // 6 of 10 units carry 6/10 of 2,001
        Assert.Equal((800m, -2_001m, 1_201m), (await erp.BalanceAsync("cogs") - cogs, await erp.BalanceAsync("expense") - expense, await erp.BalanceAsync("inventory") - inventory));
        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => erp.ActAsync("goods-receipts", receipt, DocumentAction.Cancel, "salah"));
        Assert.Contains("LC", ex.Message);

        await erp.ActAsync("landed-costs", id, DocumentAction.Cancel, "salah");
        Assert.Equal((6m, 6_000m), await erp.StockAsync(item));
        Assert.Equal((cogs, expense, inventory), (await erp.BalanceAsync("cogs"), await erp.BalanceAsync("expense"), await erp.BalanceAsync("inventory")));
        await erp.PostAsync("deliveries", await DeliveryAsync(item, 6, null)); // the layers still agree with the balance
        Assert.Equal((0m, 0m), await erp.StockAsync(item));
        Assert.Equal(0, await erp.OutOfBalanceAsync());
    }

    [Fact]
    public async Task Landed_cost_is_shared_by_value_or_quantity_over_the_items_of_the_receipt()
    {
        Guid a = await erp.MasterAsync("items", new { code = "LC-A", name = "Mahal" }), b = await erp.MasterAsync("items", new { code = "LC-B", name = "Murah" });
        var po = await erp.PostAsync("purchase-orders", await erp.DraftAsync("purchase-orders", new { partnerId = erp.Vendor, warehouseId = erp.Warehouse, lines = new[] { new { itemId = a, qty = 1, unitPrice = 9_000 }, new { itemId = b, qty = 3, unitPrice = 1_000 } } }));
        var receipt = await erp.PostAsync("goods-receipts", await erp.ConvertAsync("purchase-orders", po, "goods-receipts"));
        Task<Guid> Cost(string by) => erp.DraftAsync("landed-costs", new { receiptId = receipt, shareBy = by, lines = new[] { new { description = "Asuransi", amount = 1_200 } } });
        await erp.PostAsync("landed-costs", await Cost("Value"));
        Assert.Equal((9_900m, 3_300m), ((await erp.StockAsync(a)).Value, (await erp.StockAsync(b)).Value));
        await erp.PostAsync("landed-costs", await Cost("Quantity"));
        Assert.Equal((10_200m, 4_200m), ((await erp.StockAsync(a)).Value, (await erp.StockAsync(b)).Value));
    }

    [Fact]
    public void The_schedule_fills_days_in_order_of_urgency_and_never_overbooks()
    {
        Guid saw = Guid.NewGuid(), paint = Guid.NewGuid(), urgent = Guid.NewGuid(), later = Guid.NewGuid();
        var friday = new DateOnly(2026, 1, 2);
        Scheduler.Job Make(Guid id, DateOnly due, decimal sawing) => new(id, friday, due, [new(saw, "Potong", sawing), new(paint, "Cat", 4)]);
        var plan = Scheduler.Plan([Make(later, new(2026, 2, 1), 10), Make(urgent, new(2026, 1, 5), 12)], new Dictionary<Guid, decimal> { [saw] = 8, [paint] = 8 }, friday);
        Scheduler.Slot Of(Guid job, int step) => plan.Single(s => s.JobId == job && s.Step == step);
        Assert.Equal((friday, new DateOnly(2026, 1, 5)), (Of(urgent, 1).Start, Of(urgent, 1).End)); // 8 hours on Friday, 4 on Monday
        Assert.Equal(new DateOnly(2026, 1, 5), Of(urgent, 2).Start);
        Assert.Equal((new DateOnly(2026, 1, 5), new DateOnly(2026, 1, 6)), (Of(later, 1).Start, Of(later, 1).End)); // what is left of Monday, then Tuesday
        Assert.Equal(new DateOnly(2026, 1, 6), Of(later, 2).End);
        Assert.Throws<BusinessRuleException>(() => Scheduler.Plan([Make(urgent, friday, 1)], new Dictionary<Guid, decimal> { [saw] = 8 }, friday));
    }

    [Fact]
    public async Task Saving_the_schedule_moves_the_dates_and_keeps_the_day_it_is_needed()
    {
        var center = await erp.MasterAsync("work-centers", new { code = "WC-S", name = "Mesin", hoursPerDay = 5 });
        var routing = await erp.MasterAsync("routings", new { code = "RT-S", name = "Rute", lines = new[] { new { operation = "Rakit", workCenterId = center, hoursPerUnit = 1 } } });
        var made = await erp.MasterAsync("items", new { code = "JADI-S", name = "Barang jadi", isManufactured = true });
        var bom = await erp.MasterAsync("boms", new { code = "BOM-S", name = "Resep", itemId = made, routingId = routing, lines = new[] { new { itemId = erp.Item, qty = 1 } } });
        Guid first = await erp.DraftAsync("work-orders", new { bomId = bom, qty = 5, warehouseId = erp.Warehouse, neededBy = Today.AddDays(30) }), second = await erp.DraftAsync("work-orders", new { bomId = bom, qty = 10, warehouseId = erp.Warehouse, neededBy = Today.AddDays(1) });
        var plan = await erp.Run<ScheduleService, List<ScheduledOrder>>(s => s.PlanAsync());
        Assert.True(plan.Single(p => p.Id == second).End < plan.Single(p => p.Id == first).Start);
        Assert.True(plan.Single(p => p.Id == second).DaysLate > 0 || Today.DayOfWeek is DayOfWeek.Monday or DayOfWeek.Tuesday or DayOfWeek.Wednesday or DayOfWeek.Thursday);
        Assert.True(await erp.Run<ScheduleService, int>(s => s.ApplyAsync()) >= 1);
        var saved = await erp.GetAsync("work-orders", first);
        Assert.Equal((plan.Single(p => p.Id == first).Start.ToString("yyyy-MM-dd"), Today.AddDays(30).ToString("yyyy-MM-dd")), (saved["plannedStart"]!.ToString(), saved["neededBy"]!.ToString()));
        Assert.Equal(0, await erp.Run<ScheduleService, int>(s => s.ApplyAsync()));
        await Assert.ThrowsAsync<ForbiddenException>(() => erp.As(erp.User("tamu", 0, [], ScheduleService.Read), sp => sp.GetRequiredService<ScheduleService>().ApplyAsync()));
    }
}

/// <summary>Batches with expiry dates.</summary>
public class BatchTests(ErpFixture erp) : IClassFixture<ErpFixture>
{
    [Fact]
    public async Task Deliveries_take_the_batch_that_expires_first_and_never_an_expired_one()
    {
        var today = ErpFixture.Today;
        var milk = await erp.MasterAsync("items", new { code = "BT-MILK", name = "Susu", trackBatch = true, purchasePrice = 10_000 });
        async Task Receive(string batch, decimal qty, DateOnly expires)
        {
            var po = await erp.PostAsync("purchase-orders", await erp.DraftAsync("purchase-orders", new { partnerId = erp.Vendor, warehouseId = erp.Warehouse, lines = new[] { new { itemId = milk, qty, unitPrice = 10_000 } } }));
            var gr = await erp.ConvertAsync("purchase-orders", po, "goods-receipts");
            var d = await erp.GetAsync("goods-receipts", gr);
            (d["lines"]![0]!["batchNo"], d["lines"]![0]!["expiresOn"]) = (batch, expires.ToString("yyyy-MM-dd"));
            await erp.Run<DocumentService, JsonObject>(s => s.UpdateAsync("goods-receipts", gr, d, (int)d["version"]!));
            await erp.PostAsync("goods-receipts", gr);
        }
        await Receive("LATE", 10, today.AddDays(60));
        await Receive("SOON", 4, today.AddDays(5));
        await Receive("GONE", 3, today.AddDays(-1));
        Task<Guid> Deliver(decimal qty, string? batch = null) => erp.DraftAsync("deliveries", new { partnerId = erp.Customer, warehouseId = erp.Warehouse, lines = new[] { new { itemId = milk, qty, batchNo = batch } } });

        var d1 = await erp.PostAsync("deliveries", await Deliver(6));
        var moved = await erp.As(erp.Admin, sp => sp.GetRequiredService<ErpDbContext>().Set<StockMove>().Where(m => m.SourceId == d1).OrderBy(m => m.BatchNo).Select(m => new { m.BatchNo, m.Qty }).ToListAsync());
        Assert.Equal([("LATE", -2m), ("SOON", -4m)], moved.Select(m => (m.BatchNo!, m.Qty)));
        await Assert.ThrowsAsync<BusinessRuleException>(async () => await erp.PostAsync("deliveries", await Deliver(1, "GONE")));
        await Assert.ThrowsAsync<BusinessRuleException>(async () => await erp.PostAsync("deliveries", await Deliver(9))); // 8 usable, 3 expired
        var batch = await erp.As(erp.Admin, sp => sp.GetRequiredService<ErpDbContext>().Set<Batch>().SingleAsync(b => b.ItemId == milk && b.BatchNo == "SOON"));
        Assert.Equal(today.AddDays(5), batch.ExpiresOn);
    }
}

/// <summary>Several units per item.</summary>
public class UnitTests(ErpFixture erp) : IClassFixture<ErpFixture>
{
    [Fact]
    public async Task Boxes_are_bought_and_pieces_sold_while_stock_counts_pieces()
    {
        var soap = await erp.MasterAsync("items", new { code = "UN-SOAP", name = "Sabun", uom = "PCS", salesPrice = 5_000, purchasePrice = 3_000 });
        await erp.MasterAsync("item-units", new { code = "UN-SOAP-BOX", name = "Dus isi 24", itemId = soap, unit = "box", factor = 24 });
        await Assert.ThrowsAsync<ValidationException>(() => erp.MasterAsync("item-units", new { code = "UN-SOAP-PCS", name = "Pcs", itemId = soap, unit = "pcs", factor = 1 }));
        var po = await erp.PostAsync("purchase-orders", await erp.DraftAsync("purchase-orders", new { partnerId = erp.Vendor, warehouseId = erp.Warehouse, lines = new[] { new { itemId = soap, qty = 2, unit = "BOX" } } }));
        Assert.Equal(72_000m, (decimal)(await erp.GetAsync("purchase-orders", po))["lines"]![0]!["unitPrice"]!); // 24 × 3 000
        await erp.PostAsync("goods-receipts", await erp.ConvertAsync("purchase-orders", po, "goods-receipts"));
        Assert.Equal((48m, 144_000m), await erp.StockAsync(soap));

        var order = await erp.PostAsync("sales-orders", await erp.DraftAsync("sales-orders", new { partnerId = erp.Customer, warehouseId = erp.Warehouse, lines = new object[] { new { itemId = soap, qty = 1, unit = "box" }, new { itemId = soap, qty = 5 } } }));
        var delivery = await erp.PostAsync("deliveries", await erp.ConvertAsync("sales-orders", order, "deliveries"));
        Assert.Equal(19m, (await erp.StockAsync(soap)).Qty);
        var back = await erp.ConvertAsync("deliveries", delivery, "sales-returns");
        var d = await erp.GetAsync("sales-returns", back);
        d["lines"]!.AsArray().RemoveAt(1);
        await erp.Run<DocumentService, JsonObject>(s => s.UpdateAsync("sales-returns", back, d, (int)d["version"]!));
        await erp.PostAsync("sales-returns", back);
        Assert.Equal((43m, 129_000m), await erp.StockAsync(soap)); // the box came back at its cost
        await Assert.ThrowsAsync<ValidationException>(() => erp.DraftAsync("sales-orders", new { partnerId = erp.Customer, lines = new[] { new { itemId = soap, qty = 1, unit = "PALLET" } } }));
    }
}

public class VariantTests(ErpFixture erp) : IClassFixture<ErpFixture>
{
    [Fact]
    public async Task Variants_are_made_once_per_combination()
    {
        var shirt = await erp.MasterAsync("items", new { code = "KAOS", name = "Kaos", salesPrice = 80_000, category = "Pakaian" });
        var made = await erp.Run<BagusErp.Inventory.Application.VariantService, List<string>>(v => v.MakeAsync(shirt, new Dictionary<string, string[]> { ["Ukuran"] = ["S", "M", "L"], ["Warna"] = ["Merah", "Biru"] }));
        Assert.Equal(6, made.Count);
        Assert.Contains("KAOS-M-BIRU", made);
        var again = await erp.Run<BagusErp.Inventory.Application.VariantService, List<string>>(v => v.MakeAsync(shirt, new Dictionary<string, string[]> { ["Ukuran"] = ["S", "M", "L", "XL"], ["Warna"] = ["Merah", "Biru"] }));
        Assert.Equal(["KAOS-XL-MERAH", "KAOS-XL-BIRU"], again);
        var variant = await erp.As(erp.Admin, sp => sp.GetRequiredService<ErpDbContext>().Set<BagusErp.Inventory.Domain.Item>().SingleAsync(i => i.Code == "KAOS-M-BIRU"));
        Assert.Equal((shirt, "Ukuran: M; Warna: Biru", 80_000m, "Pakaian"), (variant.TemplateId!.Value, variant.Attributes!, variant.SalesPrice, variant.Category!));
        await Assert.ThrowsAsync<BusinessRuleException>(() => erp.Run<BagusErp.Inventory.Application.VariantService, List<string>>(v => v.MakeAsync(variant.Id, new Dictionary<string, string[]> { ["X"] = ["1"] })));
    }
}

public class ReservationTests(ErpFixture erp) : IClassFixture<ErpFixture>
{
    [Fact]
    public async Task An_order_keeps_its_stock_from_other_deliveries_until_it_is_delivered()
    {
        await erp.Run<ParameterService>(p => p.SetAsync(BagusErp.Sales.Application.SalesOrderHandler.Reserve, "true"));
        var lamp = await erp.MasterAsync("items", new { code = "RS-LAMP", name = "Lampu", purchasePrice = 1_000 });
        await erp.BuyAsync(lamp, 10, 1_000);
        var order = await erp.PostAsync("sales-orders", await erp.DraftAsync("sales-orders", new { partnerId = erp.Customer, warehouseId = erp.Warehouse, lines = new[] { new { itemId = lamp, qty = 7, unitPrice = 5_000 } } }));
        Task<Guid> Direct(decimal qty) => erp.DraftAsync("deliveries", new { partnerId = erp.Customer, warehouseId = erp.Warehouse, lines = new[] { new { itemId = lamp, qty } } });
        await Assert.ThrowsAsync<BusinessRuleException>(async () => await erp.PostAsync("deliveries", await Direct(4))); // 3 are free
        await erp.PostAsync("deliveries", await Direct(3));

        var part = await erp.ConvertAsync("sales-orders", order, "deliveries");
        var d = await erp.GetAsync("deliveries", part);
        d["lines"]![0]!["qty"] = 5;
        await erp.Run<DocumentService, JsonObject>(s => s.UpdateAsync("deliveries", part, d, (int)d["version"]!));
        await erp.PostAsync("deliveries", part);
        var left = await erp.As(erp.Admin, sp => sp.GetRequiredService<ErpDbContext>().Set<StockReservation>().Where(r => r.OrderId == order).SumAsync(r => r.Qty));
        Assert.Equal(2m, left);
        await erp.ActAsync("sales-orders", order, DocumentAction.Cancel, "batal").ContinueWith(_ => { });
        await erp.Run<ParameterService>(p => p.SetAsync(BagusErp.Sales.Application.SalesOrderHandler.Reserve, "false"));
    }
}

public class ScannerTests(ErpFixture erp) : IClassFixture<ErpFixture>
{
    [Fact]
    public async Task The_barcode_screen_knows_item_and_pack_barcodes_and_says_everything_in_both_languages()
    {
        var soap = await erp.MasterAsync("items", new { code = "SC-SOAP", name = "Sabun", barcode = "8991111", purchasePrice = 1 });
        await erp.MasterAsync("item-units", new { code = "SC-SOAP-BOX", name = "Dus", itemId = soap, unit = "BOX", factor = 24, barcode = "8992222" });
        var c = await erp.Run<BagusErp.Inventory.Application.ScannerService, BagusErp.Inventory.Application.ScanCatalog>(s => s.CatalogAsync());
        Assert.Equal(1m, c.Codes.Single(x => x.Code == "8991111").Factor);
        Assert.Equal((soap, 24m), (c.Codes.Single(x => x.Code == "8992222").ItemId, c.Codes.Single(x => x.Code == "8992222").Factor));
        Assert.Contains(c.Codes, x => x.Code == "SC-SOAP");
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "Bagus.ERP.slnx"))) root = Path.GetDirectoryName(root)!;
        var script = File.ReadAllText(Path.Combine(root, "src/Host/BagusErp.Web/wwwroot/scan/scan.js"));
        var used = System.Text.RegularExpressions.Regex.Matches(script, "(?<![\\w.])t\\(\"([^\"]+)\"\\)").Select(m => m.Groups[1].Value).Distinct();
        Assert.DoesNotContain(used, u => !BagusErp.Inventory.Application.ScannerService.Texts.Contains(u));
        Assert.Equal(BagusErp.Inventory.Application.ScannerService.Texts.Length, c.Texts.Count);
    }
}
