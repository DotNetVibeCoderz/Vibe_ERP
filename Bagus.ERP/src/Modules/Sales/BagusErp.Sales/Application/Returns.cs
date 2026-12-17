using BagusErp.Abstractions;
using BagusErp.Finance.Contracts;
using BagusErp.Inventory.Contracts;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Documents;
using BagusErp.Sales.Domain;
using Microsoft.EntityFrameworkCore;

namespace BagusErp.Sales.Application;

public sealed class SalesReturnHandler(ErpDbContext db, IItemCatalog items, ITaxCalculator tax, IStockLedger stock, ILedger ledger) : SalesHandler<SalesReturn>(db, items, tax)
{
    private async Task<Delivery> DeliveryAsync(SalesReturn doc, CancellationToken ct)
    {
        var d = await Db.Set<Delivery>().FirstOrDefaultAsync(x => x.Id == doc.DeliveryId, ct) ?? throw new ValidationException("The delivery was not found.");
        if (d.Status != DocumentStatus.Posted || d.PartnerId != doc.PartnerId) throw new BusinessRuleException($"{d.DocNo} is not a posted delivery to this customer.");
        if (d.DropShip) throw new BusinessRuleException($"{d.DocNo} was shipped by the supplier. Goods go back to the supplier, with a credit note to the customer.");
        return d;
    }

    protected override async Task BeforeSaveAsync(SalesReturn doc, CancellationToken ct)
    {
        doc.WarehouseId ??= (await DeliveryAsync(doc, ct)).WarehouseId;
        await base.BeforeSaveAsync(doc, ct);
    }

    protected override async Task ValidateAsync(SalesReturn doc, CancellationToken ct)
    {
        await base.ValidateAsync(doc, ct);
        var d = await DeliveryAsync(doc, ct);
        foreach (var l in doc.Lines)
        {
            if (l.Qty <= 0) throw new ValidationException("Quantity must be greater than zero.");
            if (d.Lines.Find(x => x.Id == l.SourceLineId) is not { } source || source.ItemId != l.ItemId) throw new ValidationException($"Line {l.LineNo} does not belong to {d.DocNo}. Create the return from the delivery.");
        }
    }

    protected override async Task PostAsync(SalesReturn doc, CancellationToken ct)
    {
        var d = await DeliveryAsync(doc, ct);
        var found = await Items.GetAsync(doc.Lines.Select(l => l.ItemId).OfType<Guid>(), ct);
        var cost = 0m;
        await stock.PrepareAsync(doc.Lines.Where(l => l.ItemId is { } id && found[id].IsStock).Select(l => (l.ItemId!.Value, doc.WarehouseId!.Value)), ct);
        var parts = await Items.GetAsync(found.Values.Where(i => i.IsBundle).SelectMany(i => i.Parts!).Select(p => p.ItemId), ct);
        foreach (var l in doc.Lines)
        {
            if (l.ItemId is { } bundle && found[bundle].IsBundle)
                // The parts come back at what they cost on the delivery.
                foreach (var p in found[bundle].Parts!.Where(p => parts[p.ItemId].IsStock))
                {
                    var (qty, value) = await stock.MovedAsync("deliveries", d.Id, p.ItemId, ct);
                    var back = p.Qty * l.StockQty;
                    var part = qty == 0 ? 0 : Money.Round(value / qty * back, 2);
                    await stock.ReceiveAsync(new("sales-returns", doc.Id, doc.DocNo, doc.Date, p.ItemId, doc.WarehouseId!.Value, back), part, ct);
                    cost += part;
                }
            if (l.ItemId is { } id && found[id].IsStock)
            {
                // What the delivery took out of stock, shared over the returned quantity.
                var (qty, value) = await stock.MovedAsync("deliveries", d.Id, id, ct);
                var part = TradeSupport.Share(-value, -qty, d.Lines.Where(x => x.ItemId == id).Sum(x => x.ReturnedQty * x.UnitFactor), l.StockQty);
                await stock.ReceiveAsync(new("sales-returns", doc.Id, doc.DocNo, doc.Date, id, doc.WarehouseId!.Value, l.StockQty, l.BatchNo, l.Serials), part, ct);
                cost += part;
            }
            var source = d.Lines.Find(x => x.Id == l.SourceLineId)!;
            source.ReturnedQty += l.Qty;
            if (source.ReturnedQty > source.Qty) throw new BusinessRuleException($"Line {l.LineNo}: {source.ReturnedQty:0.####} is more than the {source.Qty:0.####} on {d.DocNo}.");
        }
        await ledger.PostAsync(new("sales-returns", doc.Id, doc.DocNo, doc.Date, $"Sales return {doc.DocNo}", [new(AccountKeys.Inventory, cost), new(AccountKeys.Cogs, -cost)], doc.CostCenterId), ct);
    }

