using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using BagusErp.Inventory.Contracts;
using BagusErp.Abstractions;
using BagusErp.Kernel;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Platform;
using BagusErp.Kernel.Reporting;
using BagusErp.Purchasing.Application;
using BagusErp.Purchasing.Contracts;
using BagusErp.Purchasing.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace BagusErp.Purchasing;

public sealed class PurchasingQueries(ErpDbContext db, ErpContext ctx, IStockQueries stockQueries, IItemCatalog catalog) : IPurchasingQueries
{
    public async Task<IReadOnlyList<OpenSupply>> OpenSupplyAsync(CancellationToken ct = default)
    {
        var rows = await db.Set<PurchaseOrder>().AsNoTracking().Where(o => o.Status == DocumentStatus.Posted)
            .SelectMany(o => o.Lines.Where(l => l.ItemId != null && l.FulfilledQty < l.Qty), (o, l) => new { l.ItemId, l.Qty, l.FulfilledQty, o.DueDate, o.Date, o.DocNo }).ToListAsync(ct);
        return [.. rows.Select(r => new OpenSupply(r.ItemId!.Value, r.Qty - r.FulfilledQty, r.DueDate ?? r.Date, r.DocNo))];
    }

    /// <summary>On-time delivery and received value per vendor.</summary>
    public async Task<TableModel> VendorsAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var receipts = await db.Set<GoodsReceipt>().AsNoTracking().Where(r => r.Status == DocumentStatus.Posted && r.Date >= from && r.Date <= to).Select(r => new { r.PartnerId, r.Date, r.Subtotal, r.ExchangeRate, r.SourceId }).ToListAsync(ct);
        var orderIds = receipts.Select(r => r.SourceId).OfType<Guid>().Distinct().ToArray();
        var due = await db.Set<PurchaseOrder>().AsNoTracking().Where(o => orderIds.Contains(o.Id)).ToDictionaryAsync(o => o.Id, o => o.DueDate, ct);
        var names = await db.Set<Partner>().AsNoTracking().Where(p => p.IsVendor).ToDictionaryAsync(p => p.Id, p => p.Name, ct);
        // Returned value against received value, and what invoices charged above or below the order.
        var returned = (await db.Set<PurchaseReturn>().AsNoTracking().Where(r => r.Status == DocumentStatus.Posted && r.Date >= from && r.Date <= to).Select(r => new { r.PartnerId, Value = r.Subtotal * r.ExchangeRate }).ToListAsync(ct))
            .GroupBy(r => r.PartnerId).ToDictionary(g => g.Key, g => g.Sum(x => x.Value));
        var invoices = await db.Set<PurchaseInvoice>().AsNoTracking().Where(i => i.Status == DocumentStatus.Posted && i.Date >= from && i.Date <= to).ToListAsync(ct);
        var orderLines = (await db.Set<PurchaseOrder>().AsNoTracking().Where(o => o.Status == DocumentStatus.Posted).SelectMany(o => o.Lines).Select(l => new { l.Id, l.UnitPrice }).ToListAsync(ct)).ToDictionary(l => l.Id, l => l.UnitPrice);
        var receiptLines = (await db.Set<GoodsReceipt>().AsNoTracking().Where(r => r.Status == DocumentStatus.Posted).SelectMany(r => r.Lines).Select(l => new { l.Id, l.SourceLineId }).ToListAsync(ct)).ToDictionary(l => l.Id, l => l.SourceLineId);
        decimal? Variance(Guid vendor)
        {
            var pairs = invoices.Where(i => i.PartnerId == vendor).SelectMany(i => i.Lines).Where(l => l.SourceLineId is { } r && receiptLines.GetValueOrDefault(r) is { } o && orderLines.ContainsKey(o))
                .Select(l => (Paid: l.UnitPrice * l.Qty, Agreed: orderLines[receiptLines[l.SourceLineId!.Value]!.Value] * l.Qty)).ToList();
            var agreed = pairs.Sum(p => p.Agreed);
            return agreed == 0 ? null : Money.Round(100m * (pairs.Sum(p => p.Paid) - agreed) / agreed, 1);
        }
        var rows = receipts.GroupBy(r => r.PartnerId).Select(g =>
        {
            var dated = g.Where(r => r.SourceId is { } id && due.GetValueOrDefault(id) is not null).ToArray();
            var value = g.Sum(r => r.Subtotal * r.ExchangeRate);
            return new object?[] { names.GetValueOrDefault(g.Key, "?"), g.Count(), value, dated.Length == 0 ? null : Money.Round(100m * dated.Count(r => r.Date <= due[r.SourceId!.Value]) / dated.Length, 1),
                value == 0 ? null : Money.Round(100m * returned.GetValueOrDefault(g.Key) / value, 1), Variance(g.Key) };
        }).OrderByDescending(r => (decimal)r[2]!).ToList();
        return new("", [new("Vendor", "Vendor"), new("Receipts", "Receipts", true), new("Value", "Value", true), new("OnTime", "On time %", true), new("Returned", "Returned %", true), new("Price", "Price above order %", true)], rows);
    }

    /// <summary>Where to put away what was received in the period, in the order of a walk past the bins.</summary>
    public async Task<TableModel> PutAwayAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var receipts = await db.Set<GoodsReceipt>().AsNoTracking().Where(r => r.Status == DocumentStatus.Posted && r.Date >= from && r.Date <= to && r.WarehouseId != null).ToListAsync(ct);
        var lines = receipts.SelectMany(r => r.Lines.Where(l => l.ItemId != null).Select(l => (r.DocNo, Warehouse: r.WarehouseId!.Value, Item: l.ItemId!.Value, l.StockQty, l.BatchNo))).ToList();
        var info = await catalog.GetAsync(lines.Select(l => l.Item), ct);
        var bins = (await stockQueries.BinsAsync(ct)).ToDictionary(b => (b.ItemId, b.WarehouseId));
        return new("", [new("Bin", "Bin"), new("Code", "Code"), new("Item", "Item"), new("Qty", "Qty", true), new("Unit", "Unit"), new("Receipt", "Receipt"), new("Batch", "Batch")],
            [.. lines.Where(l => info[l.Item].IsStock).OrderBy(l => bins.TryGetValue((l.Item, l.Warehouse), out var b) ? b.Walk : int.MaxValue).ThenBy(l => info[l.Item].Code)
                .Select(l => new object?[] { bins.TryGetValue((l.Item, l.Warehouse), out var b) ? b.Bin : null, info[l.Item].Code, info[l.Item].Name, l.StockQty, info[l.Item].Uom, l.DocNo, l.BatchNo })]);
    }

    /// <summary>The quotations that started from the same requisition, side by side per item; the lowest price is marked.</summary>
    public async Task<TableModel> QuotationsAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var rfqs = await db.Set<Rfq>().AsNoTracking().Where(r => r.Status != DocumentStatus.Cancelled && r.Date >= from && r.Date <= to).ToListAsync(ct);
        var sources = rfqs.Select(r => r.SourceId ?? r.Id).Distinct().ToArray();
        var requisitions = await db.Set<PurchaseRequisition>().AsNoTracking().Where(p => sources.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.DocNo, ct);
        var names = await db.Set<Partner>().AsNoTracking().ToDictionaryAsync(p => p.Id, p => p.Name, ct);
        var lines = rfqs.SelectMany(r => r.Lines.Select(l => (Group: r.SourceId ?? r.Id, r.DocNo, r.PartnerId, Item: l.ItemId?.ToString() ?? l.Description ?? "", l.Description, Price: l.UnitPrice * r.ExchangeRate * (1 - l.DiscountPct / 100) / l.UnitFactor, l.Qty))).ToList();
        var rows = new List<object?[]>();
        foreach (var g in lines.GroupBy(l => (l.Group, l.Item)).OrderBy(g => requisitions.GetValueOrDefault(g.Key.Group)).ThenBy(g => g.First().Description))
        {
            var best = g.Min(l => l.Price);
            foreach (var l in g.OrderBy(l => l.Price)) rows.Add([requisitions.GetValueOrDefault(g.Key.Group, l.DocNo), l.Description, names.GetValueOrDefault(l.PartnerId), l.DocNo, l.Qty, Money.Round(l.Price, 2), l.Price == best ? "✓" : ""]);
        }
        return new("", [new("Requisition", "Requisition"), new("Item", "Item"), new("Vendor", "Vendor"), new("Quotation", "Quotation"), new("Qty", "Qty", true), new("Unit price", "Unit price", true), new("Lowest", "Lowest")], rows);
    }

    public async Task<DashboardModel> DashboardAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        ctx.Require("purchasing.reports.read");
        var orders = await db.Set<PurchaseOrder>().AsNoTracking().Where(o => o.Status == DocumentStatus.Posted && o.Date >= from && o.Date <= to).Select(o => new { o.Date, o.Subtotal, o.ExchangeRate }).ToListAsync(ct);
        var vendors = await VendorsAsync(from, to, ct);
        var open = await OpenSupplyAsync(ct);
        var months = new List<DateOnly>();
        for (var m = new DateOnly(from.Year, from.Month, 1); m <= to; m = m.AddMonths(1)) months.Add(m);
        return new DashboardModel("Purchasing", from, to,
            [new("Ordered", orders.Sum(o => o.Subtotal * o.ExchangeRate), Href: "/d/purchase-orders"), new("Purchase orders", orders.Count, Href: "/d/purchase-orders"), new("Orders to receive", open.Select(o => o.DocNo).Distinct().Count())],
            [new("Ordered per month", ChartKind.Column, [.. months.Select(m => m.ToString("MMM yy"))], [new("Ordered", [.. months.Select(m => orders.Where(o => o.Date.Year == m.Year && o.Date.Month == m.Month).Sum(o => o.Subtotal * o.ExchangeRate))])], "/d/purchase-orders"),
             new("Received by vendor", ChartKind.Bar, [.. vendors.Rows.Take(8).Select(r => (string)r[0]!)], [new("Value", [.. vendors.Rows.Take(8).Select(r => (decimal)r[2]!)])], "/reports/vendor-evaluation")],
            [vendors with { Title = "Vendor evaluation" }]);
    }
}

