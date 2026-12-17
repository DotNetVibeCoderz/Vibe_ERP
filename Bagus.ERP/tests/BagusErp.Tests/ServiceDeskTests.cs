using System.Text.Json.Nodes;
using BagusErp.Abstractions;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Documents;
using Microsoft.EntityFrameworkCore;

namespace BagusErp.Tests;

/// <summary>Service levels, appointments, service visits and warranties.</summary>
public class ServiceDeskTests(ErpFixture erp) : IClassFixture<ErpFixture>
{
    [Fact]
    public async Task Tickets_get_deadlines_from_the_service_level_and_a_visit_closes_them()
    {
        await erp.MasterAsync("service-levels", new { code = "SLA-HIGH", name = "Tinggi", priority = "High", respondHours = 2, resolveHours = 8 });
        await erp.MasterAsync("service-levels", new { code = "SLA-VIP", name = "Pelanggan utama", priority = "High", partnerId = erp.Customer, respondHours = 1, resolveHours = 4 });
        var ticket = await erp.MasterAsync("tickets", new { code = "TCK-SLA", name = "AC rusak", priority = "High", partnerId = erp.Customer });
        var t = await erp.GetAsync("tickets", ticket);
        var respondBy = t["respondBy"]!.GetValue<DateTime>();
        var resolveBy = t["resolveBy"]!.GetValue<DateTime>();
        Assert.Equal(3, (resolveBy - respondBy).TotalHours, 0.01); // the customer's own level: 1 and 4 hours
        var visit = await erp.PostAsync("service-visits", await erp.DraftAsync("service-visits", new { partnerId = erp.Customer, ticketId = ticket, technician = "Joko", hours = 2, workDone = "Ganti kapasitor" }));
        t = await erp.GetAsync("tickets", ticket);
        Assert.Equal(("Closed", false), (t["status"]!.ToString(), (bool)t["late"]!));
        var report = await erp.Run<BagusErp.Kernel.Api.ReportRunner, TableModel>(r => r.RunAsync("service-levels", ErpFixture.Today, ErpFixture.Today));
        Assert.Equal(100m, (decimal)report.Rows.Single(r => (string)r[0]! == "High")[3]!);
    }

    [Fact]
    public async Task A_person_has_one_appointment_at_a_time()
    {
        var day = ErpFixture.Today.AddDays(3);
        await erp.MasterAsync("appointments", new { code = "AP-1", name = "Survei", date = day, starts = "09:00", minutes = 90, person = "Rina" });
        await Assert.ThrowsAsync<BusinessRuleException>(() => erp.MasterAsync("appointments", new { code = "AP-2", name = "Demo", date = day, starts = "10:00", minutes = 30, person = "Rina" }));
        await erp.MasterAsync("appointments", new { code = "AP-3", name = "Demo", date = day, starts = "10:30", minutes = 30, person = "Rina" });
        var load = await erp.Run<BagusErp.Kernel.Api.ReportRunner, TableModel>(r => r.RunAsync("staff-load", ErpFixture.Today, ErpFixture.Today));
        Assert.Equal(2m, (decimal)load.Rows.Single(r => (string)r[0]! == "Rina")[^1]!);
    }

    [Fact]
    public async Task A_delivery_gives_a_warranty_per_serial_number()
    {
        var phone = await erp.MasterAsync("items", new { code = "WR-PHONE", name = "Telepon", trackSerial = true, warrantyMonths = 12, purchasePrice = 1_000_000 });
        var po = await erp.PostAsync("purchase-orders", await erp.DraftAsync("purchase-orders", new { partnerId = erp.Vendor, warehouseId = erp.Warehouse, lines = new[] { new { itemId = phone, qty = 2, unitPrice = 1_000_000 } } }));
        var gr = await erp.ConvertAsync("purchase-orders", po, "goods-receipts");
        var g = await erp.GetAsync("goods-receipts", gr); g["lines"]![0]!["serials"] = "WR1..WR2";
        await erp.Run<DocumentService, JsonObject>(s => s.UpdateAsync("goods-receipts", gr, g, (int)g["version"]!));
        await erp.PostAsync("goods-receipts", gr);
        var delivery = await erp.PostAsync("deliveries", await erp.DraftAsync("deliveries", new { partnerId = erp.Customer, warehouseId = erp.Warehouse, lines = new[] { new { itemId = phone, qty = 2, serials = "WR1..WR2" } } }));
        var w = await erp.As(erp.Admin, sp => sp.GetRequiredService<ErpDbContext>().Set<BagusErp.Sales.Domain.Warranty>().AsNoTracking().Where(x => x.DeliveryId == delivery).OrderBy(x => x.Serial).ToListAsync());
        Assert.Equal(["WR1", "WR2"], w.Select(x => x.Serial));
        Assert.Equal(ErpFixture.Today.AddMonths(12), w[0].Until);
        await erp.ActAsync("deliveries", delivery, DocumentAction.Cancel, "salah");
        Assert.False(await erp.As(erp.Admin, sp => sp.GetRequiredService<ErpDbContext>().Set<BagusErp.Sales.Domain.Warranty>().AnyAsync(x => x.DeliveryId == delivery && x.Active)));
    }
}
