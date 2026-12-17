using BagusErp.Abstractions;
using BagusErp.Finance.Contracts;
using BagusErp.Inventory.Contracts;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Documents;
using BagusErp.Kernel.Platform;
using BagusErp.Sales.Domain;
using Microsoft.EntityFrameworkCore;

namespace BagusErp.Sales.Application;

/// <summary>Defaults, prices and totals shared by all sales documents.</summary>
public abstract class SalesHandler<T>(ErpDbContext db, IItemCatalog items, ITaxCalculator tax) : DocumentHandler<T> where T : TradeDocument
{
    protected ErpDbContext Db => db;
    protected IItemCatalog Items => items;
    protected DateOnly Today => db.Today;

    protected override async Task BeforeSaveAsync(T doc, CancellationToken ct)
    {
        var found = await items.GetAsync(doc.Lines.Where(l => l.ItemId is not null).Select(l => l.ItemId!.Value), ct);
        if (doc is ISold { SalesPersonId: null } sold && doc.SourceId is null && db.Entry(doc).State is EntityState.Added or EntityState.Detached)
        {
            var user = db.Context.UserName;
            sold.SalesPersonId = await db.Set<SalesPerson>().Where(p => p.Active && p.UserName == user).OrderBy(p => p.Code).Select(p => (Guid?)p.Id).FirstOrDefaultAsync(ct);
            // Otherwise the salesperson of the customer's territory.
            if (sold.SalesPersonId is null && doc.PartnerId != Guid.Empty)
            {
                var partner = doc.PartnerId;
                sold.SalesPersonId = await (from p in db.Set<Partner>() join t in db.Set<Territory>() on p.TerritoryId equals t.Id where p.Id == partner && t.Active select t.SalesPersonId).FirstOrDefaultAsync(ct);
            }
        }
        doc.CouponCode = string.IsNullOrWhiteSpace(doc.CouponCode) ? null : doc.CouponCode.Trim().ToUpperInvariant();
        if (doc.CouponCode is { } coupon && !await db.Set<Promotion>().AnyAsync(p => p.Active && p.CouponCode == coupon, ct)) throw new ValidationException($"The coupon {coupon} is not known.");
        var promotions = doc.Lines.Any(l => l.ItemId is not null && l.DiscountPct == 0) ? (await db.Set<Promotion>().AsNoTracking().Where(p => p.Active).ToListAsync(ct)).Where(p => p.Fits(doc.Date, doc.CouponCode)).ToList() : [];
        var prices = doc.Lines.Any(l => l.UnitPrice == 0 && l.ItemId is not null) ? await PricesAsync(doc, ct) : [];
        foreach (var l in doc.Lines)
        {
            if (l.ItemId is null) { if (string.IsNullOrWhiteSpace(l.Description)) throw new ValidationException($"Line {l.LineNo}: choose an item or enter a description."); continue; }
            if (!found.TryGetValue(l.ItemId.Value, out var item)) throw new ValidationException($"Line {l.LineNo}: the item was not found.");
            if (string.IsNullOrWhiteSpace(l.Description)) l.Description = item.Name;
            l.TaxCode ??= item.TaxCode;
            l.UnitFactor = item.Factor(l.Unit);
            if (l.UnitPrice == 0) l.UnitPrice = Money.Round((Best(prices, l) ?? item.SalesPrice) * l.UnitFactor / doc.ExchangeRate);
            // A discount typed in by hand stays; otherwise the best promotion that fits.
            if (l.DiscountPct == 0 && promotions.Where(p => (p.ItemId is null || p.ItemId == l.ItemId) && (p.Category is null || p.Category == item.Category) && l.StockQty >= p.MinQty).MaxBy(p => p.DiscountPct) is { } promo) l.DiscountPct = promo.DiscountPct;
        }
        var term = await PaymentTerms.OfAsync(db, doc, ct);
        if (term is not null) doc.DueDate = doc.Date.AddDays(term.Lines.Max(l => l.Days));
        else if (doc.DueDate is null && doc.PartnerId != Guid.Empty)
            doc.DueDate = doc.Date.AddDays(await db.Set<Partner>().Where(p => p.Id == doc.PartnerId).Select(p => p.PaymentTermDays).FirstOrDefaultAsync(ct));
        await TradeSupport.CalculateAsync(doc, tax, ct, await TaxDateAsync(doc, ct));
    }

