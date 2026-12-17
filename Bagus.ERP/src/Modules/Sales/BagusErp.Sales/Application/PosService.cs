using System.Text.Json.Nodes;
using BagusErp.Abstractions;
using BagusErp.Finance.Contracts;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Documents;
using BagusErp.Kernel.Platform;
using BagusErp.Sales.Domain;
using Microsoft.EntityFrameworkCore;

namespace BagusErp.Sales.Application;

public sealed record PosLine(Guid ItemId, decimal Qty, decimal DiscountPct = 0, string? Serials = null, decimal? UnitPrice = null);
/// <param name="Key">Made by a till for each sale. Sending a sale again with the same key returns the first receipt, however much later.</param>
/// <param name="Date">The day of the sale, for one that was made without a connection.</param>
/// <param name="CompanyId">Refuses the sale when the user has switched to another company since.</param>
public sealed record PosSale(Guid WarehouseId, Guid CashAccountId, PosLine[] Lines, decimal Received, Guid? PartnerId = null, string? Key = null, DateOnly? Date = null, Guid? CompanyId = null);
public sealed record PosReceipt(Guid InvoiceId, string InvoiceNo, decimal Subtotal, decimal Tax, decimal Total, decimal Change);

/// <summary>Point of sale: invoice, stock issue and payment in one transaction.</summary>
public sealed class PosService(ErpDbContext db, ErpContext ctx, DocumentService documents, ISubledger subledger, ParameterService parameters)
{
    public const string WalkInCode = "WALKIN";
    private const int MaxAge = 31;

    public Task<PosReceipt> CheckoutAsync(PosSale sale, CancellationToken ct = default)
    {
        ctx.Require("sales.pos.sell");
        if (sale.Lines.Length == 0) throw new ValidationException("Add at least one line.");
        var date = sale.Date ?? ctx.Today;
        if (date > ctx.Today || date < ctx.Today.AddDays(-MaxAge)) throw new ValidationException($"The date of the sale must be in the last {MaxAge} days.");
        if (sale.Key is { Length: > 60 }) throw new ValidationException("The key of the sale is too long.");
        if (sale.CompanyId is { } wanted && wanted != ctx.CompanyId) throw new BusinessRuleException("This sale belongs to another company. Switch to it and try again.");
        if (sale.Lines.Any(l => l.UnitPrice is <= 0)) throw new ValidationException("The amount is not valid.");
        var reference = string.IsNullOrWhiteSpace(sale.Key) ? "POS" : $"POS {sale.Key.Trim()}";
        return db.InTransactionAsync(async () =>
        {
            if (reference != "POS" && await db.Set<SalesInvoice>().AsNoTracking().FirstOrDefaultAsync(i => i.Reference == reference && i.Status == DocumentStatus.Posted, ct) is { } done)
                return new PosReceipt(done.Id, done.DocNo, done.Subtotal, done.TaxTotal, done.Total, sale.Received - done.Total);
            // With shifts required, a cashier sells only into the cash of their own open shift. A sale sent again is answered above.
            var (me, account) = (ctx.UserId, sale.CashAccountId);
            var shift = await db.Set<CashierShift>().Where(s => s.CreatedByUserId == me && s.CashAccountId == account && s.Status == DocumentStatus.Draft).OrderByDescending(s => s.Id).Select(s => (Guid?)s.Id).FirstOrDefaultAsync(ct);
            if (shift is null && await parameters.GetBoolAsync(CashierShiftHandler.Required, false, ct)) throw new BusinessRuleException("Open a cashier shift for this cash account first.");
            var partner = sale.PartnerId ?? await db.Set<Partner>().Where(p => p.Code == WalkInCode).Select(p => (Guid?)p.Id).FirstOrDefaultAsync(ct)
                ?? throw new BusinessRuleException($"Create a customer with code {WalkInCode} for point of sale.");
            List<TradeLine> Lines() => [.. sale.Lines.Select(l => new TradeLine { ItemId = l.ItemId, Qty = l.Qty > 0 ? l.Qty : throw new ValidationException("Quantity must be greater than zero."), UnitPrice = l.UnitPrice ?? 0, DiscountPct = l.DiscountPct, Serials = l.Serials })];
            var invoice = new SalesInvoice { ShiftId = shift, Date = date, PartnerId = partner, WarehouseId = sale.WarehouseId, Reference = reference, Lines = Lines() };
            await documents.InsertAsync(invoice, ct);
            if (sale.Received < invoice.Total) throw new ValidationException($"The cash received is less than {invoice.Total:N0}.");
            await documents.SubmitAndPostAsync(invoice, ct);

            var delivery = new Delivery { Date = date, PartnerId = partner, WarehouseId = sale.WarehouseId, Reference = invoice.DocNo, SourceType = "sales-invoices", SourceId = invoice.Id, Lines = Lines() };
            await documents.InsertAsync(delivery, ct);
            foreach (var l in delivery.Lines) l.InvoicedQty = l.Qty;
            await documents.SubmitAndPostAsync(delivery, ct);

            var payment = await documents.CreateStepAsync("payments", new JsonObject
            {
                ["date"] = date.ToString("yyyy-MM-dd"), ["direction"] = "Receive", ["partnerId"] = partner, ["accountId"] = sale.CashAccountId, ["amount"] = invoice.Total, ["reference"] = invoice.DocNo,
                ["lines"] = new JsonArray(new JsonObject { ["openItemId"] = await subledger.FindAsync("sales-invoices", invoice.Id, ct), ["amount"] = invoice.Total })
            }, ct);
            await documents.SubmitAndPostAsync(payment, ct);
            return new PosReceipt(invoice.Id, invoice.DocNo, invoice.Subtotal, invoice.TaxTotal, invoice.Total, sale.Received - invoice.Total);
        }, ct);
    }
}
