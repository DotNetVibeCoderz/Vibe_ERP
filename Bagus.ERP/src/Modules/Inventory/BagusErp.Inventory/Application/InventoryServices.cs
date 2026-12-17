using BagusErp.Abstractions;
using BagusErp.Finance.Contracts;
using BagusErp.Inventory.Contracts;
using BagusErp.Inventory.Domain;
using BagusErp.Kernel.Data;
using Microsoft.EntityFrameworkCore;

namespace BagusErp.Inventory.Application;

public sealed class StockTransferHandler(ErpContext ctx, IStockLedger stock) : DocumentHandler<StockTransfer>
{
    protected override Task ValidateAsync(StockTransfer t, CancellationToken ct)
    {
        if (t.Lines.Count == 0) throw new ValidationException("Add at least one line.");
        if (t.FromWarehouseId == t.ToWarehouseId) throw new ValidationException("Choose two different warehouses.");
        return Task.CompletedTask;
    }

    protected override async Task PostAsync(StockTransfer t, CancellationToken ct)
    {
        await stock.PrepareAsync(t.Lines.SelectMany(l => new[] { (l.ItemId, t.FromWarehouseId), (l.ItemId, t.ToWarehouseId) }), ct);
        foreach (var l in t.Lines)
        {
            var r = new StockRequest("stock-transfers", t.Id, t.DocNo, t.Date, l.ItemId, t.FromWarehouseId, l.Qty, l.BatchNo, l.Serials);
            await stock.ReceiveAsync(r with { WarehouseId = t.ToWarehouseId }, await stock.IssueAsync(r, ct), ct);
        }
    }

    protected override Task CancelAsync(StockTransfer t, CancellationToken ct) => stock.ReverseAsync("stock-transfers", t.Id, ctx.Today, ct);
}

public sealed class StockCountHandler(ErpDbContext db, IStockLedger stock, ILedger ledger) : DocumentHandler<StockCount>
{
    private async Task RefreshAsync(StockCount c, CancellationToken ct)
    {
        var ids = c.Lines.Select(l => l.ItemId).ToArray();
        var warehouse = c.WarehouseId;
        var balances = await db.Set<StockBalance>().AsNoTracking().Where(b => b.WarehouseId == warehouse && ids.Contains(b.ItemId)).ToDictionaryAsync(b => b.ItemId, ct);
        var prices = await db.Set<Item>().AsNoTracking().Where(i => ids.Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => i.PurchasePrice, ct);
        c.DifferenceValue = 0;
        foreach (var l in c.Lines)
        {
            if (l.CountedQty < 0) throw new ValidationException($"Line {l.LineNo}: the counted quantity cannot be negative.");
            var b = balances.GetValueOrDefault(l.ItemId);
            l.SystemQty = b?.Qty ?? 0;
            l.Difference = l.CountedQty - l.SystemQty;
            c.DifferenceValue += Money.Round(l.Difference * (b is { Qty: > 0 } ? b.Value / b.Qty : prices.GetValueOrDefault(l.ItemId)), 0);
        }
    }

    protected override Task BeforeSaveAsync(StockCount c, CancellationToken ct) => RefreshAsync(c, ct);

    protected override Task ValidateAsync(StockCount c, CancellationToken ct)
    {
        if (c.Lines.Count == 0) throw new ValidationException("Add at least one line.");
        if (c.Lines.Select(l => l.ItemId).Distinct().Count() != c.Lines.Count) throw new ValidationException("Each item can appear only once.");
        return Task.CompletedTask;
    }

