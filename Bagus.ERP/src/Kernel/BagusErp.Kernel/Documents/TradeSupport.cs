using BagusErp.Abstractions;

namespace BagusErp.Kernel.Documents;

/// <summary>Which counter of the source line a follow-up document moves.</summary>
public enum LineProgress { Fulfilled, Invoiced, Returned }

/// <summary>Arithmetic shared by sales and purchasing documents.</summary>
public static class TradeSupport
{
    /// <summary>Computes line amounts, tax and totals in document currency. A credit note uses the tax rate of its invoice, hence the optional date.</summary>
    public static async Task CalculateAsync(TradeDocument doc, ITaxCalculator tax, CancellationToken ct, DateOnly? taxDate = null)
    {
        if (doc.ExchangeRate <= 0) throw new ValidationException("Exchange rate must be greater than zero.");
        doc.Subtotal = doc.TaxTotal = 0;
        foreach (var l in doc.Lines)
        {
            if (l.UnitPrice < 0 || l.DiscountPct is < 0 or > 100) throw new ValidationException($"Line {l.LineNo}: price or discount is not valid.");
            l.LineTotal = Money.RoundFor(l.Qty * l.UnitPrice * (1 - l.DiscountPct / 100), doc.Currency);
            (l.TaxBase, l.TaxAmount, l.LuxuryTax) = string.IsNullOrEmpty(l.TaxCode) ? new TaxResult(0, 0) : await tax.CalculateAsync(l.TaxCode, l.LineTotal, taxDate ?? doc.Date, doc.Currency, ct);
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
            BranchId = source.BranchId, Reference = source.DocNo, CostCenterId = source.CostCenterId, PaymentTermId = source.PaymentTermId, CouponCode = source.CouponCode
        };
        foreach (var l in source.Lines.OrderBy(l => l.LineNo))
        {
            var qty = openQty(l);
            if (qty <= 0) continue;
            target.Lines.Add(new TradeLine
            {
                ItemId = l.ItemId, Description = l.Description, Qty = qty, Unit = l.Unit, UnitFactor = l.UnitFactor, UnitPrice = l.UnitPrice, DiscountPct = l.DiscountPct,
                TaxCode = l.TaxCode, BatchNo = l.BatchNo, DeferMonths = l.DeferMonths, Serials = qty == l.Qty ? l.Serials : null, SourceLineId = l.Id
            });
        }
        return target.Lines.Count > 0 ? target : throw new BusinessRuleException($"{source.DocNo} has nothing left to process.");
    }

    /// <summary>Part of an amount for the next quantity. Working with running totals makes several partial returns add up to exactly the whole.</summary>
    public static decimal Share(decimal total, decimal qty, decimal before, decimal take, int decimals = 0) =>
        qty == 0 ? 0 : Money.Round(total * (before + take) / qty, decimals) - Money.Round(total * before / qty, decimals);

    /// <summary>Adds (or with a negative sign removes) quantities on the order lines and refuses to exceed them.</summary>
    public static void Advance(TradeDocument order, TradeDocument doc, int sign, LineProgress progress)
    {
        foreach (var l in doc.Lines.Where(l => l.SourceLineId is not null))
        {
            var o = order.Lines.FirstOrDefault(x => x.Id == l.SourceLineId);
            if (o is null) continue;
            var total = sign * l.Qty + progress switch { LineProgress.Invoiced => o.InvoicedQty, LineProgress.Returned => o.ReturnedQty, _ => o.FulfilledQty };
            if (total > o.Qty) throw new BusinessRuleException($"Line {l.LineNo}: {total:0.####} is more than the {o.Qty:0.####} on {order.DocNo}.");
            if (progress == LineProgress.Invoiced) o.InvoicedQty = total; else if (progress == LineProgress.Returned) o.ReturnedQty = total; else o.FulfilledQty = total;
        }
    }
}
