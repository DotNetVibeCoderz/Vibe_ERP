using BagusErp.Abstractions;
using BagusErp.Inventory.Contracts;
using BagusErp.Kernel.Data;
using BagusErp.Manufacturing.Domain;
using Microsoft.EntityFrameworkCore;

namespace BagusErp.Manufacturing.Application;

/// <summary>Finite-capacity planning without data access, so it can be tested on its own.</summary>
public static class Scheduler
{
    public sealed record Operation(Guid WorkCenterId, string Name, decimal Hours);
    public sealed record Job(Guid Id, DateOnly Earliest, DateOnly? Due, IReadOnlyList<Operation> Operations);
    public sealed record Slot(Guid JobId, int Step, Guid WorkCenterId, string Name, DateOnly Start, DateOnly End, decimal Hours);

    /// <summary>
    /// Plans forward, the earliest due date first. Each operation takes the first free hours of its work center on or after the day the one before
    /// it ends, over as many days as it needs. A day never holds more hours than the work center has.
    /// </summary>
    public static List<Slot> Plan(IEnumerable<Job> jobs, IReadOnlyDictionary<Guid, decimal> hoursPerDay, DateOnly from)
    {
        var used = new Dictionary<(Guid, DateOnly), decimal>();
        var result = new List<Slot>();
        foreach (var job in jobs.OrderBy(j => j.Due ?? DateOnly.MaxValue).ThenBy(j => j.Earliest).ThenBy(j => j.Id))
        {
            var day = Working(job.Earliest > from ? job.Earliest : from);
            for (var i = 0; i < job.Operations.Count; i++)
            {
                var o = job.Operations[i];
                var capacity = hoursPerDay.GetValueOrDefault(o.WorkCenterId);
                if (capacity <= 0) throw new BusinessRuleException($"The work center for '{o.Name}' has no capacity.");
                if (o.Hours > capacity * 2000) throw new BusinessRuleException($"'{o.Name}' needs {o.Hours:N0} hours, more than eight years of its work center.");
                DateOnly? start = null;
                for (var left = o.Hours; ; day = Working(day.AddDays(1)))
                {
                    var take = Math.Min(left, capacity - used.GetValueOrDefault((o.WorkCenterId, day)));
                    if (take > 0 || o.Hours == 0) start ??= day;
                    if (take > 0) { used[(o.WorkCenterId, day)] = used.GetValueOrDefault((o.WorkCenterId, day)) + take; left -= take; }
                    if (left <= 0) break;
                }
                result.Add(new(job.Id, i + 1, o.WorkCenterId, o.Name, start!.Value, day, o.Hours));
            }
        }
        return result;
    }

    private static DateOnly Working(DateOnly d) => d.DayOfWeek switch { DayOfWeek.Saturday => d.AddDays(2), DayOfWeek.Sunday => d.AddDays(1), _ => d };
}

public sealed record ScheduledOrder(Guid Id, string DocNo, string Item, decimal Qty, DateOnly? NeededBy, DateOnly Start, DateOnly End, int DaysLate, IReadOnlyList<ScheduledStep> Steps);
public sealed record ScheduledStep(string Operation, Guid WorkCenterId, string WorkCenter, DateOnly Start, DateOnly End, decimal Hours);

public sealed class ScheduleService(ErpDbContext db, ErpContext ctx, IItemCatalog items)
{
    public const string Read = "manufacturing.schedule.read", Update = "manufacturing.schedule.update";

    private IQueryable<WorkOrder> Open => db.Set<WorkOrder>().Where(w => w.Status == DocumentStatus.Draft || w.Status == DocumentStatus.Submitted || w.Status == DocumentStatus.Approved);

    /// <summary>Open work orders over the real capacity of the work centers, from today.</summary>
    public async Task<List<ScheduledOrder>> PlanAsync(CancellationToken ct = default)
    {
        ctx.Require(Read);
        var orders = await Open.AsNoTracking().ToListAsync(ct);
        var boms = await db.Set<Bom>().AsNoTracking().Where(b => b.RoutingId != null).ToDictionaryAsync(b => b.Id, b => b.RoutingId!.Value, ct);
        var routings = await db.Set<Routing>().AsNoTracking().ToDictionaryAsync(r => r.Id, ct);
        var centers = await db.Set<WorkCenter>().AsNoTracking().ToDictionaryAsync(c => c.Id, ct);
        var info = await items.GetAsync(orders.Select(o => o.ItemId), ct);
        var jobs = new List<Scheduler.Job>();
        foreach (var o in orders)
            if (boms.TryGetValue(o.BomId, out var id) && routings.TryGetValue(id, out var r) && r.Lines.Count > 0)
                jobs.Add(new(o.Id, o.Date, o.NeededBy ?? o.PlannedEnd, [.. r.Lines.OrderBy(l => l.LineNo).Select(l => new Scheduler.Operation(l.WorkCenterId, l.Operation, l.SetupHours + l.HoursPerUnit * o.Qty))]));
        var slots = Scheduler.Plan(jobs, centers.ToDictionary(c => c.Key, c => c.Value.HoursPerDay), ctx.Today).ToLookup(s => s.JobId);
        return [.. orders.Where(o => slots.Contains(o.Id)).Select(o =>
        {
            var s = slots[o.Id].OrderBy(x => x.Step).ToList();
            DateOnly end = s.Max(x => x.End); var due = o.NeededBy ?? o.PlannedEnd;
            return new ScheduledOrder(o.Id, o.DocNo, info.TryGetValue(o.ItemId, out var i) ? i.Name : "?", o.Qty, due, s.Min(x => x.Start), end, due is { } d && end > d ? end.DayNumber - d.DayNumber : 0,
                [.. s.Select(x => new ScheduledStep(x.Name, x.WorkCenterId, centers[x.WorkCenterId].Name, x.Start, x.End, x.Hours))]);
        }).OrderBy(o => o.Start).ThenBy(o => o.End)];
    }

    /// <summary>Writes the planned dates to the work orders. The day an order is needed stays as it is.</summary>
    public async Task<int> ApplyAsync(CancellationToken ct = default)
    {
        ctx.Require(Update);
        return await db.InTransactionAsync(async () =>
        {
            var plan = (await PlanAsync(ct)).ToDictionary(p => p.Id);
            var changed = 0;
            foreach (var w in (await Open.ToListAsync(ct)).Where(w => plan.ContainsKey(w.Id)))
            {
                var p = plan[w.Id];
                w.NeededBy ??= w.PlannedEnd;
                if ((w.PlannedStart, w.PlannedEnd) == (p.Start, p.End)) continue;
                (w.PlannedStart, w.PlannedEnd) = (p.Start, p.End);
                changed++;
            }
            await db.SaveChangesAsync(ct);
            return changed;
        }, ct);
    }
}