    protected override async Task PostAsync(StockCount c, CancellationToken ct)
    {
        var before = c.Lines.ToDictionary(l => l.Id, l => l.SystemQty);
        await stock.PrepareAsync(c.Lines.Select(l => (l.ItemId, c.WarehouseId)), ct); // from here on the quantities cannot change any more
        await RefreshAsync(c, ct);
        if (c.Lines.Find(l => before[l.Id] != l.SystemQty) is { } moved) throw new ConflictException($"Line {moved.LineNo}: the stock moved after the count. Count it again.");
        var total = 0m;
        foreach (var l in c.Lines.Where(l => l.Difference != 0))
        {
            var r = new StockRequest("stock-counts", c.Id, c.DocNo, c.Date, l.ItemId, c.WarehouseId, Math.Abs(l.Difference), l.BatchNo, l.Serials);
            if (l.Difference < 0) { total -= await stock.IssueAsync(r, ct); continue; }
            var warehouse = c.WarehouseId;
            var b = await db.Set<StockBalance>().AsNoTracking().FirstOrDefaultAsync(x => x.ItemId == l.ItemId && x.WarehouseId == warehouse, ct);
            var unit = b is { Qty: > 0 } ? b.Value / b.Qty : await db.Set<Item>().Where(i => i.Id == l.ItemId).Select(i => i.PurchasePrice).FirstAsync(ct);
            var value = Money.Round(unit * l.Difference, 0);
            await stock.ReceiveAsync(r, value, ct);
            total += value;
        }
        c.DifferenceValue = total;
        await ledger.PostAsync(new("stock-counts", c.Id, c.DocNo, c.Date, $"Stock count {c.DocNo}", [new(AccountKeys.Inventory, total), new(AccountKeys.StockAdjustment, -total)]), ct);
    }

    protected override async Task CancelAsync(StockCount c, CancellationToken ct)
    {
        var today = db.Today;
        await stock.ReverseAsync("stock-counts", c.Id, today, ct);
        await ledger.ReverseAsync("stock-counts", c.Id, today, ct);
    }
}

public sealed class ItemUnitRule(ErpDbContext db) : IRecordRule
{
    public async Task CheckAsync(AuditableEntity record, CancellationToken ct)
    {
        var u = (ItemUnit)record;
        if (u.Factor <= 0) throw new ValidationException("A unit holds more than zero base units.");
        u.Unit = u.Unit.Trim().ToUpperInvariant();
        var (id, item, unit) = (u.Id, u.ItemId, u.Unit);
        if (await db.Set<Item>().Where(i => i.Id == item).Select(i => i.Uom).FirstOrDefaultAsync(ct) is not { } base1) throw new ValidationException("The item was not found.");
        if (base1.Equals(unit, StringComparison.OrdinalIgnoreCase) || await db.Set<ItemUnit>().AnyAsync(x => x.Id != id && x.ItemId == item && x.Unit == unit, ct)) throw new ValidationException($"The item already has the unit {unit}.");
        if (u.Version > 0 && db.Entry(u).Property(x => x.Factor).OriginalValue != u.Factor) throw new BusinessRuleException("The size of a unit cannot change once it exists. Make a new unit.");
    }
}

public sealed class ItemRule(ErpDbContext db) : IRecordRule
{
    public async Task CheckAsync(AuditableEntity record, CancellationToken ct)
    {
        var i = (Item)record;
        if (i.SalesPrice < 0 || i.PurchasePrice < 0 || i.ReorderPoint < 0 || i.ReorderQty < 0 || i.LeadTimeDays < 0) throw new ValidationException("Prices and quantities cannot be negative.");
        if (i.TrackSerial && i.Type != ItemType.Stock) throw new ValidationException("Only stock items can have serial numbers.");
        if (i.TemplateId == i.Id) throw new ValidationException("An item cannot be a variant of itself.");
        if (i.Type != ItemType.Bundle) i.Lines.Clear();
        else
        {
            if (i.Lines.Count == 0 || i.Lines.Exists(l => l.Qty <= 0)) throw new ValidationException("A bundle needs parts with a quantity above zero.");
            var parts = i.Lines.Select(l => l.PartId).ToArray();
            if (parts.Contains(i.Id) || await db.Set<Item>().AnyAsync(x => parts.Contains(x.Id) && (x.Type == ItemType.Bundle || x.TrackSerial || x.TrackBatch), ct)) throw new ValidationException("Parts of a bundle cannot be bundles or have serial numbers or batches.");
        }
        if (i.Version == 0) return;
        var entry = db.Entry(i);
        if (!Equals(entry.Property(x => x.TrackSerial).OriginalValue, i.TrackSerial) || !Equals(entry.Property(x => x.Costing).OriginalValue, i.Costing) || !Equals(entry.Property(x => x.Type).OriginalValue, i.Type))
        {
            var id = i.Id;
            if (await db.Set<StockMove>().IgnoreQueryFilters([ErpDbContext.CompanyFilter]).AnyAsync(m => m.ItemId == id, ct)) throw new BusinessRuleException($"{i.Code} already has stock movements, so its type, costing method and serial numbers cannot change.");
        }
    }
}

