using BagusErp.Abstractions;
using BagusErp.Finance.Contracts;
using BagusErp.Finance.Domain;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Documents;
using Microsoft.EntityFrameworkCore;

namespace BagusErp.Finance.Application;

public sealed class VehicleLogHandler(ErpDbContext db, ILedger ledger) : DocumentHandler<VehicleLog>
{
    protected override async Task ValidateAsync(VehicleLog l, CancellationToken ct)
    {
        if (l.Amount <= 0 || l.Litres < 0 || l.Odometer < 0) throw new ValidationException("The amount is not valid.");
        var id = l.VehicleId;
        var current = await db.Set<Vehicle>().Where(v => v.Id == id).Select(v => v.Odometer).FirstAsync(ct);
        if (l.Odometer > 0 && l.Odometer < current) throw new BusinessRuleException($"The odometer was already at {current:N0} km.");
    }

    protected override async Task PostAsync(VehicleLog l, CancellationToken ct)
    {
        var v = await db.Set<Vehicle>().FirstAsync(x => x.Id == l.VehicleId, ct);
        if (l.Odometer > v.Odometer) v.Odometer = l.Odometer;
        await ledger.PostAsync(new("vehicle-costs", l.Id, l.DocNo, l.Date, $"{v.Plate}: {l.Kind}",
            [l.ExpenseAccountId is { } account ? new("", l.Amount, v.Plate, AccountId: account) : new(AccountKeys.Expense, l.Amount, v.Plate), new("", -l.Amount, AccountId: l.CashAccountId)], v.CostCenterId), ct);
    }

    protected override Task CancelAsync(VehicleLog l, CancellationToken ct) => ledger.ReverseAsync("vehicle-costs", l.Id, db.Today, ct);
}

public sealed class FleetQueries(ErpDbContext db)
{
    /// <summary>Cost, distance and cost per kilometre of each vehicle in the period.</summary>
    public async Task<TableModel> CostsAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var logs = await db.Set<VehicleLog>().AsNoTracking().Where(l => l.Status == DocumentStatus.Posted && l.Date >= from && l.Date <= to).ToListAsync(ct);
        var vehicles = await db.Set<Vehicle>().AsNoTracking().OrderBy(v => v.Plate).ToListAsync(ct);
        return new("", [new("Plate", "Plate"), new("Model", "Model"), new("Cost", "Cost", true), new("Litres", "Litres", true), new("Km", "Km", true), new("Cost per km", "Cost per km", true)],
            [.. vehicles.Select(v => (v, mine: logs.Where(l => l.VehicleId == v.Id).ToList())).Where(x => x.mine.Count > 0).Select(x =>
            {
                var read = x.mine.Where(l => l.Odometer > 0).Select(l => l.Odometer).ToList();
                var km = read.Count > 1 ? read.Max() - read.Min() : 0;
                var cost = x.mine.Sum(l => l.Amount);
                return new object?[] { x.v.Plate, x.v.Model, cost, x.mine.Sum(l => l.Litres), km, km == 0 ? null : Money.Round(cost / km, 0) };
            })]);
    }
}
