using System.Text.Json.Nodes;
using BagusErp.Abstractions;
using BagusErp.Finance.Contracts;
using BagusErp.Inventory.Contracts;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Documents;
using BagusErp.Manufacturing.Domain;
using BagusErp.Purchasing.Contracts;
using BagusErp.Sales.Contracts;
using Microsoft.EntityFrameworkCore;

namespace BagusErp.Manufacturing.Application;

public sealed class WorkOrderHandler(ErpDbContext db, IStockLedger stock, ILedger ledger, IItemCatalog items, ISubledger subledger) : DocumentHandler<WorkOrder>
{
    private async Task<Bom> BomAsync(WorkOrder w, CancellationToken ct) => await db.Set<Bom>().AsNoTracking().FirstOrDefaultAsync(b => b.Id == w.BomId && b.Active, ct) ?? throw new ValidationException("The bill of materials was not found.");

    public static decimal Needed(BomLine l, decimal qty, decimal output) => Money.Round(l.Qty * qty / output * (1 + l.ScrapPct / 100), 4);

    protected override async Task BeforeSaveAsync(WorkOrder w, CancellationToken ct)
    {
        var bom = await BomAsync(w, ct);
        w.ItemId = bom.ItemId;
        if (w.Lines.Count == 0) w.Lines.AddRange(bom.Lines.OrderBy(l => l.LineNo).Select((l, i) => new WorkOrderLine { LineNo = i + 1, ItemId = l.ItemId, Qty = l.ByProduct ? Money.Round(l.Qty * w.Qty / bom.OutputQty, 4) : Needed(l, w.Qty, bom.OutputQty), ByProduct = l.ByProduct, CostSharePct = l.CostSharePct }));
        w.PlannedStart ??= w.Date;
        if (w.PlannedEnd < w.PlannedStart) throw new ValidationException("The end date is before the start date.");
        if (w.SubcontractorId is not null && (w.SubcontractFee < 0 || w.Disassemble)) throw new ValidationException("A subcontracted order needs a fee of zero or more and cannot take items apart.");
        // A subcontractor's fee replaces the cost of our own work centers.
        w.ConversionCost = w.SubcontractorId is null ? await ConversionCostAsync(bom, w.Qty, ct) : Money.Round(w.SubcontractFee * w.Qty, 0);
    }

    private async Task<decimal> ConversionCostAsync(Bom bom, decimal qty, CancellationToken ct)
    {
        if (bom.RoutingId is not { } id || await db.Set<Routing>().AsNoTracking().FirstOrDefaultAsync(r => r.Id == id, ct) is not { } routing) return 0;
        var centers = routing.Lines.Select(l => l.WorkCenterId).ToArray();
        var rates = await db.Set<WorkCenter>().Where(c => centers.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.HourlyRate, ct);
        return Money.Round(routing.Lines.Sum(l => (l.SetupHours + l.HoursPerUnit * qty) * rates.GetValueOrDefault(l.WorkCenterId)), 0);
    }