public sealed class InventoryQueries(ErpDbContext db, ErpContext ctx) : IItemCatalog, IStockQueries
{
    private static ItemInfo Info(Item i) => new(i.Id, i.Code, i.Name, i.Type == ItemType.Stock, i.SalesPrice, i.PurchasePrice, i.TaxCode, i.Uom, i.IsManufactured, i.ReorderPoint, i.ReorderQty, i.LeadTimeDays, i.Barcode, i.Category, i.Type == ItemType.Bundle ? [.. i.Lines.Select(l => new ItemPart(l.PartId, l.Qty))] : null, WarrantyMonths: i.WarrantyMonths);

    public async Task<IReadOnlyDictionary<Guid, ItemInfo>> GetAsync(IEnumerable<Guid> ids, CancellationToken ct = default)
    {
        var wanted = ids.Distinct().ToArray();
        var units = (await db.Set<ItemUnit>().AsNoTracking().Where(u => u.Active && wanted.Contains(u.ItemId)).ToListAsync(ct)).GroupBy(u => u.ItemId).ToDictionary(g => g.Key, g => (IReadOnlyDictionary<string, decimal>)g.ToDictionary(u => u.Unit, u => u.Factor));
        return (await db.Set<Item>().AsNoTracking().Where(i => wanted.Contains(i.Id)).ToListAsync(ct)).ToDictionary(i => i.Id, i => Info(i) with { Units = units.GetValueOrDefault(i.Id) });
    }

    public async Task<IReadOnlyList<ItemInfo>> SearchAsync(string? text, int take, CancellationToken ct = default)
    {
        var q = db.Set<Item>().AsNoTracking().Where(i => i.Active);
        if (!string.IsNullOrWhiteSpace(text)) { var t = text.Trim().ToLowerInvariant(); q = q.Where(i => i.Code.ToLower().Contains(t) || i.Name.ToLower().Contains(t) || i.Barcode == text); }
        return [.. (await q.OrderBy(i => i.Name).Take(take).ToListAsync(ct)).Select(Info)];
    }

    public async Task<IReadOnlyList<StockLevel>> LevelsAsync(Guid? warehouseId = null, CancellationToken ct = default) =>
        await (from b in db.Set<StockBalance>().AsNoTracking()
               join i in db.Set<Item>() on b.ItemId equals i.Id
               join w in db.Set<Warehouse>() on b.WarehouseId equals w.Id
               where warehouseId == null || b.WarehouseId == warehouseId
               orderby i.Code
               select new StockLevel(i.Id, i.Code, i.Name, w.Id, w.Name, b.Qty, b.Value, i.ReorderPoint)).ToListAsync(ct);

