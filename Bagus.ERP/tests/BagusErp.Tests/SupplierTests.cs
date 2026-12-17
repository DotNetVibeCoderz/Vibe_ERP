using System.Text.Json.Nodes;
using BagusErp.Abstractions;
using BagusErp.Kernel.Api;
using BagusErp.Kernel.Documents;

namespace BagusErp.Tests;

/// <summary>Quotation comparison and the vendor scorecard.</summary>
public class SupplierTests(ErpFixture erp) : IClassFixture<ErpFixture>
{
    [Fact]
    public async Task Quotations_of_one_requisition_are_compared_and_the_lowest_marked()
    {
        var other = await erp.MasterAsync("partners", new { code = "V-QUOTE", name = "Pemasok Kedua", isVendor = true, isCustomer = false });
        var paper = await erp.MasterAsync("items", new { code = "SQ-PAPER", name = "Kertas", purchasePrice = 50_000 });
        var pr = await erp.PostAsync("purchase-requisitions", await erp.DraftAsync("purchase-requisitions", new { neededBy = ErpFixture.Today.AddDays(7), lines = new[] { new { itemId = paper, qty = 10 } } }));
        async Task Quote(Guid vendor, decimal price)
        {
            var id = await erp.ConvertAsync("purchase-requisitions", pr, "rfqs");
            var d = await erp.GetAsync("rfqs", id);
            (d["partnerId"], d["lines"]![0]!["unitPrice"]) = (vendor.ToString(), price);
            await erp.Run<DocumentService, JsonObject>(s => s.UpdateAsync("rfqs", id, d, (int)d["version"]!));
        }
        await Quote(erp.Vendor, 52_000);
        await Quote(other, 48_000);
        var t = await erp.Run<ReportRunner, TableModel>(r => r.RunAsync("quotation-comparison", ErpFixture.Today, ErpFixture.Today));
        Assert.Equal([("Pemasok Kedua", "✓"), (null, "")], t.Rows.Select(r => ((string?)r[2] == "Pemasok Kedua" ? "Pemasok Kedua" : null, (string)r[6]!)));
        var scorecard = await erp.Run<ReportRunner, TableModel>(r => r.RunAsync("vendor-evaluation", ErpFixture.Today.AddYears(-1), ErpFixture.Today));
        Assert.Equal(6, scorecard.Columns.Length);
    
    }

    [Fact]
    public async Task The_put_away_list_shows_each_received_item_at_its_bin()
    {
        var box = await erp.MasterAsync("items", new { code = "PA-BOX", name = "Kotak", purchasePrice = 1_000 });
        await erp.MasterAsync("bins", new { code = "A-01-1", name = "A-01-1", warehouseId = erp.Warehouse, itemId = box, x = 1, y = 1, z = 1 });
        await erp.BuyAsync(box, 12, 1_000);
        var t = await erp.Run<ReportRunner, TableModel>(r => r.RunAsync("put-away", ErpFixture.Today.AddDays(-1), ErpFixture.Today.AddDays(1)));
        var row = t.Rows.Single(r => (string?)r[1] == "PA-BOX");
        Assert.Equal(("A-01-1", 12m), ((string?)row[0], (decimal)row[3]!));
    }
}
