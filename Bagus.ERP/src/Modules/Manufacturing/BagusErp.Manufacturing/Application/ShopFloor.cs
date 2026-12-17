using BagusErp.Abstractions;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Documents;
using BagusErp.Manufacturing.Domain;
using Microsoft.EntityFrameworkCore;

namespace BagusErp.Manufacturing.Application;

public sealed record JobView(Guid Id, string WorkOrder, Guid WorkOrderId, string Item, string Operation, JobState State, decimal PlannedHours, decimal Hours, decimal QtyDone, decimal Qty, string? Operator, bool Ready);

/// <summary>The shop floor: job cards of released work orders, started and stopped by the people who do the work.</summary>
public sealed class ShopFloorService(ErpDbContext db, ErpContext ctx, BagusErp.Inventory.Contracts.IItemCatalog items)
{
    public const string Use = "manufacturing.job-cards.update";

    /// <summary>Makes the cards of work orders that were released and have none yet.</summary>
    private async Task EnsureAsync(CancellationToken ct)
    {
        var have = db.Set<JobCard>().Select(j => j.WorkOrderId);
        var released = await db.Set<WorkOrder>().AsNoTracking().Where(w => w.Status == DocumentStatus.Approved && !have.Contains(w.Id)).ToListAsync(ct);
        if (released.Count == 0) return;
        var boms = await db.Set<Bom>().AsNoTracking().ToDictionaryAsync(b => b.Id, ct);
        var routings = await db.Set<Routing>().AsNoTracking().ToDictionaryAsync(r => r.Id, ct);
        foreach (var w in released)
            if (boms.GetValueOrDefault(w.BomId)?.RoutingId is { } r && routings.TryGetValue(r, out var routing))
                foreach (var s in routing.Lines.OrderBy(l => l.LineNo))
                    db.Add(new JobCard { CompanyId = ctx.CompanyId, Code = $"{w.DocNo}-{s.LineNo}", Name = s.Operation, WorkOrderId = w.Id, Operation = s.Operation, WorkCenterId = s.WorkCenterId, Step = s.LineNo, PlannedHours = s.SetupHours + s.HoursPerUnit * w.Qty });
        await db.SaveChangesAsync(ct);
    }

    public async Task<List<JobView>> CardsAsync(Guid workCenterId, CancellationToken ct = default)
    {
        ctx.Require("manufacturing.job-cards.read");
        await EnsureAsync(ct);
        var cards = await db.Set<JobCard>().AsNoTracking().Where(j => j.WorkCenterId == workCenterId && j.State != JobState.Done && j.Active).ToListAsync(ct);
        var ids = cards.Select(c => c.WorkOrderId).Distinct().ToArray();
        var orders = await db.Set<WorkOrder>().AsNoTracking().Where(w => ids.Contains(w.Id) && w.Status == DocumentStatus.Approved).ToDictionaryAsync(w => w.Id, ct);
        var names = await items.GetAsync(orders.Values.Select(o => o.ItemId), ct);
        var all = await db.Set<JobCard>().AsNoTracking().Where(j => ids.Contains(j.WorkOrderId)).ToListAsync(ct);
        return [.. cards.Where(c => orders.ContainsKey(c.WorkOrderId)).OrderBy(c => orders[c.WorkOrderId].PlannedStart).ThenBy(c => orders[c.WorkOrderId].DocNo).ThenBy(c => c.Step)
            .Select(c => new JobView(c.Id, orders[c.WorkOrderId].DocNo, c.WorkOrderId, names.TryGetValue(orders[c.WorkOrderId].ItemId, out var n) ? n.Name : "", c.Operation, c.State, c.PlannedHours, Hours(c), c.QtyDone, orders[c.WorkOrderId].Qty, c.Operator,
                // An operation is ready when the one before it is done.
                all.Where(x => x.WorkOrderId == c.WorkOrderId && x.Step < c.Step).All(x => x.State == JobState.Done)))];
    }

    private static decimal Hours(JobCard c) => c.Hours + (c.RunningSince is { } s ? Math.Round((decimal)(DateTime.UtcNow - s).TotalHours, 2) : 0);

    public Task StartAsync(Guid id, CancellationToken ct = default) => ChangeAsync(id, c =>
    {
        if (c.State is JobState.Running or JobState.Done) throw new BusinessRuleException($"{c.Code} is {c.State}.");
        (c.State, c.RunningSince, c.Operator) = (JobState.Running, DateTime.UtcNow, ctx.DisplayName);
    }, ct);

    public Task PauseAsync(Guid id, CancellationToken ct = default) => ChangeAsync(id, c => { Stop(c); c.State = JobState.Paused; }, ct);

    public Task DoneAsync(Guid id, decimal qty, CancellationToken ct = default) => ChangeAsync(id, c =>
    {
        if (qty < 0) throw new ValidationException("Quantity cannot be negative.");
        Stop(c);
        (c.State, c.QtyDone) = (JobState.Done, qty);
    }, ct);

    private static void Stop(JobCard c)
    {
        if (c.RunningSince is { } s) c.Hours += Math.Round((decimal)(DateTime.UtcNow - s).TotalHours, 2);
        c.RunningSince = null;
    }

    private async Task ChangeAsync(Guid id, Action<JobCard> change, CancellationToken ct)
    {
        ctx.Require(Use);
        var c = await db.Set<JobCard>().FirstOrDefaultAsync(j => j.Id == id, ct) ?? throw new NotFoundException("Record was not found.");
        change(c);
        await db.SaveChangesAsync(ct);
    }
}
