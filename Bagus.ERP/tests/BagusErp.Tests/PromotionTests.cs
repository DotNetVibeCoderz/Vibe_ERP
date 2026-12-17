using BagusErp.Abstractions;

namespace BagusErp.Tests;

/// <summary>Promotions and coupons.</summary>
public class PromotionTests(ErpFixture erp) : IClassFixture<ErpFixture>
{
    [Fact]
    public async Task The_best_fitting_discount_is_given_and_a_coupon_is_used_up()
    {
        var lamp = await erp.MasterAsync("items", new { code = "PR-LAMP", name = "Lampu", category = "Lampu", salesPrice = 100_000, type = "Service" });
        var desk = await erp.MasterAsync("items", new { code = "PR-DESK", name = "Meja", category = "Meja", salesPrice = 1_000_000, type = "Service" });
        var today = ErpFixture.Today;
        await erp.MasterAsync("promotions", new { code = "LAMPU10", name = "Lampu 10%", category = "Lampu", discountPct = 10, from = today.AddDays(-1), to = today.AddDays(7) });
        await erp.MasterAsync("promotions", new { code = "LAMPU-GROSIR", name = "Lampu grosir", itemId = lamp, discountPct = 15, minQty = 10 });
        await erp.MasterAsync("promotions", new { code = "OLD", name = "Lama", category = "Meja", discountPct = 50, to = today.AddDays(-1) });
        await erp.MasterAsync("promotions", new { code = "HEMAT", name = "Kupon hemat", discountPct = 20, couponCode = "HEMAT20", maxUses = 1 });

        async Task<decimal[]> Discounts(string? coupon, params (Guid Item, decimal Qty, decimal Disc)[] lines)
        {
            var id = await erp.DraftAsync("sales-invoices", new { partnerId = erp.Customer, couponCode = coupon, lines = lines.Select(l => new { itemId = l.Item, qty = l.Qty, discountPct = l.Disc }).ToArray() });
            return [.. (await erp.GetAsync("sales-invoices", id))["lines"]!.AsArray().Select(l => (decimal)l!["discountPct"]!)];
        }
        Assert.Equal([10m, 15m, 0m, 5m], await Discounts(null, (lamp, 1, 0), (lamp, 12, 0), (desk, 1, 0), (lamp, 1, 5)));
        Assert.Equal([20m, 20m], await Discounts("hemat20", (lamp, 1, 0), (desk, 1, 0)));
        await Assert.ThrowsAsync<ValidationException>(() => Discounts("SALAH", (desk, 1, 0)));

        var first = await erp.DraftAsync("sales-invoices", new { partnerId = erp.Customer, couponCode = "HEMAT20", lines = new[] { new { itemId = desk, qty = 1 } } });
        var second = await erp.DraftAsync("sales-invoices", new { partnerId = erp.Customer, couponCode = "HEMAT20", lines = new[] { new { itemId = desk, qty = 1 } } });
        await erp.PostAsync("sales-invoices", first);
        await Assert.ThrowsAsync<BusinessRuleException>(() => erp.PostAsync("sales-invoices", second));
        await erp.ActAsync("sales-invoices", first, DocumentAction.Cancel, "salah");
        await erp.ActAsync("sales-invoices", second, DocumentAction.Post); // the cancelled invoice gave its use back
    }
}

/// <summary>Sales contracts.</summary>
public class ContractTests(ErpFixture erp) : IClassFixture<ErpFixture>
{
    [Fact]
    public async Task Orders_from_a_contract_keep_its_price_and_cannot_exceed_its_quantity()
    {
        var chair = await erp.MasterAsync("items", new { code = "SC-CHAIR", name = "Kursi", salesPrice = 1_500_000, type = "Service" });
        var contract = await erp.PostAsync("sales-contracts", await erp.DraftAsync("sales-contracts", new { partnerId = erp.Customer, validUntil = ErpFixture.Today.AddMonths(6), lines = new[] { new { itemId = chair, qty = 100, unitPrice = 1_200_000 } } }));
        var first = await erp.ConvertAsync("sales-contracts", contract, "sales-orders");
        var d = await erp.GetAsync("sales-orders", first);
        Assert.Equal(1_200_000m, (decimal)d["lines"]![0]!["unitPrice"]!);
        d["lines"]![0]!["qty"] = 60;
        d["lines"]![0]!["unitPrice"] = 1_500_000; // the contract price wins
        await erp.Run<BagusErp.Kernel.Documents.DocumentService, System.Text.Json.Nodes.JsonObject>(s => s.UpdateAsync("sales-orders", first, d, (int)d["version"]!));
        await erp.PostAsync("sales-orders", first);
        Assert.Equal(1_200_000m, (decimal)(await erp.GetAsync("sales-orders", first))["lines"]![0]!["unitPrice"]!);

        var second = await erp.ConvertAsync("sales-contracts", contract, "sales-orders");
        Assert.Equal(40m, (decimal)(await erp.GetAsync("sales-orders", second))["lines"]![0]!["qty"]!);
        var e = await erp.GetAsync("sales-orders", second);
        e["lines"]![0]!["qty"] = 41;
        await erp.Run<BagusErp.Kernel.Documents.DocumentService, System.Text.Json.Nodes.JsonObject>(s => s.UpdateAsync("sales-orders", second, e, (int)e["version"]!));
        await Assert.ThrowsAsync<BusinessRuleException>(() => erp.PostAsync("sales-orders", second));
        await Assert.ThrowsAsync<BusinessRuleException>(() => erp.ActAsync("sales-contracts", contract, DocumentAction.Cancel, "salah"));
        await erp.ActAsync("sales-orders", first, DocumentAction.Cancel, "salah");
        await erp.ActAsync("sales-orders", second, DocumentAction.Post); // 41 fits again
    }
}
