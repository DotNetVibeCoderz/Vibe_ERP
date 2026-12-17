using System.Text.Json;
using System.Text.Json.Nodes;
using BagusErp.Abstractions;
using BagusErp.Finance.Contracts;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Documents;
using BagusErp.Kernel.Platform;
using BagusErp.Sales.Application;
using BagusErp.Sales.Domain;
using Microsoft.EntityFrameworkCore;

namespace BagusErp.Tests;

/// <summary>Sales commission and the offline till.</summary>
public class CommissionTests(ErpFixture erp) : IClassFixture<ErpFixture>
{
    private Task<Guid> PersonAsync(string code, CommissionBasis basis, decimal rate, Guid? partner = null) => erp.MasterAsync("sales-people", new { code, name = code, ratePct = rate, basis = basis.ToString(), partnerId = partner });
    private async Task<Guid> InvoiceAsync(Guid person, decimal qty) => await erp.PostAsync("sales-invoices", await erp.DraftAsync("sales-invoices", new { partnerId = erp.Customer, salesPersonId = person, lines = new[] { new { description = "Jasa", qty, unitPrice = 1_000_000 } } }));
    private Task<Guid> RunAsync(Guid person) => erp.DraftAsync("commission-runs", new { salesPersonId = person });
    private async Task PayAsync(Guid invoice)
    {
        var item = await erp.Run<ISubledger, Guid?>(s => s.FindAsync("sales-invoices", invoice));
        var amount = (decimal)(await erp.GetAsync("sales-invoices", invoice))["total"]!;
        var cash = (await erp.Run<IFinanceQueries, IReadOnlyList<(Guid Id, string Name)>>(f => f.CashAccountsAsync()))[0].Id;
        await erp.PostAsync("payments", await erp.DraftAsync("payments", new { direction = "Receive", partnerId = erp.Customer, accountId = cash, amount, lines = new[] { new { openItemId = item, amount } } }));
    }

    [Fact]
    public async Task Commission_is_earned_once_and_a_credit_note_takes_it_back()
    {
        var person = await PersonAsync("SP-INV", CommissionBasis.Invoiced, 5);
        var invoice = await InvoiceAsync(person, 10);
        var (expense, payable) = (await erp.BalanceAsync(AccountKeys.CommissionExpense), await erp.BalanceAsync(AccountKeys.CommissionPayable));
        var run = await RunAsync(person);
        Assert.Equal(500_000, (decimal)(await erp.GetAsync("commission-runs", run))["total"]!);
        var twin = await RunAsync(person);
        await erp.PostAsync("commission-runs", run);
        Assert.Equal((500_000, -500_000), (await erp.BalanceAsync(AccountKeys.CommissionExpense) - expense, await erp.BalanceAsync(AccountKeys.CommissionPayable) - payable));
        await Assert.ThrowsAsync<ConflictException>(() => erp.PostAsync("commission-runs", twin)); // the same invoice, already paid for
        await Assert.ThrowsAsync<BusinessRuleException>(() => erp.ActAsync("sales-invoices", invoice, DocumentAction.Cancel, "salah"));

        var credit = await erp.ConvertAsync("sales-invoices", invoice, "credit-notes");
        var d = await erp.GetAsync("credit-notes", credit);
        d["lines"]![0]!["qty"] = 4;
        await erp.Run<DocumentService, JsonObject>(s => s.UpdateAsync("credit-notes", credit, d, (int)d["version"]!));
        await erp.PostAsync("credit-notes", credit);
        var back = await erp.PostAsync("commission-runs", await RunAsync(person));
        Assert.Equal(300_000, await erp.BalanceAsync(AccountKeys.CommissionExpense) - expense);

        await erp.ActAsync("commission-runs", back, DocumentAction.Cancel, "salah");
        await erp.ActAsync("commission-runs", run, DocumentAction.Cancel, "salah");
        Assert.Equal(0, await erp.BalanceAsync(AccountKeys.CommissionExpense) - expense);
        Assert.Equal(300_000, (decimal)(await erp.GetAsync("commission-runs", await RunAsync(person)))["total"]!); // both count again
        Assert.Equal(0, await erp.OutOfBalanceAsync());
    }