    protected override async Task CancelAsync(SalesReturn doc, CancellationToken ct)
    {
        TradeSupport.Advance(await DeliveryAsync(doc, ct), doc, -1, LineProgress.Returned);
        await stock.ReverseAsync("sales-returns", doc.Id, Today, ct);
        await ledger.ReverseAsync("sales-returns", doc.Id, Today, ct);
    }
}

public sealed class CreditNoteHandler(ErpDbContext db, IItemCatalog items, ITaxCalculator tax, ILedger ledger, ISubledger subledger) : SalesHandler<CreditNote>(db, items, tax)
{
    private async Task<SalesInvoice> InvoiceAsync(CreditNote doc, CancellationToken ct)
    {
        var i = await Db.Set<SalesInvoice>().FirstOrDefaultAsync(x => x.Id == doc.InvoiceId, ct) ?? throw new ValidationException("The invoice was not found.");
        if (i.Status != DocumentStatus.Posted || i.PartnerId != doc.PartnerId) throw new BusinessRuleException($"{i.DocNo} is not a posted invoice of this customer.");
        return i;
    }

    protected override async Task<DateOnly> TaxDateAsync(CreditNote doc, CancellationToken ct) => (await InvoiceAsync(doc, ct)).Date;

    protected override async Task BeforeSaveAsync(CreditNote doc, CancellationToken ct)
    {
        // Same currency and rate as the invoice, so a credit never creates an exchange difference.
        var i = await InvoiceAsync(doc, ct);
        (doc.Currency, doc.ExchangeRate, doc.SalesPersonId) = (i.Currency, i.ExchangeRate, i.SalesPersonId);
        await base.BeforeSaveAsync(doc, ct);
    }

    protected override async Task ValidateAsync(CreditNote doc, CancellationToken ct)
    {
        await base.ValidateAsync(doc, ct);
        var i = await InvoiceAsync(doc, ct);
        if (doc.Lines.Any(l => l.Qty <= 0) || doc.Total <= 0) throw new ValidationException("The amount is not valid.");
        if (doc.Lines.Exists(l => l.DeferMonths > 0) || i.Lines.Exists(l => l.DeferMonths > 0)) throw new BusinessRuleException($"The revenue of {i.DocNo} is spread over months. Cancel the invoice and make it again.");
        if (doc.Lines.Find(l => l.SourceLineId is not null && i.Lines.All(x => x.Id != l.SourceLineId)) is { } stray) throw new ValidationException($"Line {stray.LineNo} does not belong to {i.DocNo}.");
        if (doc.Total > i.Total - i.Credited) throw new BusinessRuleException($"Only {i.Total - i.Credited:N2} of {i.DocNo} is left to credit.");
    }

    protected override async Task PostAsync(CreditNote doc, CancellationToken ct)
    {
        var i = await InvoiceAsync(doc, ct);
        if (doc.Total > i.Total - i.Credited) throw new BusinessRuleException($"Only {i.Total - i.Credited:N2} of {i.DocNo} is left to credit.");
        TradeSupport.Advance(i, doc, 1, LineProgress.Returned);
        i.Credited += doc.Total;
        var found = await Items.GetAsync(doc.Lines.Select(l => l.ItemId).OfType<Guid>(), ct);
        var rate = doc.ExchangeRate;
        doc.Applied = await subledger.SettleAsync("sales-invoices", i.Id, doc.Total, ct);
        var refund = doc.Total - doc.Applied;
        var lines = new List<PostingLine>
        {
            new(AccountKeys.Receivable, -doc.Applied * rate, null, doc.PartnerId), new(AccountKeys.Payable, -refund * rate, null, doc.PartnerId), new(AccountKeys.VatOut, doc.VatTotal * rate), new(AccountKeys.LuxuryTaxPayable, doc.LuxuryTotal * rate)
        };
        lines.AddRange(doc.Lines.Select(l => new PostingLine(l.ItemId is { } id && !found[id].IsStock && !found[id].IsBundle ? AccountKeys.ServiceRevenue : AccountKeys.Sales, l.LineTotal * rate)));
        await ledger.PostAsync(new("credit-notes", doc.Id, doc.DocNo, doc.Date, $"Credit note {doc.DocNo}", lines, doc.CostCenterId), ct);
        if (refund > 0) await subledger.OpenAsync(new(OpenItemKind.Payable, doc.PartnerId, "credit-notes", doc.Id, doc.DocNo, doc.Date, doc.Date, doc.Currency, rate, refund), ct);
    }

    protected override async Task CancelAsync(CreditNote doc, CancellationToken ct)
    {
        if (doc.CommissionRunId is not null) throw new BusinessRuleException($"Commission was booked over {doc.DocNo}. Cancel the commission run first.");
        var i = await InvoiceAsync(doc, ct);
        await subledger.VoidAsync("credit-notes", doc.Id, ct);
        await subledger.SettleAsync("sales-invoices", i.Id, -doc.Applied, ct);
        TradeSupport.Advance(i, doc, -1, LineProgress.Returned);
        i.Credited -= doc.Total;
        await ledger.ReverseAsync("credit-notes", doc.Id, Today, ct);
    }
}