    /// <summary>Date that decides the tax rate.</summary>
    protected virtual Task<DateOnly> TaxDateAsync(T doc, CancellationToken ct) => Task.FromResult(doc.Date);

    private async Task<List<PriceList>> PricesAsync(T doc, CancellationToken ct)
    {
        Guid partner = doc.PartnerId; var date = doc.Date;
        return await db.Set<PriceList>().AsNoTracking().Where(p => p.Active && (p.PartnerId == null || p.PartnerId == partner) && (p.ValidFrom == null || p.ValidFrom <= date) && (p.ValidTo == null || p.ValidTo >= date)).ToListAsync(ct);
    }

    /// <summary>Customer prices beat general ones; within a list the highest quantity break that is reached wins.</summary>
    private static decimal? Best(List<PriceList> lists, TradeLine line) =>
        lists.OrderByDescending(p => p.PartnerId is not null).Select(p => p.Lines.Where(l => l.ItemId == line.ItemId && l.MinQty <= line.StockQty).MaxBy(l => l.MinQty)?.Price).FirstOrDefault(p => p is not null);

    protected override async Task ValidateAsync(T doc, CancellationToken ct)
    {
        TradeSupport.RequireLines(doc);
        if (doc.Lines.Find(l => l.DeferMonths is < 0 or > Deferrals.MaxMonths) is { } far) throw new ValidationException($"Line {far.LineNo}: spread over 0 to {Deferrals.MaxMonths} months.");
        if (!await db.Set<Partner>().AnyAsync(p => p.Id == doc.PartnerId && p.Active && p.IsCustomer, ct)) throw new ValidationException("Choose an active customer.");
    }
}

public sealed class SalesContractHandler(ErpDbContext db, IItemCatalog items, ITaxCalculator tax) : SalesHandler<SalesContract>(db, items, tax)
{
    protected override async Task ValidateAsync(SalesContract doc, CancellationToken ct)
    {
        await base.ValidateAsync(doc, ct);
        if (doc.ValidUntil < doc.Date) throw new ValidationException("The contract must end after it starts.");
        if (doc.Lines.Exists(l => l.ItemId is null || l.Qty <= 0)) throw new ValidationException("Each line of a contract needs an item and a quantity.");
    }

    protected override Task CancelAsync(SalesContract doc, CancellationToken ct) =>
        doc.Lines.Exists(l => l.FulfilledQty != 0) ? throw new BusinessRuleException($"Orders use {doc.DocNo}. Cancel them first.") : Task.CompletedTask;
}

public sealed class QuotationHandler(ErpDbContext db, IItemCatalog items, ITaxCalculator tax) : SalesHandler<Quotation>(db, items, tax);

public sealed class SalesOrderHandler(ErpDbContext db, IItemCatalog items, ITaxCalculator tax, ISubledger subledger, IStockLedger stock, ParameterService parameters) : SalesHandler<SalesOrder>(db, items, tax)
{
    public const string Reserve = "sales.reserve-stock";

    /// <summary>Sets aside the stock of the order, as far as there is any. What is missing is not reserved later by itself.</summary>
    private async Task ReserveAsync(SalesOrder doc, CancellationToken ct)
    {
        if (doc.WarehouseId is not { } warehouse || !await parameters.GetBoolAsync(Reserve, false, ct)) return;
        var found = await Items.GetAsync(doc.Lines.Where(l => l.ItemId is not null).Select(l => l.ItemId!.Value), ct);
        foreach (var g in doc.Lines.Where(l => l.ItemId is { } id && found[id].IsStock).GroupBy(l => l.ItemId!.Value))
            await stock.ReserveAsync(doc.Id, doc.DocNo, g.Key, warehouse, g.Sum(l => (l.Qty - l.FulfilledQty) * l.UnitFactor), ct);
    }

    protected override async Task ValidateAsync(SalesOrder doc, CancellationToken ct)
    {
        await base.ValidateAsync(doc, ct);
        var limit = await Db.Set<Partner>().Where(p => p.Id == doc.PartnerId).Select(p => p.CreditLimit).FirstAsync(ct);
        if (limit <= 0) return;
        var exposure = await subledger.ExposureAsync(doc.PartnerId, OpenItemKind.Receivable, ct);
        if (exposure + doc.Total * doc.ExchangeRate > limit) throw new BusinessRuleException($"Credit limit exceeded: {exposure:N0} is open and the limit is {limit:N0}.");
    }

