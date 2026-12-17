using BagusErp.Abstractions;
using BagusErp.Finance.Contracts;
using BagusErp.Inventory.Contracts;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Documents;
using BagusErp.Kernel.Platform;
using BagusErp.Purchasing.Domain;
using Microsoft.EntityFrameworkCore;

namespace BagusErp.Purchasing.Application;

public sealed class RequisitionHandler : DocumentHandler<PurchaseRequisition>
{
    protected override Task ValidateAsync(PurchaseRequisition doc, CancellationToken ct) => doc.Lines.Count == 0 ? throw new ValidationException("Add at least one line.") : Task.CompletedTask;

    protected override Task CancelAsync(PurchaseRequisition doc, CancellationToken ct) =>
        doc.Lines.Any(l => l.OrderedQty != 0) ? throw new BusinessRuleException($"{doc.DocNo} is already ordered. Cancel the purchase order first.") : Task.CompletedTask;
}

public abstract class PurchaseHandler<T>(ErpDbContext db, IItemCatalog items, ITaxCalculator tax) : DocumentHandler<T> where T : TradeDocument
{
    protected ErpDbContext Db => db;
    protected IItemCatalog Items => items;
    protected DateOnly Today => db.Today;

    protected override async Task BeforeSaveAsync(T doc, CancellationToken ct)
    {
        var found = await items.GetAsync(doc.Lines.Where(l => l.ItemId is not null).Select(l => l.ItemId!.Value), ct);
        foreach (var l in doc.Lines)
        {
            if (l.ItemId is null) { if (string.IsNullOrWhiteSpace(l.Description)) throw new ValidationException($"Line {l.LineNo}: choose an item or enter a description."); continue; }
            if (!found.TryGetValue(l.ItemId.Value, out var item)) throw new ValidationException($"Line {l.LineNo}: the item was not found.");
            if (string.IsNullOrWhiteSpace(l.Description)) l.Description = item.Name;
            l.TaxCode ??= item.TaxCode;
            l.UnitFactor = item.Factor(l.Unit);
            if (l.UnitPrice == 0) l.UnitPrice = Money.Round(item.PurchasePrice * l.UnitFactor / doc.ExchangeRate);
        }
        if (doc is PurchaseInvoice)
        {
            var term = await PaymentTerms.OfAsync(db, doc, ct);
            if (term is not null) doc.DueDate = doc.Date.AddDays(term.Lines.Max(l => l.Days));
            else if (doc.DueDate is null) doc.DueDate = doc.Date.AddDays(await db.Set<Partner>().Where(p => p.Id == doc.PartnerId).Select(p => p.PaymentTermDays).FirstOrDefaultAsync(ct));
        }
        await TradeSupport.CalculateAsync(doc, tax, ct, await TaxDateAsync(doc, ct));
    }

    /// <summary>Date that decides the tax rate.</summary>
    protected virtual Task<DateOnly> TaxDateAsync(T doc, CancellationToken ct) => Task.FromResult(doc.Date);

    protected override async Task ValidateAsync(T doc, CancellationToken ct)
    {
        TradeSupport.RequireLines(doc);
        if (!await db.Set<Partner>().AnyAsync(p => p.Id == doc.PartnerId && p.Active && p.IsVendor, ct)) throw new ValidationException("Choose an active vendor.");
    }
}

public sealed class RfqHandler(ErpDbContext db, IItemCatalog items, ITaxCalculator tax) : PurchaseHandler<Rfq>(db, items, tax);

public sealed class PurchaseOrderHandler(ErpDbContext db, IItemCatalog items, ITaxCalculator tax) : PurchaseHandler<PurchaseOrder>(db, items, tax)
{
    private async Task AdvanceRequisitionAsync(PurchaseOrder doc, int sign, CancellationToken ct)
    {
        if (doc.SourceType != "purchase-requisitions" || await Db.Set<PurchaseRequisition>().FirstOrDefaultAsync(r => r.Id == doc.SourceId, ct) is not { } r) return;
        foreach (var l in doc.Lines)
            if (r.Lines.Find(x => x.Id == l.SourceLineId) is { } source) source.OrderedQty += sign * l.Qty;
    }

