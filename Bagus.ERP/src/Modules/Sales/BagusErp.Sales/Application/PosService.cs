using System.Text.Json.Nodes;
using BagusErp.Abstractions;
using BagusErp.Finance.Contracts;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Documents;
using BagusErp.Kernel.Platform;
using BagusErp.Sales.Domain;
using Microsoft.EntityFrameworkCore;

namespace BagusErp.Sales.Application;

public sealed record PosLine(Guid ItemId, decimal Qty, decimal DiscountPct = 0, string? Serials = null);
public sealed record PosSale(Guid WarehouseId, Guid CashAccountId, PosLine[] Lines, decimal Received, Guid? PartnerId = null);
public sealed record PosReceipt(Guid InvoiceId, string InvoiceNo, decimal Subtotal, decimal Tax, decimal Total, decimal Change);

/// <summary>Point of sale: invoice, stock issue and payment in one transaction.</summary>
public sealed class PosService(ErpDbContext db, ErpContext ctx, DocumentService documents, ISubledger subledger)
{
    public const string WalkInCode = "WALKIN";

    public Task<PosReceipt> CheckoutAsync(PosSale sale, CancellationToken ct = default)
    {
        ctx.Require("sales.pos.sell");
        if (sale.Lines.Length == 0) throw new ValidationException("Add at least one line.");
        return db.InTransactionAsync(async () =>
        {
            var partner = sale.PartnerId ?? await db.Set<Partner>().Where(p => p.Code == WalkInCode).Select(p => (Guid?)p.Id).FirstOrDefaultAsync(ct)
                ?? throw new BusinessRuleException($"Create a customer with code {WalkInCode} for point of sale.");
            List<TradeLine> Lines() => [.. sale.Lines.Select(l => new TradeLine { ItemId = l.ItemId, Qty = l.Qty > 0 ? l.Qty : throw new ValidationException("Quantity must be greater than zero."), DiscountPct = l.DiscountPct, Serials = l.Serials })];
            var invoice = new SalesInvoice { Date = ctx.Today, PartnerId = partner, WarehouseId = sale.WarehouseId, Reference = "POS", Lines = Lines() };
            await documents.InsertAsync(invoice, ct);
            if (sale.Received < invoice.Total) throw new ValidationException($"The cash received is less than {invoice.Total:N0}.");
            await documents.SubmitAndPostAsync(invoice, ct);

            var delivery = new Delivery { Date = ctx.Today, PartnerId = partner, WarehouseId = sale.WarehouseId, Reference = invoice.DocNo, SourceType = "sales-invoices", SourceId = invoice.Id, Lines = Lines() };
            await documents.InsertAsync(delivery, ct);
            foreach (var l in delivery.Lines) l.InvoicedQty = l.Qty;
            await documents.SubmitAndPostAsync(delivery, ct);

            var payment = await documents.CreateStepAsync("payments", new JsonObject
            {
                ["direction"] = "Receive", ["partnerId"] = partner, ["accountId"] = sale.CashAccountId, ["amount"] = invoice.Total, ["reference"] = invoice.DocNo,
                ["lines"] = new JsonArray(new JsonObject { ["openItemId"] = await subledger.FindAsync("sales-invoices", invoice.Id, ct), ["amount"] = invoice.Total })
            }, ct);
            await documents.SubmitAndPostAsync(payment, ct);
            return new PosReceipt(invoice.Id, invoice.DocNo, invoice.Subtotal, invoice.TaxTotal, invoice.Total, sale.Received - invoice.Total);
        }, ct);
    }
}
