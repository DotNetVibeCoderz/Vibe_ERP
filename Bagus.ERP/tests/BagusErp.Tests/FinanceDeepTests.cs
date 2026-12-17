using System.Text.Json.Nodes;
using System.Xml.Linq;
using BagusErp.Abstractions;
using BagusErp.Finance.Application;
using BagusErp.Finance.Contracts;
using BagusErp.Finance.Domain;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Documents;
using BagusErp.Kernel.Platform;
using BagusErp.Localization.Indonesia;
using Microsoft.EntityFrameworkCore;

namespace BagusErp.Tests;

/// <summary>Revaluation, withholding slips, luxury tax, reversing journals and consolidation.</summary>
public class FinanceDeepTests(ErpFixture erp) : IClassFixture<ErpFixture>
{
    private static DateOnly Today => ErpFixture.Today;
    private static readonly DateOnly Day = new DateOnly(Today.Year, Today.Month, 1).AddMonths(-2); // quiet months that other tests do not use

    private Task<Guid> AccountAsync(string key) => erp.As(erp.Admin, sp => sp.GetRequiredService<ErpDbContext>().Set<Account>().Where(a => a.SystemKey == key).Select(a => a.Id).FirstAsync());
    private Task<decimal> OnAsync(string key, DateOnly to, ErpContext? who = null) => erp.As(who ?? erp.Admin, async sp =>
    {
        var db = sp.GetRequiredService<ErpDbContext>();
        var id = await db.Set<Account>().Where(a => a.SystemKey == key).Select(a => a.Id).FirstAsync();
        return await db.Set<JournalEntry>().Where(j => j.PostedAt != null && j.Date <= to).SelectMany(j => j.Lines).Where(l => l.AccountId == id).SumAsync(l => l.Debit - l.Credit);
    });

    private async Task<Guid> InvoiceAsync(object doc) => await erp.PostAsync("sales-invoices", await erp.DraftAsync("sales-invoices", doc));

    [Fact]
    public async Task A_revaluation_books_the_unrealised_difference_and_takes_it_back_the_next_day()
    {
        await erp.MasterAsync("currencies", new { code = "AUD", name = "Dolar Australia", symbol = "A$", rate = 10_000 });
        var end = Day.AddMonths(1).AddDays(-1);
        var invoice = await InvoiceAsync(new { partnerId = erp.Customer, date = Day, currency = "AUD", exchangeRate = 10_000, lines = new[] { new { description = "Ekspor", qty = 1, unitPrice = 100 } } });
        decimal ar = await OnAsync("receivable", end), gain = await OnAsync("fx-unrealised", end), later = await OnAsync("receivable", end.AddDays(1)), realised = await erp.BalanceAsync("fx");

        var id = await erp.DraftAsync("fx-revaluations", new { date = end });
        var draft = await erp.GetAsync("fx-revaluations", id);
        var line = draft["lines"]!.AsArray().Single(l => l!["currency"]!.ToString() == "AUD")!;
        Assert.Equal((100m, 1_000_000m, 0m), ((decimal)line["foreignAmount"]!, (decimal)line["bookValue"]!, (decimal)line["difference"]!)); // the rate of the currency list
        line["rate"] = 10_500;
        await erp.Run<DocumentService, JsonObject>(s => s.UpdateAsync("fx-revaluations", id, draft, (int)draft["version"]!));
        await erp.PostAsync("fx-revaluations", id);
        Assert.Equal((50_000m, -50_000m), (await OnAsync("receivable", end) - ar, await OnAsync("fx-unrealised", end) - gain));
        Assert.Equal(later, await OnAsync("receivable", end.AddDays(1)));
        await Assert.ThrowsAsync<BusinessRuleException>(async () => await erp.PostAsync("fx-revaluations", await erp.DraftAsync("fx-revaluations", new { date = end }))); // once per day

        // The payment shows the whole difference against the invoice, as if the revaluation had not happened.
        var item = await erp.Run<ISubledger, Guid?>(s => s.FindAsync("sales-invoices", invoice));
        await erp.PostAsync("payments", await erp.DraftAsync("payments", new { direction = "Receive", partnerId = erp.Customer, accountId = await AccountAsync("bank"), currency = "AUD", exchangeRate = 10_800, amount = 100, lines = new[] { new { openItemId = item, amount = 100 } } }));
        Assert.Equal(-80_000, await erp.BalanceAsync("fx") - realised);
        // What was open on that day still is, although it has been paid since.
        await erp.ActAsync("fx-revaluations", id, DocumentAction.Cancel, "salah kurs");
        Assert.Equal((ar, gain), (await OnAsync("receivable", end), await OnAsync("fx-unrealised", end)));
        var again = await erp.GetAsync("fx-revaluations", await erp.DraftAsync("fx-revaluations", new { date = end }));
        Assert.Contains(again["lines"]!.AsArray(), l => l!["currency"]!.ToString() == "AUD" && (decimal)l["foreignAmount"]! == 100);
        Assert.Equal(0, await erp.OutOfBalanceAsync());
    }

