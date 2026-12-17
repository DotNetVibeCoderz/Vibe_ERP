using BagusErp.Kernel.Api;
using BagusErp.Abstractions;

namespace BagusErp.Tests;

/// <summary>Territories and sales targets.</summary>
public class TerritoryTests(ErpFixture erp) : IClassFixture<ErpFixture>
{
    [Fact]
    public async Task A_territory_brings_its_salesperson_and_targets_count_the_territories_below()
    {
        var rina = await erp.MasterAsync("sales-people", new { code = "SP-RINA", name = "Rina" });
        var java = await erp.MasterAsync("territories", new { code = "JAWA", name = "Jawa" });
        var west = await erp.MasterAsync("territories", new { code = "JABAR", name = "Jawa Barat", parentId = java, salesPersonId = rina });
        var bandung = await erp.MasterAsync("partners", new { code = "C-BDG", name = "Toko Bandung", territoryId = west });
        var elsewhere = await erp.MasterAsync("partners", new { code = "C-MDN", name = "Toko Medan" });
        async Task<Guid> Sell(Guid partner, decimal amount) => await erp.PostAsync("sales-invoices", await erp.DraftAsync("sales-invoices", new { partnerId = partner, lines = new[] { new { description = "Jasa", qty = 1, unitPrice = amount } } }));
        var invoice = await Sell(bandung, 400_000);
        await Sell(elsewhere, 900_000);
        Assert.Equal(rina.ToString(), (await erp.GetAsync("sales-invoices", invoice))["salesPersonId"]!.ToString());

        var today = ErpFixture.Today;
        await erp.MasterAsync("sales-targets", new { code = "T-JAWA", name = "Jawa", territoryId = java, from = today.AddDays(-1), to = today.AddDays(30), amount = 1_000_000 });
        await erp.MasterAsync("sales-targets", new { code = "T-RINA", name = "Rina", salesPersonId = rina, from = today.AddDays(-1), to = today.AddDays(30), amount = 2_000_000 });
        var report = await erp.Run<ReportRunner, TableModel>(r => r.RunAsync("sales-targets", today, today));
        Assert.Equal([(400_000m, 40m), (400_000m, 20m)], report.Rows.OrderBy(r => (string)r[0]!).Select(r => ((decimal)r[6]!, (decimal)r[7]!)));
    }
}