    protected override async Task PostAsync(WorkOrder w, CancellationToken ct)
    {
        var bom = await BomAsync(w, ct);
        if (!w.Disassemble && bom.RequireInspection && !await db.Set<Inspection>().AnyAsync(i => i.WorkOrderId == w.Id && i.Status == DocumentStatus.Posted && i.Result == InspectionResult.Pass, ct))
            throw new BusinessRuleException($"{w.DocNo} needs a passed quality inspection first.");
        var material = 0m;
        await stock.PrepareAsync(w.Lines.Select(l => (l.ItemId, w.WarehouseId)).Append((w.ItemId, w.WarehouseId)), ct);
        if (w.Disassemble)
        {
            // The items go out at their cost, which is shared over the materials by their purchase prices.
            var value = await stock.IssueAsync(new("work-orders", w.Id, w.DocNo, w.Date, w.ItemId, w.WarehouseId, w.Qty, null, w.Serials), ct);
            var prices = await items.GetAsync(w.Lines.Select(l => l.ItemId), ct);
            var weights = w.Lines.Select(l => Math.Max(prices[l.ItemId].PurchasePrice, 0.0001m) * l.Qty).ToList();
            decimal given = 0;
            for (var i = 0; i < w.Lines.Count; i++)
            {
                var part = i == w.Lines.Count - 1 ? value - given : Money.Round(value * weights[i] / weights.Sum(), 0);
                await stock.ReceiveAsync(new("work-orders", w.Id, w.DocNo, w.Date, w.Lines[i].ItemId, w.WarehouseId, w.Lines[i].Qty, w.Lines[i].BatchNo ?? w.DocNo, w.Lines[i].Serials), part, ct);
                given += part;
            }
            (w.MaterialCost, w.UnitCost) = (value, Money.Round(value / w.Qty));
            return; // stock to stock: the books do not change
        }
        var from = w.MaterialsWarehouseId ?? w.WarehouseId;
        if (from != w.WarehouseId) await stock.PrepareAsync(w.Lines.Select(l => (l.ItemId, from)), ct);
        foreach (var l in w.Lines.Where(l => !l.ByProduct)) material += await stock.IssueAsync(new("work-orders", w.Id, w.DocNo, w.Date, l.ItemId, from, l.Qty, l.BatchNo, l.Serials), ct);
        var total = material + w.ConversionCost;
        // By-products take their share of the cost; the finished item takes the rest.
        var shares = 0m;
        foreach (var l in w.Lines.Where(l => l.ByProduct))
        {
            var part = Money.Round(total * l.CostSharePct / 100, 0);
            await stock.ReceiveAsync(new("work-orders", w.Id, w.DocNo, w.Date, l.ItemId, w.WarehouseId, l.Qty, l.BatchNo ?? w.DocNo, l.Serials), part, ct);
            shares += part;
        }
        await stock.ReceiveAsync(new("work-orders", w.Id, w.DocNo, w.Date, w.ItemId, w.WarehouseId, w.Qty, w.DocNo, w.Serials), total - shares, ct);
        (w.MaterialCost, w.UnitCost) = (material, Money.Round((total - shares) / w.Qty));
        await ledger.PostAsync(new("work-orders", w.Id, w.DocNo, w.Date, $"Work order {w.DocNo}",
            [new(AccountKeys.Wip, total, "Cost of production"), new(AccountKeys.Inventory, -material, "Material"),
             w.SubcontractorId is { } maker ? new(AccountKeys.Payable, -w.ConversionCost, "Subcontracting", maker) : new(AccountKeys.OverheadAbsorbed, -w.ConversionCost, "Conversion cost"),
             new(AccountKeys.Inventory, total, "Finished goods"), new(AccountKeys.Wip, -total, "Finished goods")]), ct);
        if (w.SubcontractorId is { } subcontractor && w.ConversionCost > 0)
        {
            var currency = await ledger.BaseCurrencyAsync(ct);
            await subledger.OpenAsync(new(OpenItemKind.Payable, subcontractor, "work-orders", w.Id, w.DocNo, w.Date, w.Date.AddDays(30), currency, 1, w.ConversionCost), ct);
        }
    }

    protected override async Task CancelAsync(WorkOrder w, CancellationToken ct)
    {
        var today = db.Today;
        if (w.SubcontractorId is not null) await subledger.VoidAsync("work-orders", w.Id, ct);
        await stock.ReverseAsync("work-orders", w.Id, today, ct);
        await ledger.ReverseAsync("work-orders", w.Id, today, ct);
    }
}

public sealed class InspectionHandler(IServiceProvider sp) : DocumentHandler<Inspection>
{
    protected override Task BeforeSaveAsync(Inspection i, CancellationToken ct)
    {
        if (i.SampleSize <= 0 || i.Defects < 0 || i.Defects > i.SampleSize || i.Allowed < 0) throw new ValidationException("The sample size or number of defects is not valid.");
        i.Result = i.Defects <= i.Allowed ? InspectionResult.Pass : InspectionResult.Fail;
        return Task.CompletedTask;
    }

    /// <summary>A failed inspection opens a non-conformance to find the cause.</summary>
    protected override Task PostAsync(Inspection i, CancellationToken ct) => i.Result == InspectionResult.Fail
        ? sp.GetRequiredService<DocumentService>().InsertAsync(new NonConformance { Date = i.Date, InspectionId = i.Id, Qty = i.Defects, Description = $"{i.DocNo}: {i.Defects} of {i.SampleSize} defective, {i.Allowed} allowed." }, ct)
        : Task.CompletedTask;
}

