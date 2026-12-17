using BagusErp.Abstractions;
using BagusErp.Inventory.Contracts;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Platform;
using BagusErp.Sales.Contracts;
using BagusErp.Sales.Domain;
using Microsoft.EntityFrameworkCore;

namespace BagusErp.Sales.Application;

public sealed class SalesQueries(ErpDbContext db, ErpContext ctx, IItemCatalog items, IStockQueries stock) : ISalesQueries
{
    public async Task<IReadOnlyList<OpenDemand>> OpenDemandAsync(CancellationToken ct = default)
    {
        var rows = await db.Set<SalesOrder>().AsNoTracking().Where(o => o.Status == DocumentStatus.Posted)
            .SelectMany(o => o.Lines.Where(l => l.ItemId != null && l.FulfilledQty < l.Qty), (o, l) => new { l.ItemId, l.Qty, l.FulfilledQty, o.DueDate, o.Date, o.DocNo }).ToListAsync(ct);
        return [.. rows.Select(r => new OpenDemand(r.ItemId!.Value, r.Qty - r.FulfilledQty, r.DueDate ?? r.Date, r.DocNo))];
    }

    public async Task<SalesSummary> SummaryAsync(DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        var posted = db.Set<SalesInvoice>().AsNoTracking().Where(i => i.Status == DocumentStatus.Posted && i.Date >= from && i.Date <= to);
        var credits = db.Set<CreditNote>().AsNoTracking().Where(i => i.Status == DocumentStatus.Posted && i.Date >= from && i.Date <= to);
        var heads = await posted.Select(i => new { i.PartnerId, i.Date, i.Subtotal, i.ExchangeRate }).ToListAsync(ct);
        var invoices = heads.Count;
        var lines = await posted.SelectMany(i => i.Lines.Where(l => l.ItemId != null), (i, l) => new { l.ItemId, l.LineTotal, i.ExchangeRate }).ToListAsync(ct);
        // Net sales: a credit note counts as negative sales in its own period.
        heads.AddRange((await credits.Select(i => new { i.PartnerId, i.Date, i.Subtotal, i.ExchangeRate }).ToListAsync(ct)).Select(i => i with { Subtotal = -i.Subtotal }));
        lines.AddRange((await credits.SelectMany(i => i.Lines.Where(l => l.ItemId != null), (i, l) => new { l.ItemId, l.LineTotal, i.ExchangeRate }).ToListAsync(ct)).Select(i => i with { LineTotal = -i.LineTotal }));
        var ids = heads.Select(h => h.PartnerId).Distinct().ToArray();
        var names = await db.Set<Partner>().AsNoTracking().Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Name, ct);
        var topItems = lines.GroupBy(l => l.ItemId!.Value).Select(g => (g.Key, Total: g.Sum(x => x.LineTotal * x.ExchangeRate))).OrderByDescending(x => x.Total).Take(8).ToArray();
        var info = await items.GetAsync(topItems.Select(x => x.Key), ct);
        var months = new List<(DateOnly, decimal)>();
        for (var m = new DateOnly(from.Year, from.Month, 1); m <= to; m = m.AddMonths(1)) months.Add((m, heads.Where(h => h.Date.Year == m.Year && h.Date.Month == m.Month).Sum(h => h.Subtotal * h.ExchangeRate)));
        return new SalesSummary(heads.Sum(h => h.Subtotal * h.ExchangeRate), invoices, months,
            [.. heads.GroupBy(h => h.PartnerId).Select(g => (names.GetValueOrDefault(g.Key, "?"), g.Sum(x => x.Subtotal * x.ExchangeRate))).OrderByDescending(x => x.Item2).Take(8)],
            [.. topItems.Select(x => (info.TryGetValue(x.Key, out var i) ? i.Name : "?", x.Total))]);
    }

    public async Task<IReadOnlyList<TaxInvoice>> TaxInvoicesAsync(DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        ctx.Require("sales.sales-invoices.read");
        var docs = await db.Set<SalesInvoice>().AsNoTracking().Where(i => i.Status == DocumentStatus.Posted && i.Date >= from && i.Date <= to && i.TaxTotal > 0).OrderBy(i => i.DocNo).ToListAsync(ct);
        var info = await items.GetAsync(docs.SelectMany(d => d.Lines).Where(l => l.ItemId is not null).Select(l => l.ItemId!.Value), ct);
        return [.. docs.Select(d => new TaxInvoice(d.DocNo, d.Date, d.PartnerId, d.Lines.FirstOrDefault(l => l.TaxAmount > 0)?.TaxCode, [.. d.Lines.OrderBy(l => l.LineNo).Where(l => l.TaxCode is not null).Select(l =>
        {
            var i = l.ItemId is { } id ? info.GetValueOrDefault(id) : null;
            decimal R(decimal v) => Money.Round(v * d.ExchangeRate);
            return new TaxInvoiceLine(i?.Code ?? "", l.Description ?? "", i?.Uom ?? "", i?.IsStock ?? false, l.Qty, R(l.UnitPrice), R(l.Qty * l.UnitPrice - l.LineTotal), R(l.LineTotal), R(l.TaxBase), R(l.TaxAmount - l.LuxuryTax), R(l.LuxuryTax));
        })]))];
    }

    private static TableColumn T(string l) => new(l, l);
    private static TableColumn N(string l) => new(l, l, true);

    /// <summary>What to take from the shelves for deliveries that are not posted yet, in the order of a walk past the bins.</summary>
    public async Task<TableModel> PickListAsync(CancellationToken ct)
    {
        var open = await db.Set<Delivery>().AsNoTracking().Where(d => d.Status != DocumentStatus.Posted && d.Status != DocumentStatus.Cancelled && d.WarehouseId != null).ToListAsync(ct);
        var lines = open.SelectMany(d => d.Lines.Where(l => l.ItemId != null).Select(l => (d.DocNo, Warehouse: d.WarehouseId!.Value, Item: l.ItemId!.Value, l.StockQty, l.BatchNo, l.Serials))).ToList();
        var info = await items.GetAsync(lines.Select(l => l.Item), ct);
        var bins = (await stock.BinsAsync(ct)).ToDictionary(b => (b.ItemId, b.WarehouseId));
        return new("", [T("Bin"), T("Code"), T("Item"), N("Qty"), T("Unit"), T("Delivery"), T("Batch")],
            [.. lines.Where(l => info[l.Item].IsStock).OrderBy(l => bins.TryGetValue((l.Item, l.Warehouse), out var b) ? b.Walk : int.MaxValue).ThenBy(l => info[l.Item].Code)
                .Select(l => new object?[] { bins.TryGetValue((l.Item, l.Warehouse), out var b) ? b.Bin : null, info[l.Item].Code, info[l.Item].Name, l.StockQty, info[l.Item].Uom, l.DocNo, l.BatchNo })]);
    }

    public async Task<TableModel> OpenOrdersAsync(CancellationToken ct)
    {
        var orders = await db.Set<SalesOrder>().AsNoTracking().Where(o => o.Status == DocumentStatus.Posted && o.Lines.Any(l => l.FulfilledQty < l.Qty)).OrderBy(o => o.DueDate).ToListAsync(ct);
        var ids = orders.Select(o => o.PartnerId).Distinct().ToArray();
        var names = await db.Set<Partner>().AsNoTracking().Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Name, ct);
        return new("", [T("Number"), T("Date"), T("Due date"), T("Customer"), N("Total"), N("Delivered %")],
            [.. orders.Select(o => new object?[] { o.DocNo, o.Date, o.DueDate, names.GetValueOrDefault(o.PartnerId), o.Total, Money.Round(100 * o.Lines.Sum(l => l.FulfilledQty) / o.Lines.Sum(l => l.Qty), 1) })]);
    }

    public async Task<DashboardModel> DashboardAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        ctx.Require("sales.reports.read");
        var s = await SummaryAsync(from, to, ct);
        var open = await OpenOrdersAsync(ct);
        return new DashboardModel("Sales", from, to,
            [new("Net sales", s.Total, Href: "/d/sales-invoices"), new("Invoices", s.Invoices, Href: "/d/sales-invoices"), new("Average invoice", s.Invoices == 0 ? 0 : Money.Round(s.Total / s.Invoices, 0)), new("Orders to deliver", open.Rows.Count, Href: "/reports/open-orders")],
            [new("Net sales per month", ChartKind.Area, [.. s.Monthly.Select(m => m.Month.ToString("MMM yy"))], [new("Net sales", [.. s.Monthly.Select(m => m.Total)])], "/d/sales-invoices"),
             new("Top customers", ChartKind.Bar, [.. s.TopCustomers.Select(x => x.Name)], [new("Net sales", [.. s.TopCustomers.Select(x => x.Total)])]),
             new("Top items", ChartKind.Bar, [.. s.TopItems.Select(x => x.Name)], [new("Net sales", [.. s.TopItems.Select(x => x.Total)])])],
            [open with { Title = "Orders to deliver", Rows = [.. open.Rows.Take(10)] }]);
    }
}
