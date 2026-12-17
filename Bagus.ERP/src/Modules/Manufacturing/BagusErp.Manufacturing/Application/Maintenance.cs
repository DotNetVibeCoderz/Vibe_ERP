using BagusErp.Abstractions;
using BagusErp.Finance.Contracts;
using BagusErp.Inventory.Contracts;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Documents;
using BagusErp.Kernel.Email;
using BagusErp.Kernel.Platform;
using BagusErp.Kernel.Security;
using BagusErp.Manufacturing.Domain;
using Microsoft.EntityFrameworkCore;

namespace BagusErp.Manufacturing.Application;

public sealed class EquipmentRule : IRecordRule
{
    public Task CheckAsync(AuditableEntity record, CancellationToken ct)
    {
        var e = (Equipment)record;
        if (e.EveryDays is < 0 or > 3650) throw new ValidationException("Maintain every 0 to 3650 days.");
        e.NextDue = e.EveryDays == 0 ? null : (e.LastMaintainedOn ?? ErpClock.DefaultToday).AddDays(e.EveryDays);
        return Task.CompletedTask;
    }
}

public sealed class MaintenanceHandler(ErpDbContext db, IStockLedger stock, ILedger ledger) : DocumentHandler<MaintenanceOrder>
{
    protected override Task ValidateAsync(MaintenanceOrder m, CancellationToken ct)
    {
        if (m.DowntimeHours < 0 || m.Lines.Exists(l => l.Qty <= 0)) throw new ValidationException("Quantities and hours cannot be negative.");
        if (m.Lines.Count > 0 && m.WarehouseId is null) throw new ValidationException("Choose the warehouse the parts come from.");
        return Task.CompletedTask;
    }

    protected override async Task PostAsync(MaintenanceOrder m, CancellationToken ct)
    {
        m.PartsCost = 0;
        await stock.PrepareAsync(m.Lines.Select(l => (l.ItemId, m.WarehouseId!.Value)), ct);
        foreach (var l in m.Lines) m.PartsCost += await stock.IssueAsync(new("maintenance-orders", m.Id, m.DocNo, m.Date, l.ItemId, m.WarehouseId!.Value, l.Qty), ct);
        if (m.PartsCost != 0) await ledger.PostAsync(new("maintenance-orders", m.Id, m.DocNo, m.Date, $"Maintenance {m.DocNo}", [new(AccountKeys.Expense, m.PartsCost), new(AccountKeys.Inventory, -m.PartsCost)]), ct);
        if (m.Kind == MaintenanceKind.Preventive && await db.Set<Equipment>().FirstOrDefaultAsync(e => e.Id == m.EquipmentId, ct) is { } e)
            (e.LastMaintainedOn, e.NextDue) = (m.Date, e.EveryDays == 0 ? null : m.Date.AddDays(e.EveryDays));
    }

    protected override async Task CancelAsync(MaintenanceOrder m, CancellationToken ct)
    {
        await stock.ReverseAsync("maintenance-orders", m.Id, db.Today, ct);
        await ledger.ReverseAsync("maintenance-orders", m.Id, db.Today, ct);
    }
}

public sealed class NonConformanceHandler : DocumentHandler<NonConformance>
{
    protected override Task ValidateAsync(NonConformance n, CancellationToken ct) =>
        string.IsNullOrWhiteSpace(n.Cause) || string.IsNullOrWhiteSpace(n.Prevention) ? throw new ValidationException("Write down the cause and what prevents it before closing.") : Task.CompletedTask;
}

/// <summary>Drafts a preventive order for equipment that is due within three days and has no open order. Runs at most every ten minutes.</summary>
public sealed class MaintenanceJob(ErpScopeFactory scopes) : IScheduledJob
{
    private DateTime _last;

    public async Task<int> RunAsync(DateTime now, CancellationToken ct)
    {
        if (now - _last < TimeSpan.FromMinutes(10)) return 0;
        _last = now;
        List<Company> companies;
        await using (var scope = scopes.CreateSystem())
            companies = await scope.ServiceProvider.GetRequiredService<ErpDbContext>().Set<Company>().IgnoreQueryFilters().AsNoTracking().ToListAsync(ct);
        var made = 0;
        foreach (var c in companies)
        {
            await using var scope = scopes.CreateSystem(c.TenantId, c.Id);
            var sp = scope.ServiceProvider;
            var db = sp.GetRequiredService<ErpDbContext>();
            var soon = db.Today.AddDays(3);
            var open = db.Set<MaintenanceOrder>().Where(m => m.Status != DocumentStatus.Posted && m.Status != DocumentStatus.Cancelled).Select(m => m.EquipmentId);
            foreach (var e in await db.Set<Equipment>().AsNoTracking().Where(e => e.Active && e.NextDue != null && e.NextDue <= soon && !open.Contains(e.Id)).ToListAsync(ct))
            {
                await sp.GetRequiredService<DocumentService>().InsertAsync(new MaintenanceOrder { Date = e.NextDue!.Value < db.Today ? db.Today : e.NextDue.Value, EquipmentId = e.Id, Kind = MaintenanceKind.Preventive, Task = $"Preventive maintenance of {e.Name}" }, ct);
                made++;
            }
        }
        return made;
    }
}