public sealed class BomRule(ErpDbContext db) : IRecordRule
{
    public async Task CheckAsync(AuditableEntity record, CancellationToken ct)
    {
        var bom = (Bom)record;
        if (bom.Lines.Count(l => !l.ByProduct) == 0 || bom.OutputQty <= 0) throw new ValidationException("Add at least one material and an output quantity.");
        if (bom.Lines.Any(l => l.CostSharePct < 0 || (!l.ByProduct && l.CostSharePct != 0)) || bom.Lines.Sum(l => l.CostSharePct) >= 100) throw new ValidationException("Only by-products take a share of the cost, together less than 100%.");
        var all = await db.Set<Bom>().AsNoTracking().Where(b => b.Active && b.Id != bom.Id).ToListAsync(ct);
        Mrp.Levels([.. all.Select(Mrp.Recipe.From), Mrp.Recipe.From(bom)]);
    }
}

/// <summary>Pure planning logic, separated from data access so it can be tested on its own.</summary>
public static class Mrp
{
    public sealed record Recipe(Guid BomId, Guid ItemId, decimal OutputQty, (Guid ItemId, decimal QtyPerBatch)[] Materials)
    {
        public static Recipe From(Bom b) => new(b.Id, b.ItemId, b.OutputQty, [.. b.Lines.Where(l => !l.ByProduct).Select(l => (l.ItemId, l.Qty * (1 + l.ScrapPct / 100)))]);
    }

    public sealed record Planned(Guid ItemId, Guid? BomId, decimal OnHand, decimal Incoming, decimal Demand, decimal Shortage, decimal Quantity);

    /// <summary>Low-level code per item: an item is planned only after everything that consumes it.</summary>
    public static Dictionary<Guid, int> Levels(IReadOnlyList<Recipe> recipes)
    {
        var byItem = recipes.ToLookup(r => r.ItemId);
        var level = new Dictionary<Guid, int>();
        void Visit(Guid item, int depth, HashSet<Guid> path)
        {
            if (!path.Add(item)) throw new BusinessRuleException("The bills of materials contain a loop: an item is made from itself.");
            if (!level.TryGetValue(item, out var known) || known < depth)
            {
                level[item] = depth;
                foreach (var m in byItem[item].Take(1).SelectMany(r => r.Materials)) Visit(m.ItemId, depth + 1, path);
            }
            path.Remove(item);
        }
        foreach (var r in recipes) Visit(r.ItemId, 0, []);
        return level;
    }

    public static List<Planned> Plan(IReadOnlyList<Recipe> recipes, IReadOnlyDictionary<Guid, decimal> demand, IReadOnlyDictionary<Guid, decimal> onHand, IReadOnlyDictionary<Guid, decimal> incoming, IReadOnlyDictionary<Guid, (decimal ReorderPoint, decimal ReorderQty)> policy)
    {
        var level = Levels(recipes);
        var recipe = recipes.GroupBy(r => r.ItemId).ToDictionary(g => g.Key, g => g.First());
        var gross = demand.ToDictionary(x => x.Key, x => x.Value);
        var result = new List<Planned>();
        foreach (var item in demand.Keys.Concat(level.Keys).Concat(policy.Keys).Distinct().OrderBy(i => level.GetValueOrDefault(i)).ThenBy(i => i))
        {
            var need = gross.GetValueOrDefault(item);
            var (point, batch) = policy.GetValueOrDefault(item);
            decimal stock = onHand.GetValueOrDefault(item), coming = incoming.GetValueOrDefault(item);
            var shortage = need + point - stock - coming;
            if (shortage <= 0) continue;
            var qty = Math.Ceiling(Math.Max(shortage, batch));
            var r = recipe.GetValueOrDefault(item);
            result.Add(new(item, r?.BomId, stock, coming, need, shortage, qty));
            if (r is null) continue;
            foreach (var (m, per) in r.Materials) gross[m] = gross.GetValueOrDefault(m) + per * qty / r.OutputQty;
        }
        return result;
    }
}

