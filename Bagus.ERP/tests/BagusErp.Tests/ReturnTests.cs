using System.Text.Json.Nodes;
using BagusErp.Abstractions;
using BagusErp.Finance.Contracts;
using BagusErp.Finance.Domain;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Documents;
using BagusErp.Kernel.Platform;
using Microsoft.EntityFrameworkCore;

namespace BagusErp.Tests;

public class ReturnTests(ErpFixture erp) : IClassFixture<ErpFixture>
{
    private static readonly string[] Accounts = ["receivable", "payable", "inventory", "cogs", "sales", "vat-out", "vat-in", "grni", "price-variance"];

    private async Task<Dictionary<string, decimal>> BooksAsync()
    {
        var b = new Dictionary<string, decimal>();
        foreach (var a in Accounts) b[a] = await erp.BalanceAsync(a);
        return b;
    }

    private async Task MovedAsync(Dictionary<string, decimal> before, params (string Key, decimal Amount)[] expected)
    {
        var now = await BooksAsync();
        foreach (var a in Accounts) Assert.True(now[a] - before[a] == expected.Where(e => e.Key == a).Sum(e => e.Amount), $"{a}: {now[a] - before[a]}");
        Assert.Equal(0, await erp.OutOfBalanceAsync());
    }

    private async Task<Guid> WithQtyAsync(string key, Guid id, decimal qty, decimal? price = null)
    {
        var doc = await erp.GetAsync(key, id);
        doc["lines"]![0]!["qty"] = qty;
        if (price is not null) doc["lines"]![0]!["unitPrice"] = price;
        await erp.Run<DocumentService>(s => s.UpdateAsync(key, id, doc));
        return id;
    }

    private async Task<(Guid Delivery, Guid Invoice)> SellAsync(Guid item, decimal qty, decimal cost = 60_000)
    {
        await erp.BuyAsync(item, qty, cost);
        var so = await erp.PostAsync("sales-orders", await erp.DraftAsync("sales-orders", new { partnerId = erp.Customer, warehouseId = erp.Warehouse, lines = new[] { new { itemId = item, qty } } }));
        var delivery = await erp.PostAsync("deliveries", await erp.ConvertAsync("sales-orders", so, "deliveries"));
        return (delivery, await erp.PostAsync("sales-invoices", await erp.ConvertAsync("deliveries", delivery, "sales-invoices")));
    }

    [Fact]
    public async Task Customer_return_and_credit_note()
    {
        var item = await erp.MasterAsync("items", new { code = "RET-1", name = "Retur", salesPrice = 100_000, purchasePrice = 60_000, taxCode = "PPN" });
        var (delivery, invoice) = await SellAsync(item, 3, 33_333); // 99,999: does not divide evenly after FIFO/average rounding
        var books = await BooksAsync();

        var back = await erp.PostAsync("sales-returns", await WithQtyAsync("sales-returns", await erp.ConvertAsync("deliveries", delivery, "sales-returns"), 2));
        Assert.Equal((2m, 66_666m), await erp.StockAsync(item));
        await MovedAsync(books, ("inventory", 66_666), ("cogs", -66_666));
        // Only one piece is left to return
        Assert.Equal(1, (decimal)(await erp.GetAsync("sales-returns", await erp.ConvertAsync("deliveries", delivery, "sales-returns")))["lines"]![0]!["qty"]!);
        await Assert.ThrowsAsync<BusinessRuleException>(async () => await erp.PostAsync("sales-returns", await WithQtyAsync("sales-returns", await erp.ConvertAsync("deliveries", delivery, "sales-returns"), 2)));

        var credit = await erp.PostAsync("credit-notes", await WithQtyAsync("credit-notes", await erp.ConvertAsync("sales-invoices", invoice, "credit-notes"), 2));
        await MovedAsync(books, ("inventory", 66_666), ("cogs", -66_666), ("sales", 200_000), ("vat-out", 22_000), ("receivable", -222_000));
        Assert.Equal(222_000, (decimal)(await erp.GetAsync("sales-invoices", invoice))["credited"]!);
        await Assert.ThrowsAsync<BusinessRuleException>(() => erp.ActAsync("sales-invoices", invoice, DocumentAction.Cancel, "salah"));
        await Assert.ThrowsAsync<BusinessRuleException>(async () => await erp.PostAsync("credit-notes", await WithQtyAsync("credit-notes", await erp.ConvertAsync("sales-invoices", invoice, "credit-notes"), 1, 900_000)));

        // Cancelling both brings the books back
        await erp.ActAsync("credit-notes", credit, DocumentAction.Cancel, "salah");
        await erp.ActAsync("sales-returns", back, DocumentAction.Cancel, "salah");
        await MovedAsync(books);
        Assert.Equal((0m, 0m), await erp.StockAsync(item));
        await erp.ActAsync("sales-invoices", invoice, DocumentAction.Cancel, "salah");
        await erp.ActAsync("deliveries", delivery, DocumentAction.Cancel, "salah");
    }