    private async Task<SalesContract?> ContractAsync(SalesOrder doc, CancellationToken ct)
    {
        if (doc.ContractId is not { } id) return null;
        var c = await Db.Set<SalesContract>().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new ValidationException("The contract was not found.");
        if (c.Status != DocumentStatus.Posted || c.PartnerId != doc.PartnerId) throw new BusinessRuleException($"{c.DocNo} is not a posted contract of this customer.");
        if (doc.Date < c.Date || doc.Date > c.ValidUntil) throw new BusinessRuleException($"{c.DocNo} is valid from {c.Date:dd MMM yyyy} to {c.ValidUntil:dd MMM yyyy}.");
        return c;
    }

    protected override async Task BeforeSaveAsync(SalesOrder doc, CancellationToken ct)
    {
        // Lines of the contract keep its price; other lines are priced as usual.
        if (doc.ContractId is not null && await ContractAsync(doc, ct) is { } c)
            foreach (var l in doc.Lines)
                if (c.Lines.Find(x => x.Id == l.SourceLineId) is { } agreed) (l.UnitPrice, l.DiscountPct, l.TaxCode) = (agreed.UnitPrice, agreed.DiscountPct, agreed.TaxCode);
        await base.BeforeSaveAsync(doc, ct);
    }

    protected override async Task PostAsync(SalesOrder doc, CancellationToken ct)
    {
        if (await ContractAsync(doc, ct) is { } contract) TradeSupport.Advance(contract, doc, 1, LineProgress.Fulfilled);
        await ReserveAsync(doc, ct);
        if (doc.SourceType == "quotations" && await Db.Set<Quotation>().FirstOrDefaultAsync(q => q.Id == doc.SourceId, ct) is { } q) TradeSupport.Advance(q, doc, 1, LineProgress.Fulfilled);
    }

    protected override async Task CancelAsync(SalesOrder doc, CancellationToken ct)
    {
        if (doc.Lines.Any(l => l.FulfilledQty != 0 || l.InvoicedQty != 0)) throw new BusinessRuleException($"{doc.DocNo} is partly processed. Cancel its deliveries and invoices first.");
        if (doc.ContractId is { } id && await Db.Set<SalesContract>().FirstOrDefaultAsync(c => c.Id == id, ct) is { } contract) TradeSupport.Advance(contract, doc, -1, LineProgress.Fulfilled);
        await stock.ReleaseAsync(doc.Id, ct: ct);
        if (doc.SourceType == "quotations" && await Db.Set<Quotation>().FirstOrDefaultAsync(q => q.Id == doc.SourceId, ct) is { } q) TradeSupport.Advance(q, doc, -1, LineProgress.Fulfilled);
    }
}

public sealed class DeliveryHandler(ErpDbContext db, IItemCatalog items, ITaxCalculator tax, IStockLedger stock, ILedger ledger) : SalesHandler<Delivery>(db, items, tax)
{
    protected override async Task ValidateAsync(Delivery doc, CancellationToken ct)
    {
        await base.ValidateAsync(doc, ct);
        if (doc.WarehouseId is null && !doc.DropShip) throw new ValidationException("Choose a warehouse.");
    }

    /// <summary>One warranty per serial number, or per line for items without them.</summary>
    private Task WarrantiesAsync(Delivery doc, IReadOnlyDictionary<Guid, ItemInfo> found, CancellationToken ct)
    {
        foreach (var l in doc.Lines.Where(l => l.ItemId is { } id && found[id].WarrantyMonths > 0))
        {
            var item = found[l.ItemId!.Value];
            var serials = SerialList(l.Serials);
            foreach (var (serial, qty) in serials.Count > 0 ? serials.Select(s => ((string?)s, 1m)) : [((string?)null, l.StockQty)])
                Db.Add(new Warranty { Code = $"{doc.DocNo}-{l.LineNo}{(serial is null ? "" : "-" + serial)}", Name = $"{item.Name}{(serial is null ? "" : " " + serial)}", PartnerId = doc.PartnerId, ItemId = item.Id, Serial = serial, Qty = qty, From = doc.Date, Until = doc.Date.AddMonths(item.WarrantyMonths), DeliveryNo = doc.DocNo, DeliveryId = doc.Id });
        }
        return Task.CompletedTask;
    }

    private static IReadOnlyList<string> SerialList(string? text) => SerialText.Parse(text);