public sealed record MrpRow(Guid ItemId, string Code, string Name, Guid? BomId, decimal OnHand, decimal Incoming, decimal Demand, decimal Shortage, decimal Quantity, int LeadTimeDays);

public sealed class MrpService(ErpDbContext db, ErpContext ctx, IItemCatalog items, IStockQueries stock, ISalesQueries sales, IPurchasingQueries purchasing, DocumentService documents)
{
    public async Task<List<MrpRow>> PlanAsync(CancellationToken ct = default)
    {
        ctx.Require("manufacturing.mrp.run");
        var catalog = (await items.SearchAsync(null, 50_000, ct)).Where(i => i.IsStock).ToDictionary(i => i.Id);
        var boms = await db.Set<Bom>().AsNoTracking().Where(b => b.Active).ToListAsync(ct);
        var open = await db.Set<WorkOrder>().AsNoTracking().Where(w => w.Status == DocumentStatus.Draft || w.Status == DocumentStatus.Submitted || w.Status == DocumentStatus.Approved).ToListAsync(ct);
        static Dictionary<Guid, decimal> Sum(IEnumerable<(Guid Id, decimal Qty)> rows) => rows.GroupBy(r => r.Id).ToDictionary(g => g.Key, g => g.Sum(x => x.Qty));
        // The master production schedule adds what is planned for periods that have not ended.
        var today = db.Today;
        var planned = await db.Set<ProductionPlan>().AsNoTracking().Where(p => p.Active && p.To >= today).Select(p => new { p.ItemId, p.Qty }).ToListAsync(ct);
        var plan = Mrp.Plan([.. boms.Select(Mrp.Recipe.From)],
            Sum((await sales.OpenDemandAsync(ct)).Select(d => (d.ItemId, d.Qty)).Concat(open.SelectMany(w => w.Lines).Select(l => (l.ItemId, l.Qty))).Concat(planned.Select(p => (p.ItemId, p.Qty))).Where(x => catalog.ContainsKey(x.Item1))),
            Sum((await stock.LevelsAsync(null, ct)).Select(l => (l.ItemId, l.Qty))),
            Sum((await purchasing.OpenSupplyAsync(ct)).Select(s => (s.ItemId, s.Qty)).Concat(open.Select(w => (w.ItemId, w.Qty)))),
            catalog.Values.ToDictionary(i => i.Id, i => (i.ReorderPoint, i.ReorderQty)));
        return [.. plan.Where(p => catalog.ContainsKey(p.ItemId)).Select(p => { var i = catalog[p.ItemId]; return new MrpRow(p.ItemId, i.Code, i.Name, p.BomId, p.OnHand, p.Incoming, p.Demand, p.Shortage, p.Quantity, i.LeadTimeDays); })];
    }

    /// <summary>Turns the plan into draft work orders and one purchase requisition.</summary>
    public async Task<(int WorkOrders, int PurchaseLines)> ApplyAsync(Guid warehouseId, CancellationToken ct = default)
    {
        var plan = await PlanAsync(ct);
        return await db.InTransactionAsync(async () =>
        {
            var today = ctx.Today;
            foreach (var p in plan.Where(p => p.BomId is not null))
                await documents.InsertAsync(new WorkOrder { Date = today, BomId = p.BomId!.Value, Qty = p.Quantity, WarehouseId = warehouseId, NeededBy = today.AddDays(p.LeadTimeDays), PlannedStart = today, PlannedEnd = today.AddDays(p.LeadTimeDays), Reference = "MRP" }, ct);
            var buy = plan.Where(p => p.BomId is null).ToArray();
            if (buy.Length > 0)
                await documents.CreateStepAsync("purchase-requisitions", new JsonObject
                {
                    ["purpose"] = "MRP", ["neededBy"] = today.AddDays(buy.Max(b => b.LeadTimeDays)).ToString("yyyy-MM-dd"),
                    ["lines"] = new JsonArray([.. buy.Select(b => (JsonNode)new JsonObject { ["itemId"] = b.ItemId, ["qty"] = b.Quantity })])
                }, ct);
            return (plan.Count - buy.Length, buy.Length);
        }, ct);
    }

