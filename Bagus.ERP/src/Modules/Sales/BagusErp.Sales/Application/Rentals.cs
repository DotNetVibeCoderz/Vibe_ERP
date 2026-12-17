using BagusErp.Abstractions;
using BagusErp.Inventory.Contracts;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Documents;
using BagusErp.Sales.Domain;
using Microsoft.EntityFrameworkCore;

namespace BagusErp.Sales.Application;

/// <summary>Unit prices of a rental are per day. An item can be lent out as often as the warehouse holds it.</summary>
public sealed class RentalHandler(ErpDbContext db, IItemCatalog items, ITaxCalculator tax, IStockQueries stock) : SalesHandler<Rental>(db, items, tax)
{
    protected override async Task ValidateAsync(Rental r, CancellationToken ct)
    {
        await base.ValidateAsync(r, ct);
        if (r.WarehouseId is not { } warehouse) throw new ValidationException("Choose a warehouse.");
        if (r.Until < r.Date) throw new ValidationException("The end date is before the start date.");
        var (id, from, to) = (r.Id, r.Date, r.Until);
        var busy = (await Db.Set<Rental>().AsNoTracking().Where(x => x.Id != id && x.WarehouseId == warehouse && x.Status == DocumentStatus.Posted && x.ReturnedOn == null && x.Date <= to && x.Until >= from).ToListAsync(ct))
            .SelectMany(x => x.Lines).Where(l => l.ItemId != null).GroupBy(l => l.ItemId!.Value).ToDictionary(g => g.Key, g => g.Sum(l => l.StockQty));
        var held = (await stock.LevelsAsync(warehouse, ct)).GroupBy(l => l.ItemId).ToDictionary(g => g.Key, g => g.Sum(l => l.Qty));
        foreach (var g in r.Lines.Where(l => l.ItemId != null).GroupBy(l => l.ItemId!.Value))
        {
            var free = held.GetValueOrDefault(g.Key) - busy.GetValueOrDefault(g.Key);
            if (g.Sum(l => l.StockQty) > free) throw new BusinessRuleException($"Line {g.First().LineNo}: only {Math.Max(free, 0):0.####} free to rent in this period.");
        }
    }

    protected override Task CancelAsync(Rental r, CancellationToken ct) =>
        r.ReturnedOn is not null ? throw new BusinessRuleException($"{r.DocNo} was returned and invoiced with {r.InvoiceNo}.") : Task.CompletedTask;
}

public sealed class RentalService(ErpDbContext db, ErpContext ctx, DocumentService documents)
{
    /// <summary>Takes the items back and drafts the invoice: each line for the days from the start to the return, at least one.</summary>
    public Task<Guid> ReturnAsync(Guid rentalId, DateOnly returned, CancellationToken ct = default)
    {
        ctx.Require("sales.rentals.update");
        return db.InTransactionAsync(async () =>
        {
            var r = await db.Set<Rental>().FirstOrDefaultAsync(x => x.Id == rentalId, ct) ?? throw new NotFoundException("Record was not found.");
            if (r.Status != DocumentStatus.Posted || r.ReturnedOn is not null) throw new BusinessRuleException($"{r.DocNo} is not out on rent.");
            if (returned < r.Date) throw new ValidationException("The end date is before the start date.");
            var days = returned.DayNumber - r.Date.DayNumber + 1;
            var invoice = new SalesInvoice { Date = returned, PartnerId = r.PartnerId, Currency = r.Currency, ExchangeRate = r.ExchangeRate, Reference = r.DocNo, CostCenterId = r.CostCenterId, SalesPersonId = null, SourceType = "rentals", SourceId = r.Id };
            foreach (var l in r.Lines.OrderBy(l => l.LineNo))
                invoice.Lines.Add(new TradeLine { LineNo = invoice.Lines.Count + 1, ItemId = l.ItemId, Description = $"{l.Description} ({days} days)", Qty = l.Qty * days, Unit = l.Unit, UnitPrice = l.UnitPrice, DiscountPct = l.DiscountPct, TaxCode = l.TaxCode });
            await documents.InsertAsync(invoice, ct);
            (r.ReturnedOn, r.InvoiceNo) = (returned, invoice.DocNo);
            await db.SaveChangesAsync(ct);
            return invoice.Id;
        }, ct);
    }
}