    [Fact]
    public async Task A_foreign_bank_account_is_revalued_from_the_balance_that_is_entered()
    {
        await erp.MasterAsync("currencies", new { code = "NZD", name = "Dolar Selandia Baru", symbol = "NZ$", rate = 12_000 });
        var account = await erp.MasterAsync("accounts", new { code = "1130", name = "Bank NZD", type = "Asset", isCash = true });
        var date = Day.AddDays(9);
        await erp.PostAsync("journals", await erp.DraftAsync("journals", new { date = date.AddDays(-1), description = "Setoran", lines = new object[] { new { accountId = account, debit = 2_400_000 }, new { accountId = await AccountAsync("sales"), credit = 2_400_000 } } }));
        var doc = await erp.GetAsync("fx-revaluations", await erp.DraftAsync("fx-revaluations", new { date, lines = new[] { new { accountId = account, currency = "nzd", foreignAmount = 200, rate = 11_500 } } }));
        var line = doc["lines"]!.AsArray().Single(l => l!["kind"]!.ToString() == "Account")!;
        Assert.Equal((2_400_000m, 2_300_000m, -100_000m), ((decimal)line["bookValue"]!, (decimal)line["newValue"]!, (decimal)line["difference"]!));
    }

    [Fact]
    public async Task Withholding_makes_a_slip_and_doubles_without_a_tax_id()
    {
        var known = await erp.MasterAsync("partners", new { code = "V-NPWP", name = "Jasa Ber-NPWP", isVendor = true, isCustomer = false, taxId = "0123456789012345" });
        await erp.MasterAsync("tax-rules", new { code = "PPH23-T", name = "PPh 23 jasa teknik", kind = "Withholding", transactionCode = "24-104-01", lines = new[] { new { effectiveFrom = "2009-01-01", rate = 2, noTaxIdSurcharge = 100 } } });
        async Task<(decimal Tax, JsonObject Payment, Guid Id)> PayAsync(Guid vendor)
        {
            var bill = await erp.PostAsync("purchase-invoices", await erp.DraftAsync("purchase-invoices", new { partnerId = vendor, lines = new[] { new { itemId = erp.Service, qty = 1, unitPrice = 1_000_000 } } }));
            var item = await erp.Run<ISubledger, Guid?>(s => s.FindAsync("purchase-invoices", bill));
            var id = await erp.DraftAsync("payments", new { direction = "Pay", partnerId = vendor, accountId = await AccountAsync("bank"), amount = 1_070_000, withholdingCode = "PPH23-T", withholdingBase = 1_000_000, lines = new[] { new { openItemId = item, amount = 1_090_000 } } });
            var p = await erp.GetAsync("payments", id);
            return ((decimal)p["withholding"]!, p, id);
        }
        var (tax, _, first) = await PayAsync(known);
        Assert.Equal(20_000, tax);
        await erp.PostAsync("payments", first);
        Assert.Equal(40_000, (await PayAsync(erp.Vendor)).Tax);

        var slips = await erp.Run<IWithholdingQueries, IReadOnlyList<WithholdingInfo>>(q => q.SlipsAsync(Today, Today, true));
        var slip = Assert.Single(slips, s => s.PartnerId == known);
        Assert.Equal((1_000_000m, 2m, 20_000m, "24-104-01"), (slip.Base, slip.Rate, slip.Tax, slip.ObjectCode));
        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => erp.Run<EntityService, JsonObject>(s => s.SaveAsync("withholding-slips", null, ErpFixture.Json(new { code = "X", name = "Palsu" }))));
        Assert.Contains("payment", ex.Message);

