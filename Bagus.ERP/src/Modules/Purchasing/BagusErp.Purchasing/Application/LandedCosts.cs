using BagusErp.Abstractions;
using BagusErp.Finance.Contracts;
using BagusErp.Inventory.Contracts;
using BagusErp.Kernel.Data;
using BagusErp.Purchasing.Domain;
using Microsoft.EntityFrameworkCore;

namespace BagusErp.Purchasing.Application;

public sealed class LandedCostHandler(ErpDbContext db, IItemCatalog items, IStockLedger stock, ILedger ledger) : DocumentHandler<LandedCost>
{
    private const string Type = "landed-costs";

    private async Task<(GoodsReceipt Receipt, List<(Guid ItemId, decimal Weight)> Goods)> GoodsAsync(LandedCost doc, CancellationToken ct)
    {
        var r = await db.Set<GoodsReceipt>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == doc.ReceiptId, ct) ?? throw new ValidationException("The goods receipt was not found.");
        if (r.Status != DocumentStatus.Posted) throw new BusinessRuleException($"{r.DocNo} is not posted.");
        var found = await items.GetAsync(r.Lines.Select(l => l.ItemId).OfType<Guid>(), ct);
        var goods = r.Lines.Where(l => l.ItemId is { } id && found[id].IsStock).GroupBy(l => l.ItemId!.Value).Select(g => (g.Key, Weight: g.Sum(l => doc.ShareBy == CostShare.Quantity ? l.StockQty : l.Cost))).ToList();
        if (goods.Sum(g => g.Weight) <= 0) throw new BusinessRuleException($"{r.DocNo} has no goods to add cost to.");
        return (r, goods);
    }

    protected override Task BeforeSaveAsync(LandedCost doc, CancellationToken ct)
    {
        if (doc.Lines.Any(l => l.Amount <= 0)) throw new ValidationException("The amount is not valid.");
        doc.Total = doc.Lines.Sum(l => l.Amount);
        return Task.CompletedTask;
    }

    protected override Task ValidateAsync(LandedCost doc, CancellationToken ct) => doc.Lines.Count == 0 ? throw new ValidationException("Add at least one line.") : GoodsAsync(doc, ct);

    protected override async Task PostAsync(LandedCost doc, CancellationToken ct)
    {
        var (receipt, goods) = await GoodsAsync(doc, ct);
        var warehouse = receipt.WarehouseId!.Value;
        await stock.PrepareAsync(goods.Select(g => (g.ItemId, warehouse)), ct);
        decimal weight = goods.Sum(g => g.Weight), seen = 0, given = 0;
        doc.ToStock = 0;
        foreach (var (item, w) in goods)
        {
            seen += w;
            var share = Money.Round(doc.Total * seen / weight, 0) - given;
            if (seen == weight) share = doc.Total - given;
            given += share;
            if (share > 0) doc.ToStock += await stock.AddCostAsync(new(Type, doc.Id, doc.DocNo, doc.Date, item, warehouse, 0), "goods-receipts", receipt.Id, share, ct);
        }
        var lines = doc.Lines.Select(l => new PostingLine(l.AccountId is null ? AccountKeys.Expense : "", -l.Amount, l.Description, null, l.AccountId)).ToList();
        lines.Add(new(AccountKeys.Inventory, doc.ToStock));
        lines.Add(new(AccountKeys.Cogs, doc.Total - doc.ToStock));
        await ledger.PostAsync(new(Type, doc.Id, doc.DocNo, doc.Date, $"Landed cost {doc.DocNo} for {receipt.DocNo}", lines, receipt.CostCenterId), ct);
    }

    protected override async Task CancelAsync(LandedCost doc, CancellationToken ct)
    {
        await stock.ReverseAsync(Type, doc.Id, db.Today, ct);
        await ledger.ReverseAsync(Type, doc.Id, db.Today, ct);
    }
}