    protected override Task PostAsync(PurchaseOrder doc, CancellationToken ct) => AdvanceRequisitionAsync(doc, 1, ct);

    protected override Task CancelAsync(PurchaseOrder doc, CancellationToken ct) =>
        doc.Lines.Any(l => l.FulfilledQty != 0) ? throw new BusinessRuleException($"{doc.DocNo} is partly received. Cancel its receipts first.") : AdvanceRequisitionAsync(doc, -1, ct);
}

public sealed class GoodsReceiptHandler(ErpDbContext db, IItemCatalog items, ITaxCalculator tax, IStockLedger stock, ILedger ledger) : PurchaseHandler<GoodsReceipt>(db, items, tax)
{
    protected override async Task ValidateAsync(GoodsReceipt doc, CancellationToken ct)
    {
        await base.ValidateAsync(doc, ct);
        if (doc.WarehouseId is null) throw new ValidationException("Choose a warehouse.");
    }

    private Task<PurchaseOrder?> OrderAsync(GoodsReceipt doc, CancellationToken ct) => doc.SourceType == "purchase-orders" ? Db.Set<PurchaseOrder>().FirstOrDefaultAsync(o => o.Id == doc.SourceId, ct) : Task.FromResult<PurchaseOrder?>(null);

    protected override async Task PostAsync(GoodsReceipt doc, CancellationToken ct)
    {
        if (await OrderAsync(doc, ct) is { } order)
        {
            if (order.DropShipOrderId is not null) throw new BusinessRuleException($"{order.DocNo} is delivered by the supplier to the customer, not received here.");
            TradeSupport.Advance(order, doc, 1, LineProgress.Fulfilled);
        }
        var found = await Items.GetAsync(doc.Lines.Where(l => l.ItemId is not null).Select(l => l.ItemId!.Value), ct);
        await stock.PrepareAsync(doc.Lines.Where(l => l.ItemId is { } id && found[id].IsStock).Select(l => (l.ItemId!.Value, doc.WarehouseId!.Value)), ct);
        var lines = new List<PostingLine>();
        foreach (var l in doc.Lines)
        {
            var value = Money.Round(l.Cost * doc.ExchangeRate, 0);
            var isStock = l.ItemId is { } id && found[id].IsStock;
            if (isStock) await stock.ReceiveAsync(new("goods-receipts", doc.Id, doc.DocNo, doc.Date, l.ItemId!.Value, doc.WarehouseId!.Value, l.StockQty, l.BatchNo, l.Serials, l.ExpiresOn), value, ct);
            lines.Add(new(isStock ? AccountKeys.Inventory : AccountKeys.Expense, value));
            lines.Add(new(AccountKeys.GoodsReceivedNotInvoiced, -value));
        }
        await ledger.PostAsync(new("goods-receipts", doc.Id, doc.DocNo, doc.Date, $"Goods receipt {doc.DocNo}", lines, doc.CostCenterId), ct);
    }

    protected override async Task CancelAsync(GoodsReceipt doc, CancellationToken ct)
    {
        if (doc.Lines.Any(l => l.InvoicedQty != 0)) throw new BusinessRuleException($"{doc.DocNo} is already invoiced. Cancel the invoice first.");
        if (doc.Lines.Any(l => l.ReturnedQty != 0)) throw new BusinessRuleException($"{doc.DocNo} has returns. Cancel them first.");
        var id = doc.Id;
        if (await Db.Set<LandedCost>().AsNoTracking().FirstOrDefaultAsync(c => c.ReceiptId == id && c.Status == DocumentStatus.Posted, ct) is { } cost) throw new BusinessRuleException($"{doc.DocNo} has landed costs. Cancel {cost.DocNo} first.");
        if (await OrderAsync(doc, ct) is { } order) TradeSupport.Advance(order, doc, -1, LineProgress.Fulfilled);
        await stock.ReverseAsync("goods-receipts", doc.Id, Today, ct);
        await ledger.ReverseAsync("goods-receipts", doc.Id, Today, ct);
    }
}