    public async Task<IReadOnlyList<(DateOnly Month, decimal Qty)>> MonthlyUsageAsync(Guid itemId, int months, CancellationToken ct = default)
    {
        var today = db.Today;
        var from = new DateOnly(today.Year, today.Month, 1).AddMonths(-months);
        var data = await db.Set<StockMove>().AsNoTracking().Where(m => m.ItemId == itemId && m.Date >= from && (m.SourceType == "deliveries" || m.SourceType == "work-orders") && (m.Qty < 0 || m.ReversalOfId != null))
            .Select(m => new { m.Date, m.Qty }).ToListAsync(ct);
        return [.. Enumerable.Range(0, months).Select(n => from.AddMonths(n)).Select(m => (m, -data.Where(d => d.Date.Year == m.Year && d.Date.Month == m.Month).Sum(d => d.Qty)))];
    }

    private static TableColumn T(string l) => new(l, l);
    private static TableColumn N(string l) => new(l, l, true);

    public async Task<TableModel> ValuationAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        // Built from the ledger, so it is correct for any past date.
        var moves = await db.Set<StockMove>().AsNoTracking().Where(m => m.Date <= to).GroupBy(m => new { m.ItemId, m.WarehouseId }).Select(g => new { g.Key.ItemId, g.Key.WarehouseId, Qty = g.Sum(x => x.Qty), Value = g.Sum(x => x.Value) }).ToListAsync(ct);
        var items = await db.Set<Item>().AsNoTracking().ToDictionaryAsync(i => i.Id, ct);
        var warehouses = await db.Set<Warehouse>().AsNoTracking().ToDictionaryAsync(w => w.Id, w => w.Name, ct);
        var rows = moves.Where(m => m.Qty != 0 || m.Value != 0).OrderBy(m => items[m.ItemId].Code).Select(m => new object?[] { items[m.ItemId].Code, items[m.ItemId].Name, warehouses.GetValueOrDefault(m.WarehouseId), m.Qty, m.Qty == 0 ? 0m : Money.Round(m.Value / m.Qty), m.Value }).ToList();
        rows.Add(["", "Total", "", null, null, moves.Sum(m => m.Value)]);
        return new("", [T("Code"), T("Item"), T("Warehouse"), N("Qty"), N("Unit cost"), N("Value")], rows);
    }

    public async Task<TableModel> StockCardAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var items = await db.Set<Item>().AsNoTracking().ToDictionaryAsync(i => i.Id, i => i.Code + " " + i.Name, ct);
        var warehouses = await db.Set<Warehouse>().AsNoTracking().ToDictionaryAsync(w => w.Id, w => w.Name, ct);
        var moves = await db.Set<StockMove>().AsNoTracking().Where(m => m.Date >= from && m.Date <= to).OrderBy(m => m.Id).Take(20_000).ToListAsync(ct);
        return new("", [T("Date"), T("Item"), T("Warehouse"), T("Batch"), T("Serial numbers"), T("Source"), N("In"), N("Out"), N("Value")],
            [.. moves.OrderBy(m => items[m.ItemId]).ThenBy(m => m.Date).Select(m => new object?[] { m.Date, items[m.ItemId], warehouses.GetValueOrDefault(m.WarehouseId), m.BatchNo, m.Serials?.Replace("\n", ", "), m.SourceNo, Math.Max(m.Qty, 0), Math.Max(-m.Qty, 0), m.Value })]);
    }

    /// <summary>Stock on hand, what orders set aside, and what is free to promise.</summary>
    public async Task<TableModel> AvailableAsync(CancellationToken ct)
    {
        var levels = await LevelsAsync(null, ct);
        var reserved = (await db.Set<StockReservation>().AsNoTracking().GroupBy(r => new { r.ItemId, r.WarehouseId }).Select(g => new { g.Key.ItemId, g.Key.WarehouseId, Qty = g.Sum(x => x.Qty) }).ToListAsync(ct)).ToDictionary(x => (x.ItemId, x.WarehouseId), x => x.Qty);
        return new("", [new("Code", "Code"), new("Item", "Item"), new("Warehouse", "Warehouse"), new("On hand", "On hand", true), new("Reserved", "Reserved", true), new("Free", "Free", true)],
            [.. levels.Where(l => l.Qty != 0 || reserved.ContainsKey((l.ItemId, l.WarehouseId))).Select(l => { var r = reserved.GetValueOrDefault((l.ItemId, l.WarehouseId)); return new object?[] { l.Code, l.Name, l.Warehouse, l.Qty, r, l.Qty - r }; })]);
    }

    public async Task<IReadOnlyList<BinPlace>> BinsAsync(CancellationToken ct = default) =>
        [.. (await db.Set<Bin>().AsNoTracking().Where(b => b.Active && b.ItemId != null).OrderBy(b => b.X).ThenBy(b => b.Z).ThenBy(b => b.Y).ToListAsync(ct))
            .Select((b, i) => new BinPlace(b.ItemId!.Value, b.WarehouseId, b.Code, i)).DistinctBy(b => (b.ItemId, b.WarehouseId))];

    public async Task<TableModel> ReorderAsync(CancellationToken ct)
    {
        var rows = (await LevelsAsync(null, ct)).GroupBy(l => (l.ItemId, l.Code, l.Name, l.ReorderPoint)).Select(g => (g.Key, Qty: g.Sum(x => x.Qty))).Where(x => x.Key.ReorderPoint > 0 && x.Qty <= x.Key.ReorderPoint).ToList();
        return new("", [T("Code"), T("Item"), N("Qty"), N("Reorder point")], [.. rows.OrderBy(x => x.Qty / x.Key.ReorderPoint).Select(x => new object?[] { x.Key.Code, x.Key.Name, x.Qty, x.Key.ReorderPoint })]);
    }

    public async Task<DashboardModel> DashboardAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        ctx.Require("inventory.reports.read");
        var levels = await LevelsAsync(null, ct);
        var low = await ReorderAsync(ct);
        var top = levels.GroupBy(l => l.Name).Select(g => (g.Key, Value: g.Sum(x => x.Value))).OrderByDescending(x => x.Value).Take(8).ToArray();
        var perWarehouse = levels.GroupBy(l => l.Warehouse).Select(g => (g.Key, Value: g.Sum(x => x.Value))).OrderByDescending(x => x.Value).ToArray();
        var moves = await db.Set<StockMove>().AsNoTracking().Where(m => m.Date >= from && m.Date <= to && m.SourceType != "stock-transfers").GroupBy(m => new { m.Date.Year, m.Date.Month, In = m.Qty > 0 }).Select(g => new { g.Key.Year, g.Key.Month, g.Key.In, Value = g.Sum(x => x.Value) }).ToListAsync(ct);
        var months = new List<DateOnly>();
        for (var m = new DateOnly(from.Year, from.Month, 1); m <= to; m = m.AddMonths(1)) months.Add(m);
        decimal[] Series(bool incoming) => [.. months.Select(m => Math.Abs(moves.Where(x => x.Year == m.Year && x.Month == m.Month && x.In == incoming).Sum(x => x.Value)))];
        return new DashboardModel("Inventory", from, to,
            [new("Stock value", levels.Sum(l => l.Value), Href: "/reports/stock-valuation"), new("Items in stock", levels.Where(l => l.Qty > 0).Select(l => l.ItemId).Distinct().Count()), new("Items to reorder", low.Rows.Count, Href: "/reports/reorder")],
            [new("Stock in and out per month", ChartKind.Column, [.. months.Select(m => m.ToString("MMM yy"))], [new("In", Series(true)), new("Out", Series(false))], "/reports/stock-card"),
             new("Highest stock value", ChartKind.Bar, [.. top.Select(x => x.Key)], [new("Value", [.. top.Select(x => x.Value)])], "/reports/stock-valuation"),
             new("Value by warehouse", ChartKind.Pie, [.. perWarehouse.Select(x => x.Key)], [new("Value", [.. perWarehouse.Select(x => x.Value)])])],
            [low with { Title = "Items to reorder" }]);
    }
}