    private Task<SalesOrder?> OrderAsync(Delivery doc, CancellationToken ct) => doc.SourceType == "sales-orders" ? Db.Set<SalesOrder>().FirstOrDefaultAsync(o => o.Id == doc.SourceId, ct) : Task.FromResult<SalesOrder?>(null);

    protected override async Task PostAsync(Delivery doc, CancellationToken ct)
    {
        if (await OrderAsync(doc, ct) is { } order) TradeSupport.Advance(order, doc, 1, LineProgress.Fulfilled);
        var found = await Items.GetAsync(doc.Lines.Where(l => l.ItemId is not null).Select(l => l.ItemId!.Value), ct);
        var cost = 0m;
        await WarrantiesAsync(doc, found, ct);
        // The supplier delivered: no stock leaves, and the cost comes with the supplier's invoice.
        if (doc.DropShip) return;
        var parts = await Items.GetAsync(found.Values.Where(i => i.IsBundle).SelectMany(i => i.Parts!).Select(p => p.ItemId), ct);
        // A bundle leaves stock as its parts.
        var moves = doc.Lines.Where(l => l.ItemId is not null).SelectMany(l => found[l.ItemId!.Value] switch
        {
            { IsStock: true } => [(Item: l.ItemId!.Value, Qty: l.StockQty, l.BatchNo, l.Serials)],
            { IsBundle: true } b => b.Parts!.Where(p => parts[p.ItemId].IsStock).Select(p => (Item: p.ItemId, Qty: p.Qty * l.StockQty, BatchNo: (string?)null, Serials: (string?)null)),
            _ => []
        }).ToList();
        await stock.PrepareAsync(moves.Select(m => (m.Item, doc.WarehouseId!.Value)), ct);
        foreach (var m in moves)
            cost += await stock.IssueAsync(new("deliveries", doc.Id, doc.DocNo, doc.Date, m.Item, doc.WarehouseId!.Value, m.Qty, m.BatchNo, m.Serials, ReservedFor: doc.SourceType == "sales-orders" ? doc.SourceId : null), ct);
        // What the order set aside for these goods is not needed any more.
        if (doc.SourceType == "sales-orders" && doc.SourceId is { } orderId) foreach (var g in moves.GroupBy(m => m.Item)) await stock.ReleaseAsync(orderId, g.Key, g.Sum(m => m.Qty), ct);
        await ledger.PostAsync(new("deliveries", doc.Id, doc.DocNo, doc.Date, $"Delivery {doc.DocNo}", [new(AccountKeys.Cogs, cost), new(AccountKeys.Inventory, -cost)], doc.CostCenterId), ct);
    }

    protected override async Task CancelAsync(Delivery doc, CancellationToken ct)
    {
        var id = doc.Id;
        foreach (var w in await Db.Set<Warranty>().Where(w => w.DeliveryId == id).ToListAsync(ct)) w.Active = false;
        if (doc.Lines.Any(l => l.InvoicedQty != 0)) throw new BusinessRuleException($"{doc.DocNo} is already invoiced. Cancel the invoice first.");
        if (doc.Lines.Any(l => l.ReturnedQty != 0)) throw new BusinessRuleException($"{doc.DocNo} has returns. Cancel them first.");
        if (await OrderAsync(doc, ct) is { } order) TradeSupport.Advance(order, doc, -1, LineProgress.Fulfilled);
        await stock.ReverseAsync("deliveries", doc.Id, Today, ct);
        await ledger.ReverseAsync("deliveries", doc.Id, Today, ct);
    }
}

public sealed class SalesInvoiceHandler(ErpDbContext db, IItemCatalog items, ITaxCalculator tax, ILedger ledger, ISubledger subledger) : SalesHandler<SalesInvoice>(db, items, tax)
{
    private async Task AdvanceAsync(SalesInvoice doc, int sign, CancellationToken ct)
    {
        if (doc.SourceType == "sales-orders" && await Db.Set<SalesOrder>().FirstOrDefaultAsync(o => o.Id == doc.SourceId, ct) is { } order) TradeSupport.Advance(order, doc, sign, LineProgress.Invoiced);
        if (doc.SourceType != "deliveries" || await Db.Set<Delivery>().FirstOrDefaultAsync(d => d.Id == doc.SourceId, ct) is not { } delivery) return;
        TradeSupport.Advance(delivery, doc, sign, LineProgress.Invoiced);
        if (delivery.SourceType != "sales-orders" || await Db.Set<SalesOrder>().FirstOrDefaultAsync(o => o.Id == delivery.SourceId, ct) is not { } origin) return;
        // Also count it on the order, so the same goods cannot be invoiced again from there.
        foreach (var l in doc.Lines)
            if (origin.Lines.Find(o => o.Id == delivery.Lines.Find(d => d.Id == l.SourceLineId)?.SourceLineId) is { } o)
            {
                o.InvoicedQty += sign * l.Qty;
                if (o.InvoicedQty > o.Qty) throw new BusinessRuleException($"Line {l.LineNo}: {o.InvoicedQty:0.####} is more than the {o.Qty:0.####} on {origin.DocNo}.");
            }
    }

