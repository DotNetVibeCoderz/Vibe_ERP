using BagusErp.Abstractions;
using BagusErp.Finance.Contracts;
using BagusErp.Inventory.Contracts;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Documents;
using BagusErp.Purchasing.Domain;
using Microsoft.EntityFrameworkCore;

namespace BagusErp.Purchasing.Application;

public sealed class PurchaseReturnHandler(ErpDbContext db, IItemCatalog items, ITaxCalculator tax, IStockLedger stock, ILedger ledger) : PurchaseHandler<PurchaseReturn>(db, items, tax)
{
    private async Task<GoodsReceipt> ReceiptAsync(PurchaseReturn doc, CancellationToken ct)
    {
        var r = await Db.Set<GoodsReceipt>().FirstOrDefaultAsync(x => x.Id == doc.ReceiptId, ct) ?? throw new ValidationException("The goods receipt was not found.");
        if (r.Status != DocumentStatus.Posted || r.PartnerId != doc.PartnerId) throw new BusinessRuleException($"{r.DocNo} is not a posted receipt from this vendor.");
        return r;
    }

    protected override async Task BeforeSaveAsync(PurchaseReturn doc, CancellationToken ct)
    {
        var r = await ReceiptAsync(doc, ct);
        doc.WarehouseId ??= r.WarehouseId;
        (doc.Currency, doc.ExchangeRate) = (r.Currency, r.ExchangeRate);
        await base.BeforeSaveAsync(doc, ct);
    }

    protected override async Task ValidateAsync(PurchaseReturn doc, CancellationToken ct)
    {
        await base.ValidateAsync(doc, ct);
        var r = await ReceiptAsync(doc, ct);
        foreach (var l in doc.Lines)
        {
            if (l.Qty <= 0) throw new ValidationException("Quantity must be greater than zero.");
            if (r.Lines.Find(x => x.Id == l.SourceLineId) is not { } source || source.ItemId != l.ItemId) throw new ValidationException($"Line {l.LineNo} does not belong to {r.DocNo}. Create the return from the goods receipt.");
        }
    }

    protected override async Task PostAsync(PurchaseReturn doc, CancellationToken ct)
    {
        var r = await ReceiptAsync(doc, ct);
        var found = await Items.GetAsync(doc.Lines.Select(l => l.ItemId).OfType<Guid>(), ct);
        var lines = new List<PostingLine>();
        await stock.PrepareAsync(doc.Lines.Where(l => l.ItemId is { } id && found[id].IsStock).Select(l => (l.ItemId!.Value, doc.WarehouseId!.Value)), ct);
        foreach (var l in doc.Lines)
        {
            var source = r.Lines.Find(x => x.Id == l.SourceLineId)!;
            var received = TradeSupport.Share(Money.Round(source.Cost * r.ExchangeRate, 0), source.Qty, source.ReturnedQty, l.Qty);
            source.ReturnedQty += l.Qty;
            if (source.ReturnedQty > source.Qty) throw new BusinessRuleException($"Line {l.LineNo}: {source.ReturnedQty:0.####} is more than the {source.Qty:0.####} on {r.DocNo}.");
            lines.Add(new(AccountKeys.GoodsReceivedNotInvoiced, received));
            if (l.ItemId is not { } id || !found[id].IsStock) { lines.Add(new(AccountKeys.Expense, -received)); continue; }
            // The stock leaves at its current cost, which may differ from what this receipt cost.
            var cost = await stock.IssueAsync(new("purchase-returns", doc.Id, doc.DocNo, doc.Date, id, doc.WarehouseId!.Value, l.StockQty, l.BatchNo, l.Serials), ct);
            lines.Add(new(AccountKeys.Inventory, -cost));
            lines.Add(new(AccountKeys.PriceVariance, cost - received));
        }
        await ledger.PostAsync(new("purchase-returns", doc.Id, doc.DocNo, doc.Date, $"Purchase return {doc.DocNo}", lines, doc.CostCenterId), ct);
    }

    protected override async Task CancelAsync(PurchaseReturn doc, CancellationToken ct)
    {
        TradeSupport.Advance(await ReceiptAsync(doc, ct), doc, -1, LineProgress.Returned);
        await stock.ReverseAsync("purchase-returns", doc.Id, Today, ct);
        await ledger.ReverseAsync("purchase-returns", doc.Id, Today, ct);
    }
}