    [Fact]
    public async Task Commission_on_payment_waits_for_the_money_and_becomes_a_bill()
    {
        var agent = await erp.MasterAsync("partners", new { code = "AGEN", name = "Agen", isVendor = true });
        var person = await PersonAsync("SP-PAID", CommissionBasis.Paid, 2, agent);
        var (first, _) = (await InvoiceAsync(person, 5), await InvoiceAsync(person, 7));
        await Assert.ThrowsAsync<BusinessRuleException>(async () => await erp.PostAsync("commission-runs", await RunAsync(person)));
        await PayAsync(first);
        var run = await RunAsync(person);
        var d = await erp.GetAsync("commission-runs", run);
        Assert.Equal(100_000, (decimal)d["total"]!);
        d["lines"]![0]!["ratePct"] = 3; // a deal made for this one
        await erp.Run<DocumentService, JsonObject>(s => s.UpdateAsync("commission-runs", run, d, (int)d["version"]!));
        await erp.PostAsync("commission-runs", run);
        Assert.Equal(150_000, await erp.Run<ISubledger, decimal>(s => s.ExposureAsync(agent, OpenItemKind.Payable)));
        await erp.ActAsync("commission-runs", run, DocumentAction.Cancel, "salah");
        Assert.Equal(0, await erp.Run<ISubledger, decimal>(s => s.ExposureAsync(agent, OpenItemKind.Payable)));
    }

    [Fact]
    public async Task The_salesperson_follows_from_the_user_to_the_invoice()
    {
        var me = await erp.MasterAsync("sales-people", new { code = "ME", name = "Saya", userName = erp.Admin.UserName, ratePct = 1 });
        var order = await erp.PostAsync("sales-orders", await erp.DraftAsync("sales-orders", new { partnerId = erp.Customer, warehouseId = erp.Warehouse, lines = new[] { new { description = "Jasa", qty = 1, unitPrice = 1000 } } }));
        var invoice = await erp.ConvertAsync("sales-orders", order, "sales-invoices");
        Assert.Equal(me.ToString(), (await erp.GetAsync("sales-invoices", invoice))["salesPersonId"]!.ToString());
        await erp.Run<EntityService, JsonObject>(async s => await s.SaveAsync("sales-people", me, new JsonObject { ["active"] = false }, null));
    }

    [Fact]
    public async Task A_sale_from_the_offline_till_is_booked_once_on_its_own_day_at_its_own_price()
    {
        await erp.As(erp.Admin, async sp => { var db = sp.GetRequiredService<ErpDbContext>(); if (!await db.Set<Partner>().AnyAsync(p => p.Code == PosService.WalkInCode)) { db.Add(new Partner { Code = PosService.WalkInCode, Name = "Umum", IsCustomer = true }); await db.SaveChangesAsync(); } return true; });
        var item = await erp.MasterAsync("items", new { code = "TILL", name = "Lampu", barcode = "899", salesPrice = 33_333, taxCode = "PPN" });
        await erp.BuyAsync(item, 10, 10_000);
        var catalog = await erp.Run<TillService, TillCatalog>(s => s.CatalogAsync());
        var sold = catalog.Items.Single(i => i.Id == item);
        Assert.Equal("899", sold.Barcode);
        Assert.Equal(TillService.Texts.Length, catalog.Texts.Count);

        var net = 3 * sold.Price;
        var total = net + Math.Round(net * sold.TaxRate, MidpointRounding.AwayFromZero); // what till.js shows
        var day = ErpFixture.Today.AddDays(-1);
        var sale = new PosSale(erp.Warehouse, catalog.Accounts[0].Id, [new(item, 3, UnitPrice: sold.Price)], total, Key: "abc", Date: day, CompanyId: catalog.CompanyId);
        await erp.MasterAsync("price-lists", new { code = "LATER", name = "Harga baru", lines = new[] { new { itemId = item, minQty = 1, price = 50_000 } } });
        var first = await erp.Run<PosService, PosReceipt>(s => s.CheckoutAsync(sale));
        Assert.Equal((total, 0), (first.Total, first.Change));
        Assert.Equal(first, await erp.Run<PosService, PosReceipt>(s => s.CheckoutAsync(sale)));
        Assert.Equal(7, (await erp.StockAsync(item)).Qty);
        Assert.Equal(day.ToString("yyyy-MM-dd"), (await erp.GetAsync("sales-invoices", first.InvoiceId))["date"]!.ToString());

        await Assert.ThrowsAsync<ValidationException>(() => erp.Run<PosService, PosReceipt>(s => s.CheckoutAsync(sale with { Key = "x", Date = ErpFixture.Today.AddDays(-40) })));
        await Assert.ThrowsAsync<ValidationException>(() => erp.Run<PosService, PosReceipt>(s => s.CheckoutAsync(sale with { Key = "x", Date = ErpFixture.Today.AddDays(1) })));
        await Assert.ThrowsAsync<BusinessRuleException>(() => erp.Run<PosService, PosReceipt>(s => s.CheckoutAsync(sale with { Key = "x", CompanyId = Guid.NewGuid() })));
    }