public sealed class PurchasingModule : IErpModule
{
    public void MapEndpoints(IEndpointRouteBuilder r)
    {
        var g = r.MapGroup("/purchasing").WithTags("Purchasing");
        g.MapPost("/drop-ship", async (DropShipService s, Guid salesOrderId, Guid vendorId, CancellationToken ct) => new { PurchaseOrder = await s.OrderAsync(salesOrderId, vendorId, ct) }).WithSummary("Order goods of a sales order that the supplier delivers to the customer");
        g.MapPost("/purchase-orders/{id:guid}/shipped", async (DropShipService s, Guid id, CancellationToken ct) => new { Delivery = await s.ShippedAsync(id, ct) }).WithSummary("Record that the supplier delivered a drop shipment");
    }

    public ModuleManifest Manifest { get; } = new("purchasing", "Purchasing", "0.7.0", "finance", "inventory") { Icon = "ShoppingBag", Order = 30 };

    private static DocumentConversion FromRequisition<T>(string to, string label) where T : TradeDocument, new() => new("purchase-requisitions", to, label, (_, doc, _) =>
    {
        var r = (PurchaseRequisition)doc;
        var lines = r.Lines.Where(l => l.OrderedQty < l.Qty).OrderBy(l => l.LineNo).Select(l => new TradeLine { ItemId = l.ItemId, Qty = l.Qty - l.OrderedQty, SourceLineId = l.Id }).ToList();
        if (lines.Count == 0) throw new BusinessRuleException($"{r.DocNo} has nothing left to process.");
        return Task.FromResult<Document>(new T { Reference = r.DocNo, DueDate = r.NeededBy, BranchId = r.BranchId, Lines = lines });
    });

