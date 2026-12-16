using BagusErp.Abstractions;

namespace BagusErp.Kernel.Documents;

/// <summary>Arithmetic shared by sales and purchasing documents.</summary>
public static class TradeSupport
{
    /// <summary>Computes line amounts, tax and totals in document currency.</summary>
    public static async Task CalculateAsync(TradeDocument doc, ITaxCalculator tax, CancellationToken ct)
    {
        if (doc.ExchangeRate <= 0) throw new ValidationException("Exchange rate must be greater than zero.");
        doc.Subtotal = doc.TaxTotal = 0;
        foreach (var l in doc.Lines)
        {
            if (l.UnitPrice < 0 || l.DiscountPct is < 0 or > 100) throw new ValidationException($"Line {l.LineNo}: price or discount is not valid.");
            l.LineTotal = Money.RoundFor(l.Qty * l.UnitPrice * (1 - l.DiscountPct / 100), doc.Currency);
            (l.TaxBase, l.TaxAmount) = string.IsNullOrEmpty(l.TaxCode) ? new TaxResult(0, 0) : await tax.CalculateAsync(l.TaxCode, l.LineTotal, doc.Date, doc.Currency, ct);
            doc.Subtotal += l.LineTotal;
            doc.TaxTotal += l.TaxAmount;
        }
        doc.Total = doc.Subtotal + doc.TaxTotal;
    }

    public static void RequireLines(TradeDocument doc)
    {
        if (doc.Lines.Count == 0) throw new ValidationException("Add at least one line.");
    }

    /// <summary>Copies the header and the open quantity of each line to a follow-up document.</summary>
    public static T Follow<T>(TradeDocument source, Func<TradeLine, decimal> openQty) where T : TradeDocument, new()
    {
        var target = new T
        {
            PartnerId = source.PartnerId, Currency = source.Currency, ExchangeRate = source.ExchangeRate, WarehouseId = source.WarehouseId,
            BranchId = source.BranchId, Reference = source.DocNo
        };
        foreach (var l in source.Lines.OrderBy(l => l.LineNo))
        {
            var qty = openQty(l);
            if (qty <= 0) continue;
            target.Lines.Add(new TradeLine
            {
                ItemId = l.ItemId, Description = l.Description, Qty = qty, UnitPrice = l.UnitPrice, DiscountPct = l.DiscountPct,
                TaxCode = l.TaxCode, BatchNo = l.BatchNo, SourceLineId = l.Id
            });
        }
        return target.Lines.Count > 0 ? target : throw new BusinessRuleException($"{source.DocNo} has nothing left to process.");
    }

    /// <summary>Adds (or with a negative sign removes) quantities on the order lines and refuses to exceed them.</summary>
    public static void Advance(TradeDocument order, TradeDocument doc, int sign, bool invoiced)
    {
        foreach (var l in doc.Lines.Where(l => l.SourceLineId is not null))
        {
            var o = order.Lines.FirstOrDefault(x => x.Id == l.SourceLineId);
            if (o is null) continue;
            var total = (invoiced ? o.InvoicedQty : o.FulfilledQty) + sign * l.Qty;
            if (total > o.Qty) throw new BusinessRuleException($"Line {l.LineNo}: {total:0.####} is more than the {o.Qty:0.####} on {order.DocNo}.");
            if (invoiced) o.InvoicedQty = total; else o.FulfilledQty = total;
        }
    }
}