    [Fact]
    public async Task Credit_for_a_paid_invoice_is_owed_to_the_customer()
    {
        var (_, invoice) = await SellAsync(erp.Item, 2);
        var open = await erp.Run<ISubledger, Guid?>(s => s.FindAsync("sales-invoices", invoice));
        var bank = await erp.As(erp.Admin, sp => sp.GetRequiredService<ErpDbContext>().Set<Account>().Where(a => a.SystemKey == "bank").Select(a => a.Id).FirstAsync());
        await erp.PostAsync("payments", await erp.DraftAsync("payments", new { direction = "Receive", partnerId = erp.Customer, accountId = bank, amount = 150_000, lines = new[] { new { openItemId = open, amount = 150_000 } } }));
        var books = await BooksAsync();
        // 222,000 invoiced, 72,000 still open: a full credit settles that and leaves 150,000 to pay back
        var credit = await erp.PostAsync("credit-notes", await erp.ConvertAsync("sales-invoices", invoice, "credit-notes"));
        await MovedAsync(books, ("sales", 200_000), ("vat-out", 22_000), ("receivable", -72_000), ("payable", -150_000));
        var owed = await erp.Run<ISubledger, Guid?>(s => s.FindAsync("credit-notes", credit));
        var refund = await erp.PostAsync("payments", await erp.DraftAsync("payments", new { direction = "Pay", partnerId = erp.Customer, accountId = bank, amount = 150_000, lines = new[] { new { openItemId = owed, amount = 150_000 } } }));
        Assert.Equal(books["payable"], await erp.BalanceAsync("payable"));
        await Assert.ThrowsAsync<BusinessRuleException>(() => erp.ActAsync("credit-notes", credit, DocumentAction.Cancel, "salah"));
        await erp.ActAsync("payments", refund, DocumentAction.Cancel, "salah");
        await erp.ActAsync("credit-notes", credit, DocumentAction.Cancel, "salah");
        await MovedAsync(books);
    }

    [Fact]
    public async Task Vendor_return_before_and_after_the_invoice()
    {
        var item = await erp.MasterAsync("items", new { code = "RET-2", name = "Retur beli", salesPrice = 100_000, purchasePrice = 50_000, taxCode = "PPN" });
        var books = await BooksAsync();
        var receipt = await erp.BuyAsync(item, 10, 50_000);
        var first = await erp.PostAsync("purchase-returns", await WithQtyAsync("purchase-returns", await erp.ConvertAsync("goods-receipts", receipt, "purchase-returns"), 4));
        await MovedAsync(books, ("inventory", 300_000), ("grni", -300_000));
        // The vendor can only bill the six that stayed
        var invoice = await erp.PostAsync("purchase-invoices", await erp.ConvertAsync("goods-receipts", receipt, "purchase-invoices"));
        Assert.Equal(6, (decimal)(await erp.GetAsync("purchase-invoices", invoice))["lines"]![0]!["qty"]!);
        await MovedAsync(books, ("inventory", 300_000), ("vat-in", 33_000), ("payable", -333_000));

        var second = await erp.PostAsync("purchase-returns", await WithQtyAsync("purchase-returns", await erp.ConvertAsync("goods-receipts", receipt, "purchase-returns"), 1));
        var debit = await erp.PostAsync("debit-notes", await WithQtyAsync("debit-notes", await erp.ConvertAsync("purchase-invoices", invoice, "debit-notes"), 1));
        await MovedAsync(books, ("inventory", 250_000), ("vat-in", 27_500), ("payable", -277_500));
        Assert.Equal((5m, 250_000m), await erp.StockAsync(item));
        await Assert.ThrowsAsync<BusinessRuleException>(() => erp.ActAsync("goods-receipts", receipt, DocumentAction.Cancel, "salah"));

        await erp.ActAsync("debit-notes", debit, DocumentAction.Cancel, "salah");
        await erp.ActAsync("purchase-returns", second, DocumentAction.Cancel, "salah");
        await erp.ActAsync("purchase-invoices", invoice, DocumentAction.Cancel, "salah");
        await erp.ActAsync("purchase-returns", first, DocumentAction.Cancel, "salah");
        await erp.ActAsync("goods-receipts", receipt, DocumentAction.Cancel, "salah");
        await MovedAsync(books);
    }