    public void ConfigureServices(IServiceCollection s, IConfiguration config)
    {
        s.AddDocumentHandler<PurchaseRequisition, RequisitionHandler>().AddDocumentHandler<Rfq, RfqHandler>().AddDocumentHandler<PurchaseOrder, PurchaseOrderHandler>()
            .AddDocumentHandler<GoodsReceipt, GoodsReceiptHandler>().AddDocumentHandler<PurchaseInvoice, PurchaseInvoiceHandler>()
            .AddDocumentHandler<PurchaseReturn, PurchaseReturnHandler>().AddDocumentHandler<DebitNote, DebitNoteHandler>().AddDocumentHandler<LandedCost, LandedCostHandler>();
        s.AddSingleton(FromRequisition<Rfq>("rfqs", "Create request for quotation")).AddSingleton(FromRequisition<PurchaseOrder>("purchase-orders", "Create purchase order"));
        s.AddConversion<Rfq, PurchaseOrder>("rfqs", "purchase-orders", "Create purchase order", l => l.Qty);
        s.AddConversion<PurchaseOrder, GoodsReceipt>("purchase-orders", "goods-receipts", "Receive goods", l => l.Qty - l.FulfilledQty);
        s.AddConversion<PurchaseOrder, PurchaseInvoice>("purchase-orders", "purchase-invoices", "Invoice the drop shipment", l => l.FulfilledQty - l.InvoicedQty);
        s.AddScoped<DropShipService>();
        s.AddConversion<GoodsReceipt, PurchaseInvoice>("goods-receipts", "purchase-invoices", "Create invoice", l => l.Qty - l.ReturnedQty - l.InvoicedQty);
        s.AddConversion<GoodsReceipt, PurchaseReturn>("goods-receipts", "purchase-returns", "Return goods", l => l.Qty - l.ReturnedQty, (g, r) => r.ReceiptId = g.Id);
        s.AddConversion<PurchaseInvoice, DebitNote>("purchase-invoices", "debit-notes", "Create debit note", l => l.Qty - l.ReturnedQty, (i, d) => d.InvoiceId = i.Id);
        s.AddSingleton(new DocumentConversion("goods-receipts", "landed-costs", "Add landed cost", (_, doc, _) => Task.FromResult<Document>(new LandedCost { ReceiptId = doc.Id, BranchId = doc.BranchId })));
        s.AddScoped<PurchasingQueries>().AddScoped<IPurchasingQueries>(sp => sp.GetRequiredService<PurchasingQueries>());
        s.AddReport<PurchasingQueries>("put-away", "Put-away list", "purchasing.goods-receipts.read", (r, f, t, c) => r.PutAwayAsync(f, t, c));
        s.AddReport<PurchasingQueries>("quotation-comparison", "Quotation comparison", "purchasing.reports.read", (r, f, t, c) => r.QuotationsAsync(f, t, c));
        s.AddReport<PurchasingQueries>("vendor-evaluation", "Vendor evaluation", "purchasing.reports.read", (r, f, t, c) => r.VendorsAsync(f, t, c));
        s.AddDashboard<PurchasingQueries>("purchasing", "Purchasing", "purchasing.reports.read", 35, (r, f, t, c) => r.DashboardAsync(f, t, c));
    }
}
