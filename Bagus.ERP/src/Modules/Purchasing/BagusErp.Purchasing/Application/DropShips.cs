using BagusErp.Abstractions;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Documents;
using BagusErp.Purchasing.Domain;
using BagusErp.Sales.Contracts;
using Microsoft.EntityFrameworkCore;

namespace BagusErp.Purchasing.Application;

/// <summary>Orders a supplier delivers straight to a customer: the purchase order, and the delivery when the supplier has shipped.</summary>
public sealed class DropShipService(ErpDbContext db, ErpContext ctx, DocumentService documents, IDropShipping sales)
{
    public async Task<Guid> OrderAsync(Guid salesOrderId, Guid vendorId, CancellationToken ct = default)
    {
        ctx.Require("purchasing.purchase-orders.create");
        var so = await sales.OrderAsync(salesOrderId, ct);
        if (so.Lines.Count == 0) throw new BusinessRuleException($"{so.DocNo} has nothing left to deliver.");
        var po = new PurchaseOrder { Date = ctx.Today, PartnerId = vendorId, DropShipOrderId = so.Id, ShipTo = so.ShipTo, Reference = so.DocNo };
        foreach (var l in so.Lines) po.Lines.Add(new TradeLine { LineNo = po.Lines.Count + 1, ItemId = l.ItemId, Description = l.Description, Qty = l.OpenQty, Unit = l.Unit, SourceLineId = l.LineId });
        await documents.InsertAsync(po, ct);
        return po.Id;
    }

    /// <summary>The supplier shipped what is still open on the purchase order.</summary>
    public Task<string> ShippedAsync(Guid purchaseOrderId, CancellationToken ct = default)
    {
        ctx.Require("purchasing.purchase-orders.update");
        return db.InTransactionAsync(async () =>
        {
            var po = await db.Set<PurchaseOrder>().FirstOrDefaultAsync(p => p.Id == purchaseOrderId, ct) ?? throw new NotFoundException("Record was not found.");
            if (po.DropShipOrderId is not { } so || po.Status != DocumentStatus.Posted) throw new BusinessRuleException($"{po.DocNo} is not a posted drop shipment.");
            var open = po.Lines.Where(l => l.Qty > l.FulfilledQty && l.SourceLineId is not null).ToList();
            if (open.Count == 0) throw new BusinessRuleException($"{po.DocNo} has nothing left to process.");
            var number = await sales.DeliverAsync(so, [.. open.Select(l => (l.SourceLineId!.Value, l.Qty - l.FulfilledQty))], po.DocNo, ct);
            foreach (var l in open) l.FulfilledQty = l.Qty;
            await db.SaveChangesAsync(ct);
            return number;
        }, ct);
    }
}