    [Fact]
    public async Task Vendor_return_at_another_cost_goes_to_price_variance()
    {
        var item = await erp.MasterAsync("items", new { code = "RET-3", name = "Retur rata-rata", salesPrice = 100_000, purchasePrice = 50_000, taxCode = "PPN" });
        await erp.BuyAsync(item, 10, 40_000);
        var receipt = await erp.BuyAsync(item, 10, 60_000); // average is now 50,000
        var books = await BooksAsync();
        await erp.PostAsync("purchase-returns", await WithQtyAsync("purchase-returns", await erp.ConvertAsync("goods-receipts", receipt, "purchase-returns"), 2));
        await MovedAsync(books, ("inventory", -100_000), ("grni", 120_000), ("price-variance", -20_000));
    }

    [Fact]
    public async Task Returns_must_come_from_their_source()
    {
        var (delivery, _) = await SellAsync(erp.Item, 1);
        await Assert.ThrowsAsync<ValidationException>(() => erp.DraftAsync("sales-returns", new { partnerId = erp.Customer, deliveryId = Guid.NewGuid(), lines = new[] { new { itemId = erp.Item, qty = 1 } } }));
        await Assert.ThrowsAsync<ValidationException>(async () => await erp.PostAsync("sales-returns", await erp.DraftAsync("sales-returns", new { partnerId = erp.Customer, deliveryId = delivery, lines = new[] { new { itemId = erp.Item, qty = 1 } } })));
    }

    [Fact]
    public void Shares_add_up_to_the_whole()
    {
        decimal total = 0, done = 0;
        foreach (var take in new[] { 1m, 1m, 1m }) { total += TradeSupport.Share(100, 3, done, take); done += take; }
        Assert.Equal(100, total);
    }
}

public class ClockTests(ErpFixture erp) : IClassFixture<ErpFixture>
{
    [Fact]
    public void Day_and_label_follow_the_zone()
    {
        var utc = new DateTime(2026, 12, 16, 18, 30, 0, DateTimeKind.Utc);
        Assert.Matches("^17 Des 2026 01.30 WIB$", In("id-ID", () => ErpClock.Show(utc, "Asia/Jakarta"))); // the separator depends on the ICU version
        Assert.Equal("17 Dec 2026 02:30 WITA", In("en-US", () => ErpClock.Show(utc, "Asia/Makassar")));
        Assert.Equal("17 Dec 2026 03:30 WIT", In("en-US", () => ErpClock.Show(utc, "Asia/Jayapura")));
        Assert.Equal("16 Dec 2026 13:30 UTC-05:00", In("en-US", () => ErpClock.Show(utc, "America/New_York")));
        Assert.Equal(utc, ErpClock.ToUtc(ErpClock.ToLocal(utc, "Asia/Makassar"), "Asia/Makassar"));
    }

    private static T In<T>(string culture, Func<T> work)
    {
        var old = System.Globalization.CultureInfo.CurrentCulture;
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo(culture);
        try { return work(); } finally { System.Globalization.CultureInfo.CurrentCulture = old; }
    }

    [Fact]
    public async Task New_documents_take_the_date_of_the_company()
    {
        // Two zones 25 hours apart are never on the same date.
        var date = new Dictionary<string, DateOnly>();
        foreach (var zone in new[] { "Pacific/Kiritimati", "Pacific/Pago_Pago" })
        {
            var who = new ErpContext();
            who.CopyFrom(erp.Admin);
            who.TimeZone = zone;
            var doc = await erp.As(who, sp => sp.GetRequiredService<DocumentService>().CreateAsync("sales-orders", ErpFixture.Json(new { partnerId = erp.Customer, warehouseId = erp.Warehouse, lines = new[] { new { itemId = erp.Service, qty = 1 } } })));
            date[zone] = DateOnly.Parse(doc["date"]!.ToString());
        }
        Assert.True(date["Pacific/Kiritimati"] > date["Pacific/Pago_Pago"]);
    }

    [Fact]
    public async Task Unknown_zone_is_refused()
    {
        await Assert.ThrowsAsync<ValidationException>(() => erp.MasterAsync("companies", new { code = "TZ", name = "Zona", timeZone = "Asia/Bekasi" }));
        Assert.NotEqual(Guid.Empty, await erp.MasterAsync("companies", new { code = "TZ2", name = "Zona", timeZone = "Asia/Makassar" }));
    }
}
