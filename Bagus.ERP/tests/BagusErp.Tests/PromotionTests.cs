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
