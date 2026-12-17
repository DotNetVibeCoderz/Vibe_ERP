using System.Text.Json.Nodes;
using BagusErp.Abstractions;
using BagusErp.Finance.Application;
using BagusErp.Finance.Domain;
using BagusErp.Kernel.Api;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Documents;
using BagusErp.Kernel.Reporting;
using Microsoft.EntityFrameworkCore;

namespace BagusErp.Tests;

/// <summary>Cost centers from documents, journals and payroll to the reports.</summary>
public class DimensionTests(ErpFixture erp) : IClassFixture<ErpFixture>
{
    private Task<TableModel> ReportAsync(string key) => erp.Run<ReportRunner, TableModel>(r => r.RunAsync(key, new DateOnly(ErpFixture.Today.Year, 1, 1), ErpFixture.Today));
    private static decimal Cell(TableModel t, string account, string column) => (decimal)t.Rows.Single(r => (string?)r[1] == account || (string?)r[0] == account)[Array.FindIndex(t.Columns, c => c.Label == column)]!;

    [Fact]
    public async Task Revenue_and_cost_follow_the_cost_center_of_the_document()
    {
        var shop = await erp.MasterAsync("cost-centers", new { code = "CC-TOKO", name = "Toko" });
        var project = await erp.MasterAsync("cost-centers", new { code = "CC-PRJ", name = "Proyek", parentId = shop });
        var item = await erp.MasterAsync("items", new { code = "CC-ITEM", name = "Kursi", salesPrice = 1000 });
        await erp.BuyAsync(item, 10, 400);
        var order = await erp.PostAsync("sales-orders", await erp.DraftAsync("sales-orders", new { partnerId = erp.Customer, warehouseId = erp.Warehouse, costCenterId = project, lines = new[] { new { itemId = item, qty = 3, unitPrice = 1000 } } }));
        var delivery = await erp.PostAsync("deliveries", await erp.ConvertAsync("sales-orders", order, "deliveries"));
        await erp.PostAsync("sales-invoices", await erp.ConvertAsync("deliveries", delivery, "sales-invoices"));

        var report = await ReportAsync("profit-loss-by-cost-center");
        Assert.Contains(report.Columns, c => c.Label == "Proyek");
        var revenue = report.Rows.Single(r => (string?)r[1] == "Total revenue");
        Assert.Equal(3000m, revenue[Array.FindIndex(report.Columns, c => c.Label == "Proyek")]);
        var expense = report.Rows.Single(r => (string?)r[1] == "Total expense");
        Assert.Equal(1200m, expense[Array.FindIndex(report.Columns, c => c.Label == "Proyek")]);
        // Receivable and stock carry no cost center.
        var lines = await erp.As(erp.Admin, sp => sp.GetRequiredService<ErpDbContext>().Set<JournalEntry>().Where(j => j.SourceType == "sales-invoices").SelectMany(j => j.Lines).Where(l => l.CostCenterId == project).CountAsync());
        Assert.Equal(1, lines);

        var budget = await erp.MasterAsync("budgets", new { code = "BUD-CC", name = "Penjualan proyek", accountId = await AccountAsync("4110"), year = ErpFixture.Today.Year, amount = 6000, costCenterId = project });
        var b = (await ReportAsync("budget-vs-actual")).Rows.Single(r => (string?)r[2] == "Proyek");
        Assert.Equal((6000m, 3000m), ((decimal)b[3]!, (decimal)b[4]!));
        await erp.Run<EntityService, JsonObject>(s => s.SaveAsync("budgets", budget, new JsonObject { ["active"] = false }, null));
    }

    private Task<Guid> AccountAsync(string code) => erp.As(erp.Admin, sp => sp.GetRequiredService<ErpDbContext>().Set<Account>().Where(a => a.Code == code).Select(a => a.Id).FirstAsync());

    [Fact]
    public async Task An_account_can_insist_on_a_cost_center()
    {
        var expense = await AccountAsync("6240");
        var cash = await AccountAsync("1110");
        await erp.Run<EntityService, JsonObject>(s => s.SaveAsync("accounts", expense, new JsonObject { ["requireCostCenter"] = true }, null));
        try
        {
            object Journal(Guid? center) => new { description = "Beban", lines = new object[] { new { accountId = expense, debit = 100, costCenterId = center }, new { accountId = cash, credit = 100 } } };
            await Assert.ThrowsAsync<ValidationException>(async () => await erp.PostAsync("journals", await erp.DraftAsync("journals", Journal(null))));
            var office = await erp.MasterAsync("cost-centers", new { code = "CC-KANTOR", name = "Kantor" });
            var posted = await erp.PostAsync("journals", await erp.DraftAsync("journals", Journal(office)));
            await erp.ActAsync("journals", posted, DocumentAction.Cancel, "salah");
            var reversal = await erp.As(erp.Admin, sp => sp.GetRequiredService<ErpDbContext>().Set<JournalEntry>().Where(j => j.ReversalOfId == posted).SelectMany(j => j.Lines).Where(l => l.AccountId == expense).Select(l => l.CostCenterId).SingleAsync());
            Assert.Equal(office, reversal);
            // A document that posts to the account without one is refused as a whole.
            await Assert.ThrowsAsync<BusinessRuleException>(async () => await erp.PostAsync("purchase-invoices", await erp.DraftAsync("purchase-invoices", new { partnerId = erp.Vendor, lines = new[] { new { description = "Sewa", qty = 1, unitPrice = 500 } } })));
        }
        finally { await erp.Run<EntityService, JsonObject>(s => s.SaveAsync("accounts", expense, new JsonObject { ["requireCostCenter"] = false }, null)); }
    }
}