    /// <summary>Planned hours against capacity per work center for work orders that start in the period.</summary>
    public async Task<TableModel> CapacityAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var orders = await db.Set<WorkOrder>().AsNoTracking().Where(w => w.Status != DocumentStatus.Cancelled && w.PlannedStart >= from && w.PlannedStart <= to).Select(w => new { w.BomId, w.Qty }).ToListAsync(ct);
        var routingOf = await db.Set<Bom>().AsNoTracking().Where(b => b.RoutingId != null).ToDictionaryAsync(b => b.Id, b => b.RoutingId!.Value, ct);
        var routings = await db.Set<Routing>().AsNoTracking().ToDictionaryAsync(r => r.Id, ct);
        var hours = new Dictionary<Guid, decimal>();
        foreach (var o in orders)
            if (routingOf.TryGetValue(o.BomId, out var rid) && routings.TryGetValue(rid, out var r))
                foreach (var s in r.Lines) hours[s.WorkCenterId] = hours.GetValueOrDefault(s.WorkCenterId) + s.SetupHours + s.HoursPerUnit * o.Qty;
        var days = Enumerable.Range(0, to.DayNumber - from.DayNumber + 1).Count(d => from.AddDays(d).DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday));
        var rows = (await db.Set<WorkCenter>().AsNoTracking().OrderBy(c => c.Code).ToListAsync(ct)).Select(c =>
        {
            decimal capacity = c.HoursPerDay * days, load = hours.GetValueOrDefault(c.Id);
            return new object?[] { c.Name, load, capacity, capacity == 0 ? 0m : Money.Round(load / capacity * 100, 1) };
        }).ToList();
        return new("", [new("Center", "Work center"), new("Hours", "Planned hours", true), new("Capacity", "Capacity", true), new("Load", "Load %", true)], rows);
    }

    public async Task<DashboardModel> DashboardAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        ctx.Require("manufacturing.reports.read");
        var orders = await db.Set<WorkOrder>().AsNoTracking().Where(w => w.Date >= from && w.Date <= to).Select(w => new { w.Date, w.Status, w.ItemId, w.Qty, w.MaterialCost, w.ConversionCost }).ToListAsync(ct);
        var done = orders.Where(o => o.Status == DocumentStatus.Posted).ToArray();
        var info = await items.GetAsync(done.Select(d => d.ItemId), ct);
        var inspections = await db.Set<Inspection>().AsNoTracking().Where(i => i.Status == DocumentStatus.Posted && i.Date >= from && i.Date <= to).Select(i => i.Result).ToListAsync(ct);
        var capacity = await CapacityAsync(from, to, ct);
        var months = new List<DateOnly>();
        for (var m = new DateOnly(from.Year, from.Month, 1); m <= to; m = m.AddMonths(1)) months.Add(m);
        var byItem = done.GroupBy(d => d.ItemId).Select(g => (Name: info.TryGetValue(g.Key, out var i) ? i.Name : "?", Qty: g.Sum(x => x.Qty))).OrderByDescending(x => x.Qty).Take(8).ToArray();
        return new DashboardModel("Manufacturing", from, to,
            [new("Completed work orders", done.Length, Href: "/d/work-orders"), new("Open work orders", orders.Count(o => o.Status is DocumentStatus.Draft or DocumentStatus.Submitted or DocumentStatus.Approved), Href: "/d/work-orders"), new("Production cost", done.Sum(d => d.MaterialCost + d.ConversionCost)), new("First pass yield", inspections.Count == 0 ? 0 : (decimal)inspections.Count(r => r == InspectionResult.Pass) / inspections.Count, "P1", Href: "/d/inspections")],
            [new("Production cost per month", ChartKind.Column, [.. months.Select(m => m.ToString("MMM yy"))], [new("Material", [.. months.Select(m => done.Where(d => d.Date.Year == m.Year && d.Date.Month == m.Month).Sum(d => d.MaterialCost))]), new("Conversion cost", [.. months.Select(m => done.Where(d => d.Date.Year == m.Year && d.Date.Month == m.Month).Sum(d => d.ConversionCost))])], "/d/work-orders"),
             new("Output by item", ChartKind.Bar, [.. byItem.Select(x => x.Name)], [new("Qty", [.. byItem.Select(x => x.Qty)])])],
            [capacity with { Title = "Work center load" }]);
    }
}