/// <summary>Three-way match: the invoice may not exceed what was received, nor the agreed price plus a tolerance.</summary>
public sealed class PurchaseInvoiceHandler(ErpDbContext db, IItemCatalog items, ITaxCalculator tax, ILedger ledger, ISubledger subledger, ParameterService parameters) : PurchaseHandler<PurchaseInvoice>(db, items, tax)
{
    private Task<GoodsReceipt?> ReceiptAsync(PurchaseInvoice doc, CancellationToken ct) => doc.SourceType == "goods-receipts" ? Db.Set<GoodsReceipt>().FirstOrDefaultAsync(r => r.Id == doc.SourceId, ct) : Task.FromResult<GoodsReceipt?>(null);
    /// <summary>A drop shipment is invoiced from its purchase order: the goods never came in.</summary>
    private async Task<PurchaseOrder?> DropShipAsync(PurchaseInvoice doc, CancellationToken ct) =>
        doc.SourceType == "purchase-orders" ? await Db.Set<PurchaseOrder>().FirstOrDefaultAsync(o => o.Id == doc.SourceId && o.DropShipOrderId != null, ct) ?? throw new BusinessRuleException("Only drop shipments are invoiced from the order; invoice other goods from their receipt.") : null;

    protected override async Task ValidateAsync(PurchaseInvoice doc, CancellationToken ct)
    {
        await base.ValidateAsync(doc, ct);
        var receipt = await ReceiptAsync(doc, ct);
        var dropShip = await DropShipAsync(doc, ct);
        var found = await Items.GetAsync(doc.Lines.Where(l => l.ItemId is not null).Select(l => l.ItemId!.Value), ct);
        var tolerance = await parameters.GetDecimalAsync("purchasing.price-tolerance-percent", 2, doc.Date, ct);
        foreach (var l in doc.Lines)
        {
            var r = receipt?.Lines.Find(x => x.Id == l.SourceLineId);
            if (l.DeferMonths is < 0 or > Deferrals.MaxMonths) throw new ValidationException($"Line {l.LineNo}: spread over 0 to {Deferrals.MaxMonths} months.");
            if (l.DeferMonths > 0 && r is not null) throw new BusinessRuleException($"Line {l.LineNo}: received goods cannot be spread over months.");
            if (r is null)
            {
                if (l.ItemId is { } id && found[id].IsStock && dropShip is null) throw new BusinessRuleException($"Line {l.LineNo}: stock items can only be invoiced from a goods receipt.");
                continue;
            }
            if (l.Qty > r.Qty - r.ReturnedQty - r.InvoicedQty) throw new BusinessRuleException($"Line {l.LineNo}: only {r.Qty - r.ReturnedQty - r.InvoicedQty:0.####} of {receipt!.DocNo} is left to invoice.");
            var agreed = r.Cost / r.Qty;
            if (l.Cost / l.Qty > agreed * (1 + tolerance / 100)) throw new BusinessRuleException($"Line {l.LineNo}: the price {l.Cost / l.Qty:N2} is more than {tolerance:0.##}% above the agreed {agreed:N2}.");
        }
    }