public sealed class DebitNoteHandler(ErpDbContext db, IItemCatalog items, ITaxCalculator tax, ILedger ledger, ISubledger subledger) : PurchaseHandler<DebitNote>(db, items, tax)
{
    private async Task<PurchaseInvoice> InvoiceAsync(DebitNote doc, CancellationToken ct)
    {
        var i = await Db.Set<PurchaseInvoice>().FirstOrDefaultAsync(x => x.Id == doc.InvoiceId, ct) ?? throw new ValidationException("The invoice was not found.");
        if (i.Status != DocumentStatus.Posted || i.PartnerId != doc.PartnerId) throw new BusinessRuleException($"{i.DocNo} is not a posted invoice of this vendor.");
        return i;
    }

    protected override async Task<DateOnly> TaxDateAsync(DebitNote doc, CancellationToken ct) => (await InvoiceAsync(doc, ct)).Date;

    protected override async Task BeforeSaveAsync(DebitNote doc, CancellationToken ct)
    {
        var i = await InvoiceAsync(doc, ct);
        (doc.Currency, doc.ExchangeRate) = (i.Currency, i.ExchangeRate);
        await base.BeforeSaveAsync(doc, ct);
    }

    protected override async Task ValidateAsync(DebitNote doc, CancellationToken ct)
    {
        await base.ValidateAsync(doc, ct);
        if (doc.Lines.Exists(l => l.DeferMonths > 0)) throw new BusinessRuleException("The cost of this invoice is spread over months. Cancel the invoice and make it again.");
        var i = await InvoiceAsync(doc, ct);
        if (doc.Lines.Any(l => l.Qty <= 0) || doc.Total <= 0) throw new ValidationException("The amount is not valid.");
        if (doc.Lines.Find(l => l.SourceLineId is not null && i.Lines.All(x => x.Id != l.SourceLineId)) is { } stray) throw new ValidationException($"Line {stray.LineNo} does not belong to {i.DocNo}.");
        if (doc.Total > i.Total - i.Debited) throw new BusinessRuleException($"Only {i.Total - i.Debited:N2} of {i.DocNo} is left to debit.");
    }

    protected override async Task PostAsync(DebitNote doc, CancellationToken ct)
    {
        var i = await InvoiceAsync(doc, ct);
        if (doc.Total > i.Total - i.Debited) throw new BusinessRuleException($"Only {i.Total - i.Debited:N2} of {i.DocNo} is left to debit.");
        TradeSupport.Advance(i, doc, 1, LineProgress.Returned);
        i.Debited += doc.Total;
        var receipt = i.SourceType == "goods-receipts" ? await Db.Set<GoodsReceipt>().FirstOrDefaultAsync(r => r.Id == i.SourceId, ct) : null;
        var rate = doc.ExchangeRate;
        doc.Applied = await subledger.SettleAsync("purchase-invoices", i.Id, doc.Total, ct);
        var claim = doc.Total - doc.Applied;
        var lines = new List<PostingLine>
        {
            new(AccountKeys.Payable, doc.Applied * rate, null, doc.PartnerId), new(AccountKeys.Receivable, claim * rate, null, doc.PartnerId), new(AccountKeys.VatIn, -doc.VatTotal * rate)
        };
        foreach (var l in doc.Lines)
        {
            var invoiced = i.Lines.Find(x => x.Id == l.SourceLineId);
            // A line without a source is a price reduction: no goods go back.
            if (invoiced is null && receipt is not null) lines.Add(new(AccountKeys.PriceVariance, -l.Cost * rate));
            else lines.AddRange(PurchaseInvoiceHandler.CostLines(l, receipt?.Lines.Find(x => x.Id == invoiced?.SourceLineId), receipt, rate).Select(x => x with { Amount = -x.Amount }));
        }
        await ledger.PostAsync(new("debit-notes", doc.Id, doc.DocNo, doc.Date, $"Debit note {doc.DocNo}", lines, doc.CostCenterId), ct);
        if (claim > 0) await subledger.OpenAsync(new(OpenItemKind.Receivable, doc.PartnerId, "debit-notes", doc.Id, doc.DocNo, doc.Date, doc.Date, doc.Currency, rate, claim), ct);
    }

    protected override async Task CancelAsync(DebitNote doc, CancellationToken ct)
    {
        var i = await InvoiceAsync(doc, ct);
        await subledger.VoidAsync("debit-notes", doc.Id, ct);
        await subledger.SettleAsync("purchase-invoices", i.Id, -doc.Applied, ct);
        TradeSupport.Advance(i, doc, -1, LineProgress.Returned);
        i.Debited -= doc.Total;
        await ledger.ReverseAsync("debit-notes", doc.Id, Today, ct);
    }
}