        var xml = XDocument.Parse(System.Text.Encoding.UTF8.GetString(BpuService.Build("9876543210987654", slips.Where(s => s.PartnerId == known).ToList(), await erp.As(erp.Admin, sp => sp.GetRequiredService<ErpDbContext>().Set<Partner>().AsNoTracking().ToDictionaryAsync(p => p.Id)))));
        var bpu = xml.Descendants("Bpu").Single();
        Assert.Equal(("0123456789012345", "24-104-01", "1000000", "2"), (bpu.Element("CounterpartTin")!.Value, bpu.Element("TaxObjectCode")!.Value, bpu.Element("TaxBase")!.Value, bpu.Element("Rate")!.Value));

        await erp.ActAsync("payments", first, DocumentAction.Cancel, "salah");
        Assert.DoesNotContain(await erp.Run<IWithholdingQueries, IReadOnlyList<WithholdingInfo>>(q => q.SlipsAsync(Today, Today, true)), s => s.PartnerId == known);
    }

    [Fact]
    public async Task Luxury_tax_is_owed_by_the_seller_and_is_cost_for_the_buyer()
    {
        await erp.MasterAsync("tax-rules", new { code = "PPN-M20", name = "PPN dan PPnBM 20%", kind = "Vat", transactionCode = "01", lines = new[] { new { effectiveFrom = "2025-01-01", rate = 12, luxuryRate = 20 } } });
        decimal vat = await erp.BalanceAsync("vat-out"), luxury = await erp.BalanceAsync("luxury-tax-payable");
        var invoice = await InvoiceAsync(new { partnerId = erp.Customer, lines = new[] { new { description = "Mobil mewah", qty = 1, unitPrice = 1_000_000, taxCode = "PPN-M20" } } });
        var doc = await erp.GetAsync("sales-invoices", invoice);
        Assert.Equal((320_000m, 1_320_000m), ((decimal)doc["taxTotal"]!, (decimal)doc["total"]!));
        Assert.Equal((-120_000m, -200_000m), (await erp.BalanceAsync("vat-out") - vat, await erp.BalanceAsync("luxury-tax-payable") - luxury));
        await erp.PostAsync("credit-notes", await erp.ConvertAsync("sales-invoices", invoice, "credit-notes"));
        Assert.Equal((vat, luxury), (await erp.BalanceAsync("vat-out"), await erp.BalanceAsync("luxury-tax-payable")));

        var item = await erp.MasterAsync("items", new { code = "MEWAH", name = "Barang mewah", purchasePrice = 1_000_000, taxCode = "PPN-M20" });
        decimal vatIn = await erp.BalanceAsync("vat-in"), grni = await erp.BalanceAsync("grni"), variance = await erp.BalanceAsync("price-variance");
        var receipt = await erp.BuyAsync(item, 2, 1_000_000);
        Assert.Equal((2m, 2_400_000m), await erp.StockAsync(item));
        await erp.PostAsync("purchase-invoices", await erp.ConvertAsync("goods-receipts", receipt, "purchase-invoices"));
        Assert.Equal((240_000m, 0m, 0m), (await erp.BalanceAsync("vat-in") - vatIn, await erp.BalanceAsync("grni") - grni, await erp.BalanceAsync("price-variance") - variance));
    }

    [Fact]
    public async Task A_journal_can_reverse_itself_and_be_cancelled()
    {
        Guid expense = await AccountAsync("expense"), payable = await AccountAsync("grni");
        var date = Day.AddDays(20);
        decimal before = await OnAsync("expense", date), after = await OnAsync("expense", date.AddDays(5));
        var id = await erp.PostAsync("journals", await erp.DraftAsync("journals", new { date, reverseOn = date.AddDays(5), description = "Akrual listrik", lines = new object[] { new { accountId = expense, debit = 700_000 }, new { accountId = payable, credit = 700_000 } } }));
        Assert.Equal((700_000m, 0m), (await OnAsync("expense", date) - before, await OnAsync("expense", date.AddDays(5)) - after));
        await erp.ActAsync("journals", id, DocumentAction.Cancel, "salah");
        Assert.Equal((before, after), (await OnAsync("expense", date), await OnAsync("expense", date.AddDays(5))));
        await Assert.ThrowsAsync<ValidationException>(async () => await erp.PostAsync("journals", await erp.DraftAsync("journals", new { date, reverseOn = date, description = "x", lines = new object[] { new { accountId = expense, debit = 1 }, new { accountId = payable, credit = 1 } } })));
    }

    [Fact]
    public async Task The_group_shows_only_what_it_owes_and_sells_to_others()
    {
        var sister = await erp.MasterAsync("companies", new { code = "SG", name = "Bagus Singapura", currency = "IDR" });
        var there = new ErpContext { TenantId = erp.Admin.TenantId, CompanyId = sister, UserId = erp.Admin.UserId, UserName = "admin", DisplayName = "Administrator", Permissions = ["*"], RoleIds = erp.Admin.RoleIds };
        var toSister = await erp.MasterAsync("partners", new { code = "IC-SG", name = "Bagus Singapura", isCustomer = true, groupCompanyId = sister });
        var fromHere = await erp.MasterAsync("partners", new { code = "IC-ID", name = "Bagus Indonesia", isCustomer = false, isVendor = true, groupCompanyId = erp.Admin.CompanyId });
        var from = new DateOnly(Today.Year - 1, 3, 1); var to = from.AddMonths(1).AddDays(-1);
        await InvoiceAsync(new { partnerId = toSister, date = from, lines = new[] { new { description = "Jasa manajemen", qty = 1, unitPrice = 5_000_000 } } });
        await erp.As(there, async sp =>
        {
            var s = sp.GetRequiredService<DocumentService>();
            var bill = await s.CreateAsync("purchase-invoices", ErpFixture.Json(new { partnerId = fromHere, date = from, lines = new[] { new { description = "Jasa manajemen", qty = 1, unitPrice = 4_000_000 } } })); // one million is still missing
            foreach (var a in new[] { DocumentAction.Submit, DocumentAction.Post }) await s.TransitionAsync("purchase-invoices", (Guid)bill["id"]!, a);
            return 0;
        });
        Task<TableModel> Report(string key) => erp.Run<Kernel.Api.ReportRunner, TableModel>(r => r.RunAsync(key, from, to));
        var owed = Assert.Single((await Report("intercompany")).Rows, r => (string)r[1]! == "Bagus Singapura");
        Assert.Equal((5_000_000m, 4_000_000m, 1_000_000m), ((decimal)owed[2]!, (decimal)owed[3]!, (decimal)owed[4]!));

        var drafts = await erp.Run<ConsolidationService, List<Guid>>(s => s.ProposeAsync(from, to));
        Assert.Equal(2, drafts.Count);
        await Assert.ThrowsAsync<BusinessRuleException>(() => erp.Run<ConsolidationService, List<Guid>>(s => s.ProposeAsync(from, to)));
        decimal own = await erp.BalanceAsync("receivable");
        var ownProfit = (await Report("profit-loss")).Rows[^1][2];
        foreach (var d in drafts) await erp.PostAsync("journals", d);
        Assert.Equal(ownProfit, (await Report("profit-loss")).Rows[^1][2]); // the company's own books do not change

        object?[] Row(TableModel t, string name) => t.Rows.Single(r => (string)r[1]! == name);
        var balance = await Report("consolidated-balance-sheet");
        Assert.Equal(-4_000_000m, Row(balance, "Piutang usaha")[3]);
        Assert.Equal(Row(balance, "Total assets")[4], Row(balance, "Total liabilities and equity")[4]);
        var profit = await Report("consolidated-profit-loss");
        Assert.Equal(-5_000_000m, Row(profit, "Total revenue")[3]);
        Assert.Equal(0m, Row(profit, "Net profit")[3]);
        Assert.Equal(0m, (await Report("consolidated-trial-balance")).Rows[^1][4]);
        // The balances are only eliminated on the last day; the next month starts with them again.
        Assert.Equal(own, await erp.BalanceAsync("receivable") );
    }

    [Fact]
    public void Payroll_tax_is_higher_without_a_tax_id()
    {
        var rates = new BpjsRates(4, 1, 12_000_000, 3.7m, 2, 2, 1, 10_547_400, 0.24m, 0.3m);
        var rules = new Pph21Rules(54_000_000, 4_500_000, 20);
        decimal Tax(bool id, bool final) => PayrollCalculator.Calculate(new(20_000_000, 0, 0, 0, "TK/0", new(2026, final ? 12 : 1, 31), final, 12, final ? 220_000_000 : 0, final ? 10_000_000 : 0, 0, id), rates, rules, IndonesiaSeeder.Tables["TER-A"], IndonesiaSeeder.Tables["PPH17-OP"]).IncomeTax;
        Assert.Equal(Math.Round(Tax(true, false) * 1.2m), Math.Round(Tax(false, false)), 0);
        Assert.Equal(Math.Round((Tax(true, true) + 10_000_000) * 1.2m) - 10_000_000, Tax(false, true));
    }
}