    /// <summary>Counts a use of the coupon, and refuses it when it is used up.</summary>
    private async Task UseCouponAsync(SalesInvoice doc, int step, CancellationToken ct)
    {
        if (doc.CouponCode is not { } coupon) return;
        var changed = step > 0
            ? await Db.Set<Promotion>().Where(p => p.CouponCode == coupon && (p.MaxUses == 0 || p.Used < p.MaxUses)).ExecuteUpdateAsync(u => u.SetProperty(p => p.Used, p => p.Used + 1), ct)
            : await Db.Set<Promotion>().Where(p => p.CouponCode == coupon && p.Used > 0).ExecuteUpdateAsync(u => u.SetProperty(p => p.Used, p => p.Used - 1), ct);
        if (changed == 0 && step > 0) throw new BusinessRuleException($"The coupon {coupon} is used up.");
    }

    protected override async Task PostAsync(SalesInvoice doc, CancellationToken ct)
    {
        await UseCouponAsync(doc, 1, ct);
        await AdvanceAsync(doc, 1, ct);
        var found = await Items.GetAsync(doc.Lines.Where(l => l.ItemId is not null).Select(l => l.ItemId!.Value), ct);
        var rate = doc.ExchangeRate;
        var lines = new List<PostingLine> { new(AccountKeys.Receivable, doc.Total * rate, null, doc.PartnerId), new(AccountKeys.VatOut, -doc.VatTotal * rate), new(AccountKeys.LuxuryTaxPayable, -doc.LuxuryTotal * rate) };
        string Revenue(TradeLine l) => l.ItemId is { } id && (found[id].IsStock || found[id].IsBundle) ? AccountKeys.Sales : AccountKeys.ServiceRevenue;
        lines.AddRange(doc.Lines.Select(l => new PostingLine(l.DeferMonths > 0 ? AccountKeys.DeferredRevenue : Revenue(l), -l.LineTotal * rate)));
        await ledger.PostAsync(new("sales-invoices", doc.Id, doc.DocNo, doc.Date, $"Sales invoice {doc.DocNo}", lines, doc.CostCenterId), ct);
        // Revenue paid for in advance, such as a year of a subscription, counts month by month.
        await Deferrals.PostAsync(ledger, "sales-invoices", doc.Id, doc.DocNo, doc.Date, doc.Lines.Where(l => l.DeferMonths > 0).Select(l => (Revenue(l), -l.LineTotal * rate, l.DeferMonths)), AccountKeys.DeferredRevenue, doc.CostCenterId, ct);
        var term = await PaymentTerms.OfAsync(Db, doc, ct);
        await subledger.OpenAsync(new(OpenItemKind.Receivable, doc.PartnerId, "sales-invoices", doc.Id, doc.DocNo, doc.Date, doc.DueDate ?? doc.Date, doc.Currency, rate, doc.Total, term?.Split(doc.Date, doc.Total, Money.Decimals(doc.Currency))), ct);
    }

    protected override async Task CancelAsync(SalesInvoice doc, CancellationToken ct)
    {
        if (doc.Credited != 0) throw new BusinessRuleException($"{doc.DocNo} has credit notes. Cancel them first.");
        if (doc.CommissionRunId is not null) throw new BusinessRuleException($"Commission was booked over {doc.DocNo}. Cancel the commission run first, or make a credit note.");
        await subledger.VoidAsync("sales-invoices", doc.Id, ct);
        await UseCouponAsync(doc, -1, ct);
        await AdvanceAsync(doc, -1, ct);
        await ledger.ReverseAsync("sales-invoices", doc.Id, Today, ct);
    }
}
