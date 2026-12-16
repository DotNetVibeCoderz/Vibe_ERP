using BagusErp.Abstractions;
using BagusErp.Inventory.Contracts;
using BagusErp.Inventory.Domain;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Platform;
using Microsoft.EntityFrameworkCore;

namespace BagusErp.Inventory.Application;

public sealed class StockLedger(ErpDbContext db, ErpContext ctx) : IStockLedger
{
    private string? _currency;

    /// <summary>Takes the row lock on the balance. The lock is held until the transaction ends, so the values read here cannot go stale.</summary>
    private async Task<(Item Item, StockBalance Balance)> LockAsync(Guid itemId, Guid warehouseId, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is null) throw new InvalidOperationException("Stock movements need the document's transaction.");
        var item = await db.Set<Item>().AsNoTracking().FirstOrDefaultAsync(i => i.Id == itemId, ct) ?? throw new ValidationException("The item was not found.");
        if (item.Type != ItemType.Stock) throw new ValidationException($"{item.Code} is not a stock item.");
        if (_currency is null)
        {
            var company = ctx.CompanyId;
            _currency = await db.Set<Company>().Where(c => c.Id == company).Select(c => c.Currency).FirstAsync(ct);
        }
        var row = db.Set<StockBalance>().Where(b => b.ItemId == itemId && b.WarehouseId == warehouseId);
        if (await row.ExecuteUpdateAsync(s => s.SetProperty(x => x.LockCount, x => x.LockCount + 1), ct) == 0)
        {
            if (!await db.Set<Warehouse>().AnyAsync(w => w.Id == warehouseId, ct)) throw new ValidationException("The warehouse was not found.");
            var created = new StockBalance { CompanyId = ctx.CompanyId, ItemId = itemId, WarehouseId = warehouseId };
            db.Add(created);
            await db.SaveChangesAsync(ct);
            return (item, created);
        }
        return (item, await row.SingleAsync(ct));
    }

    public async Task ReceiveAsync(StockRequest r, decimal value, CancellationToken ct = default)
    {
        Check(r);
        if (value < 0) throw new ValidationException("The stock value cannot be negative.");
        var (item, balance) = await LockAsync(r.ItemId, r.WarehouseId, ct);
        if (item.TrackBatch && string.IsNullOrWhiteSpace(r.BatchNo)) throw new ValidationException($"{item.Code} needs a batch number.");
        value = Money.RoundFor(value, _currency!);
        var move = Add(r, r.Qty, value, null);
        Receive(item, balance, move, r.Qty, value);
        await db.SaveChangesAsync(ct);
    }

    private void Receive(Item item, StockBalance b, StockMove move, decimal qty, decimal value)
    {
        b.Qty += qty;
        b.Value += value;
        if (item.Costing == CostingMethod.Fifo)
            db.Add(new StockLayer { CompanyId = b.CompanyId, ItemId = item.Id, WarehouseId = b.WarehouseId, MoveId = move.Id, Qty = qty, Remaining = qty, RemainingValue = value });
    }

    public async Task<decimal> IssueAsync(StockRequest r, CancellationToken ct = default)
    {
        Check(r);
        var (item, balance) = await LockAsync(r.ItemId, r.WarehouseId, ct);
        if (balance.Qty < r.Qty) throw new BusinessRuleException($"{item.Code} {item.Name}: {balance.Qty:0.####} in stock, {r.Qty:0.####} needed.");
        if (item.TrackBatch) await CheckBatchAsync(item, r, ct);
        decimal value;
        if (r.Qty == balance.Qty) value = balance.Value; // the last unit takes the rounding remainder
        else if (item.Costing == CostingMethod.Average) value = Money.RoundFor(balance.Value * r.Qty / balance.Qty, _currency!);
        else value = 0;
        if (item.Costing == CostingMethod.Fifo) value = await ConsumeLayersAsync(r, ct);
        balance.Qty -= r.Qty;
        balance.Value -= value;
        Add(r, -r.Qty, -value, null);
        await db.SaveChangesAsync(ct);
        return value;
    }

    private async Task<decimal> ConsumeLayersAsync(StockRequest r, CancellationToken ct)
    {
        var left = r.Qty;
        var value = 0m;
        foreach (var l in await db.Set<StockLayer>().Where(l => l.ItemId == r.ItemId && l.WarehouseId == r.WarehouseId && l.Remaining > 0).OrderBy(l => l.Id).ToListAsync(ct))
        {
            if (left == 0) break;
            var take = Math.Min(left, l.Remaining);
            var part = take == l.Remaining ? l.RemainingValue : Money.RoundFor(l.RemainingValue * take / l.Remaining, _currency!);
            l.Remaining -= take;
            l.RemainingValue -= part;
            left -= take;
            value += part;
        }
        return left == 0 ? value : throw new BusinessRuleException("The cost layers do not cover the stock. Run a stock count.");
    }

    private async Task CheckBatchAsync(Item item, StockRequest r, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(r.BatchNo)) throw new ValidationException($"{item.Code} needs a batch number.");
        var available = await db.Set<StockMove>().Where(m => m.ItemId == r.ItemId && m.WarehouseId == r.WarehouseId && m.BatchNo == r.BatchNo).SumAsync(m => m.Qty, ct);
        if (available < r.Qty) throw new BusinessRuleException($"{item.Code} batch {r.BatchNo}: {available:0.####} in stock, {r.Qty:0.####} needed.");
    }

    public async Task ReverseAsync(string sourceType, Guid sourceId, DateOnly date, CancellationToken ct = default)
    {
        var moves = await db.Set<StockMove>().AsNoTracking().Where(m => m.SourceType == sourceType && m.SourceId == sourceId).ToListAsync(ct);
        var done = moves.Where(m => m.ReversalOfId is not null).Select(m => m.ReversalOfId).ToHashSet();
        // Put issued stock back before removing received stock, so a cancelled transfer or work order does not run short.
        foreach (var m in moves.Where(m => m.ReversalOfId is null && !done.Contains(m.Id)).OrderBy(m => m.Qty))
        {
            var (item, b) = await LockAsync(m.ItemId, m.WarehouseId, ct);
            var r = new StockRequest(m.SourceType, m.SourceId, m.SourceNo, date < m.Date ? m.Date : date, m.ItemId, m.WarehouseId, Math.Abs(m.Qty), m.BatchNo);
            var reversal = Add(r, -m.Qty, -m.Value, m.Id);
            if (m.Qty < 0) Receive(item, b, reversal, -m.Qty, -m.Value);
            else
            {
                // The journal is reversed at the original value, so the stock must still be able to give up exactly that value.
                b.Qty -= m.Qty;
                b.Value -= m.Value;
                var layer = item.Costing == CostingMethod.Fifo ? await db.Set<StockLayer>().FirstOrDefaultAsync(l => l.MoveId == m.Id, ct) : null;
                if (b.Qty < 0 || b.Value < 0 || (b.Qty == 0 && b.Value != 0) || (layer is not null && layer.Remaining != layer.Qty))
                    throw new BusinessRuleException($"{item.Code} from {m.SourceNo} has already been used. Adjust the stock instead of cancelling.");
                if (layer is not null) layer.Remaining = layer.RemainingValue = 0;
            }
            await db.SaveChangesAsync(ct);
        }
    }

    private static void Check(StockRequest r) { if (r.Qty <= 0) throw new ValidationException("Quantity must be greater than zero."); }

    private StockMove Add(StockRequest r, decimal qty, decimal value, Guid? reversalOf)
    {
        var m = new StockMove
        {
            CompanyId = ctx.CompanyId, Date = r.Date, ItemId = r.ItemId, WarehouseId = r.WarehouseId, BatchNo = string.IsNullOrWhiteSpace(r.BatchNo) ? null : r.BatchNo,
            Qty = qty, Value = value, SourceType = r.SourceType, SourceId = r.SourceId, SourceNo = r.SourceNo, ReversalOfId = reversalOf
        };
        db.Add(m);
        return m;
    }
}