    private async Task AdvanceAsync(PurchaseInvoice doc, GoodsReceipt receipt, int sign, CancellationToken ct)
    {
        TradeSupport.Advance(receipt, doc, sign, LineProgress.Invoiced);
        if (receipt.SourceType != "purchase-orders" || await Db.Set<PurchaseOrder>().FirstOrDefaultAsync(o => o.Id == receipt.SourceId, ct) is not { } order) return;
        foreach (var l in doc.Lines)
            if (order.Lines.Find(o => o.Id == receipt.Lines.Find(r => r.Id == l.SourceLineId)?.SourceLineId) is { } o) o.InvoicedQty += sign * l.Qty;
    }

    /// <summary>Clears what was received; differences in price and exchange rate go to their own accounts.</summary>
    internal static IEnumerable<PostingLine> CostLines(TradeLine l, TradeLine? received, GoodsReceipt? receipt, decimal rate)
    {
        if (received is null || receipt is null) return [new(l.DeferMonths > 0 ? AccountKeys.PrepaidExpense : AccountKeys.Expense, l.Cost * rate)];
        var value = Money.Round(received.Cost * receipt.ExchangeRate, 0) * l.Qty / received.Qty;
        var atReceiptRate = l.Cost * receipt.ExchangeRate;
        return [new(AccountKeys.GoodsReceivedNotInvoiced, value), new(AccountKeys.PriceVariance, atReceiptRate - value), new(AccountKeys.FxGainLoss, l.Cost * rate - atReceiptRate)];
    }

    protected override async Task PostAsync(PurchaseInvoice doc, CancellationToken ct)
    {
        var receipt = await ReceiptAsync(doc, ct);
        var rate = doc.ExchangeRate;
        var lines = new List<PostingLine> { new(AccountKeys.Payable, -doc.Total * rate, null, doc.PartnerId), new(AccountKeys.VatIn, doc.VatTotal * rate) };
        var dropShip = await DropShipAsync(doc, ct);
        // Goods the supplier delivered to the customer are a cost of sales at once.
        foreach (var l in doc.Lines) lines.AddRange(dropShip is null ? CostLines(l, receipt?.Lines.Find(x => x.Id == l.SourceLineId), receipt, rate) : [new(AccountKeys.Cogs, l.Cost * rate)]);
        if (dropShip is not null) TradeSupport.Advance(dropShip, doc, 1, LineProgress.Invoiced);
        if (receipt is not null) await AdvanceAsync(doc, receipt, 1, ct);
        await ledger.PostAsync(new("purchase-invoices", doc.Id, doc.DocNo, doc.Date, $"Purchase invoice {doc.DocNo}", lines, doc.CostCenterId), ct);
        // Rent or insurance paid for in advance counts as cost month by month.
        await Deferrals.PostAsync(ledger, "purchase-invoices", doc.Id, doc.DocNo, doc.Date, doc.Lines.Where(l => l.DeferMonths > 0).Select(l => (AccountKeys.Expense, l.Cost * rate, l.DeferMonths)), AccountKeys.PrepaidExpense, doc.CostCenterId, ct);
        var term = await PaymentTerms.OfAsync(Db, doc, ct);
        await subledger.OpenAsync(new(OpenItemKind.Payable, doc.PartnerId, "purchase-invoices", doc.Id, doc.DocNo, doc.Date, doc.DueDate ?? doc.Date, doc.Currency, rate, doc.Total, term?.Split(doc.Date, doc.Total, Money.Decimals(doc.Currency))), ct);
    }

    protected override async Task CancelAsync(PurchaseInvoice doc, CancellationToken ct)
    {
        if (await DropShipAsync(doc, ct) is { } dropShip) TradeSupport.Advance(dropShip, doc, -1, LineProgress.Invoiced);
        if (doc.Debited != 0) throw new BusinessRuleException($"{doc.DocNo} has debit notes. Cancel them first.");
        await subledger.VoidAsync("purchase-invoices", doc.Id, ct);
        if (await ReceiptAsync(doc, ct) is { } receipt) await AdvanceAsync(doc, receipt, -1, ct);
        await ledger.ReverseAsync("purchase-invoices", doc.Id, Today, ct);
    }
}
