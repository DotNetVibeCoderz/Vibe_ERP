using BagusErp.Abstractions;
using BagusErp.Finance.Domain;
using BagusErp.Kernel.Data;
using Microsoft.EntityFrameworkCore;

namespace BagusErp.Tests;

/// <summary>Vehicles and rentals.</summary>
public class FleetTests(ErpFixture erp) : IClassFixture<ErpFixture>
{
    private Task<Guid> CashAsync() => erp.As(erp.Admin, sp => sp.GetRequiredService<ErpDbContext>().Set<Account>().Where(a => a.Code == "1110").Select(a => a.Id).FirstAsync());

    [Fact]
    public async Task Vehicle_costs_are_booked_and_measured_per_kilometre()
    {
        var cash = await CashAsync();
        var truck = await erp.MasterAsync("vehicles", new { code = "B9123XY", name = "Truk box", plate = "B 9123 XY" });
        await erp.PostAsync("vehicle-costs", await erp.DraftAsync("vehicle-costs", new { vehicleId = truck, kind = "Fuel", odometer = 10_000, litres = 50, amount = 500_000, cashAccountId = cash }));
        await erp.PostAsync("vehicle-costs", await erp.DraftAsync("vehicle-costs", new { vehicleId = truck, kind = "Fuel", odometer = 10_500, litres = 40, amount = 400_000, cashAccountId = cash }));
        await Assert.ThrowsAsync<BusinessRuleException>(async () => await erp.PostAsync("vehicle-costs", await erp.DraftAsync("vehicle-costs", new { vehicleId = truck, kind = "Fuel", odometer = 9_000, amount = 1, cashAccountId = cash })));
        var t = await erp.Run<BagusErp.Kernel.Api.ReportRunner, TableModel>(r => r.RunAsync("fleet-costs", ErpFixture.Today, ErpFixture.Today));
        var row = t.Rows.Single();
        Assert.Equal((900_000m, 500m, 1_800m), ((decimal)row[2]!, (decimal)row[4]!, (decimal)row[5]!));
        Assert.Equal(10_500m, (decimal)(await erp.GetAsync("vehicles", truck))["odometer"]!);
    }

    [Fact]
    public async Task Rented_items_cannot_be_lent_twice_and_are_invoiced_for_the_days_used()
    {
        var tent = await erp.MasterAsync("items", new { code = "RN-TENT", name = "Tenda", purchasePrice = 1 });
        await erp.BuyAsync(tent, 3, 1_000_000);
        var today = ErpFixture.Today;
        object Rent(decimal qty) => new { partnerId = erp.Customer, warehouseId = erp.Warehouse, date = today, until = today.AddDays(6), lines = new[] { new { itemId = tent, qty, unitPrice = 150_000 } } };
        var first = await erp.PostAsync("rentals", await erp.DraftAsync("rentals", Rent(2)));
        await Assert.ThrowsAsync<BusinessRuleException>(async () => await erp.PostAsync("rentals", await erp.DraftAsync("rentals", Rent(2))));
        var invoice = await erp.Run<BagusErp.Sales.Application.RentalService, Guid>(s => s.ReturnAsync(first, today.AddDays(3)));
        var i = await erp.GetAsync("sales-invoices", invoice);
        Assert.Equal((8m, 1_200_000m), ((decimal)i["lines"]![0]!["qty"]!, (decimal)i["subtotal"]!)); // two tents for four days
        await erp.PostAsync("rentals", await erp.DraftAsync("rentals", Rent(2))); // free again
    }
}
