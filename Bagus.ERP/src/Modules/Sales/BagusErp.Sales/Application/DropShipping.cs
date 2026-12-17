using BagusErp.Abstractions;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Documents;
using BagusErp.Sales.Contracts;
using BagusErp.Sales.Domain;
using Microsoft.EntityFrameworkCore;

namespace BagusErp.Sales.Application;

public sealed class DropShipping(ErpDbContext db, ErpContext ctx, DocumentService documents) : IDropShipping
{
    private async Task<SalesOrder> PostedAsync(Guid id, CancellationToken ct)
    {
        var o = await db.Set<SalesOrder>().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Record was not found.");
        return o.Status == DocumentStatus.Posted ? o : throw new BusinessRuleException($"{o.DocNo} is not posted.");
    }

    public async Task<DropShipOrder> OrderAsync(Guid salesOrderId, CancellationToken ct = default)
    {
        ctx.Require("sales.sales-orders.read");
        var o = await PostedAsync(salesOrderId, ct);
        var partner = await db.Set<BagusErp.Kernel.Platform.Partner>().AsNoTracking().FirstAsync(p => p.Id == o.PartnerId, ct);
        return new(o.Id, o.DocNo, o.PartnerId, string.Join(", ", new[] { partner.Name, partner.Address, partner.City }.Where(x => !string.IsNullOrWhiteSpace(x))),
            [.. o.Lines.OrderBy(l => l.LineNo).Where(l => l.Qty > l.FulfilledQty).Select(l => new DropShipLine(l.Id, l.ItemId, l.Description, l.Qty - l.FulfilledQty, l.Unit, l.UnitFactor))]);
    }

    public async Task<string> DeliverAsync(Guid salesOrderId, IReadOnlyList<(Guid OrderLineId, decimal Qty)> lines, string reference, CancellationToken ct = default)
    {
        ctx.Require("sales.deliveries.create");
        var o = await PostedAsync(salesOrderId, ct);
        var d = new Delivery { Date = ctx.Today, PartnerId = o.PartnerId, Currency = o.Currency, ExchangeRate = o.ExchangeRate, Reference = reference, CostCenterId = o.CostCenterId, SalesPersonId = o.SalesPersonId, DropShip = true, SourceType = "sales-orders", SourceId = o.Id };
        foreach (var (lineId, qty) in lines.Where(x => x.Qty > 0))
        {
            var l = o.Lines.Find(x => x.Id == lineId) ?? throw new ValidationException("The order line was not found.");
            d.Lines.Add(new TradeLine { LineNo = d.Lines.Count + 1, ItemId = l.ItemId, Description = l.Description, Qty = qty, Unit = l.Unit, UnitFactor = l.UnitFactor, UnitPrice = l.UnitPrice, DiscountPct = l.DiscountPct, TaxCode = l.TaxCode, SourceLineId = l.Id });
        }
        if (d.Lines.Count == 0) throw new ValidationException("Add at least one line.");
        await documents.InsertAsync(d, ct);
        await documents.SubmitAndPostAsync(d, ct);
        return d.DocNo;
    }
}