    [Fact]
    public void The_till_has_an_Indonesian_text_for_everything_it_says()
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "Bagus.ERP.slnx"))) root = Path.GetDirectoryName(root)!;
        var known = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(root, "src/Kernel/BagusErp.Kernel/i18n/id.json")))!;
        Assert.DoesNotContain(TillService.Texts, t => !known.ContainsKey(t));
        var script = File.ReadAllText(Path.Combine(root, "src/Host/BagusErp.Web/wwwroot/till/till.js"));
        var used = System.Text.RegularExpressions.Regex.Matches(script, "(?<![\\w.])t\\(\"([^\"]+)\"\\)").Select(m => m.Groups[1].Value).Distinct();
        Assert.DoesNotContain(used, u => !TillService.Texts.Contains(u));
    }
}

public class ShiftTests(ErpFixture erp) : IClassFixture<ErpFixture>
{
    [Fact]
    public async Task A_shift_expects_its_sales_and_books_what_the_count_differs()
    {
        await erp.As(erp.Admin, async sp => { var db = sp.GetRequiredService<ErpDbContext>(); if (!await db.Set<Partner>().AnyAsync(p => p.Code == PosService.WalkInCode)) { db.Add(new Partner { Code = PosService.WalkInCode, Name = "Umum", IsCustomer = true }); await db.SaveChangesAsync(); } return true; });
        var item = await erp.MasterAsync("items", new { code = "SH-ITEM", name = "Kopi", salesPrice = 20_000 });
        await erp.BuyAsync(item, 50, 5_000);
        var cash = (await erp.Run<IFinanceQueries, IReadOnlyList<(Guid Id, string Name)>>(f => f.CashAccountsAsync()))[0].Id;
        await erp.Run<ParameterService>(p => p.SetAsync(CashierShiftHandler.Required, "true"));
        PosSale Sale(int qty) => new(erp.Warehouse, cash, [new(item, qty)], 1_000_000);
        await Assert.ThrowsAsync<BusinessRuleException>(() => erp.Run<PosService, PosReceipt>(s => s.CheckoutAsync(Sale(1))));
        var shift = await erp.DraftAsync("cashier-shifts", new { cashAccountId = cash, opening = 200_000 });
        var a = await erp.Run<PosService, PosReceipt>(s => s.CheckoutAsync(Sale(2)));
        var b = await erp.Run<PosService, PosReceipt>(s => s.CheckoutAsync(Sale(3)));
        var d = await erp.GetAsync("cashier-shifts", shift);
        d["counted"] = 200_000 + a.Total + b.Total - 1_000; // a thousand short
        await erp.Run<DocumentService, JsonObject>(s => s.UpdateAsync("cashier-shifts", shift, d, (int)d["version"]!));
        var before = await erp.BalanceAsync(AccountKeys.CashOverShort);
        await erp.PostAsync("cashier-shifts", shift);
        d = await erp.GetAsync("cashier-shifts", shift);
        Assert.Equal((200_000 + a.Total + b.Total, -1_000m), ((decimal)d["expected"]!, (decimal)d["difference"]!));
        Assert.Equal(1_000, await erp.BalanceAsync(AccountKeys.CashOverShort) - before);
        await Assert.ThrowsAsync<BusinessRuleException>(() => erp.Run<PosService, PosReceipt>(s => s.CheckoutAsync(Sale(1)))); // closed
        await erp.Run<ParameterService>(p => p.SetAsync(CashierShiftHandler.Required, "false"));
    }
}
