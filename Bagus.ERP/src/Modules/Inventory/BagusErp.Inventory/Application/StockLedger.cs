using BagusErp.Abstractions;
using BagusErp.Inventory.Contracts;
using BagusErp.Inventory.Domain;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Platform;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage;
using System.Text;

namespace BagusErp.Inventory.Application;

public sealed class StockLedger(ErpDbContext db, ErpContext ctx) : IStockLedger
{
    private string? _currency;

    private readonly Dictionary<(Guid Item, Guid Warehouse), (Item Item, StockBalance Balance)> _locked = [];
    private readonly HashSet<Guid> _unsaved = [];
    private Guid _transaction;

    /// <summary>
    /// Takes the row locks on the balances. They are held until the transaction ends, so the values read here cannot go stale and later lines reuse them.
    /// Locks are always taken in the same order, otherwise two documents that share items could wait for each other.
    /// </summary>
    public async Task PrepareAsync(IEnumerable<(Guid ItemId, Guid WarehouseId)> places, CancellationToken ct = default)
    {
        var tx = db.Database.CurrentTransaction?.TransactionId ?? throw new InvalidOperationException("Stock movements need the document's transaction.");
        if (tx != _transaction) { _locked.Clear(); _unsaved.Clear(); _transaction = tx; }
        // A rolled back savepoint releases the locks and clears the change tracker.
        var open = places.Distinct().Where(p => !_locked.TryGetValue(p, out var l) || db.Entry(l.Balance).State == EntityState.Detached).OrderBy(p => p.ItemId).ThenBy(p => p.WarehouseId).ToArray();
        if (open.Length == 0) return;
        if (db.ChangeTracker.HasChanges()) await db.SaveChangesAsync(ct); // before the locks, not while others wait for them
        _currency ??= await db.Set<Company>().Where(c => c.Id == ctx.CompanyId).Select(c => c.Currency).FirstAsync(ct);

        foreach (var part in open.Chunk(500))
        {
            Guid[] itemIds = [.. part.Select(p => p.ItemId).Distinct()], warehouseIds = [.. part.Select(p => p.WarehouseId).Distinct()];
            var items = await db.Set<Item>().AsNoTracking().Where(i => itemIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, ct);
            foreach (var id in itemIds)
            {
                if (!items.TryGetValue(id, out var item)) throw new ValidationException("The item was not found.");
                if (item.Type != ItemType.Stock) throw new ValidationException($"{item.Code} is not a stock item.");
            }
            var rows = db.Set<StockBalance>().Where(b => itemIds.Contains(b.ItemId) && warehouseIds.Contains(b.WarehouseId));
            var ids = (await rows.Select(b => new { b.Id, b.ItemId, b.WarehouseId }).ToListAsync(ct)).ToDictionary(b => (b.ItemId, b.WarehouseId), b => b.Id);
            Guid[] found = [.. part.Where(ids.ContainsKey).Select(p => ids[p])];
            Array.Sort(found);
            await LockAsync(found, ct);
            foreach (var b in await db.Set<StockBalance>().Where(b => found.Contains(b.Id)).ToListAsync(ct)) _locked[(b.ItemId, b.WarehouseId)] = (items[b.ItemId], b);

            foreach (var p in part.Where(p => !ids.ContainsKey(p)))
            {
                if (!await db.Set<Warehouse>().AnyAsync(w => w.Id == p.WarehouseId, ct)) throw new ValidationException("The warehouse was not found.");
                var created = new StockBalance { CompanyId = ctx.CompanyId, ItemId = p.ItemId, WarehouseId = p.WarehouseId };
                db.Add(created);
                await db.SaveChangesAsync(ct);
                _locked[p] = (items[p.ItemId], created);
            }
        }
    }

    /// <summary>One UPDATE per row, sent as one command: a single UPDATE for all rows would lock them in an order the database chooses.</summary>
    private async Task LockAsync(Guid[] ids, CancellationToken ct)
    {
        if (ids.Length == 0) return;
        var type = db.Model.FindEntityType(typeof(StockBalance))!;
        var table = StoreObjectIdentifier.Table(type.GetTableName()!, type.GetSchema());
        var key = type.FindProperty(nameof(StockBalance.Id))!;
        var sql = db.GetService<ISqlGenerationHelper>();
        string id = sql.DelimitIdentifier(key.GetColumnName(table)!), count = sql.DelimitIdentifier(type.FindProperty(nameof(StockBalance.LockCount))!.GetColumnName(table)!);
        var update = $"UPDATE {sql.DelimitIdentifier(table.Name, table.Schema)} SET {count} = {count} + 1 WHERE {id} = ";
        await using var command = db.Database.GetDbConnection().CreateCommand();
        command.Transaction = db.Database.CurrentTransaction!.GetDbTransaction();
        command.CommandTimeout = db.Database.GetCommandTimeout() ?? command.CommandTimeout;
        // PostgreSQL, MySQL and MariaDB lock rows after sorting them: one statement, and no dead rows or row writes as an UPDATE leaves.
        var forUpdate = db.Database.ProviderName!.Contains("PostgreSQL") || db.Database.ProviderName.Contains("MySql", StringComparison.OrdinalIgnoreCase);
        var text = new StringBuilder();
        for (var i = 0; i < ids.Length; i++)
        {
            if (forUpdate) text.Append(i == 0 ? $"SELECT {id} FROM {sql.DelimitIdentifier(table.Name, table.Schema)} WHERE {id} IN (" : ", ").Append("@p").Append(i);
            else text.Append(update).Append("@p").Append(i).Append(";\n");
            command.Parameters.Add(key.GetRelationalTypeMapping().CreateParameter(command, "@p" + i, ids[i]));
        }
        if (forUpdate) text.Append($") ORDER BY {id} FOR UPDATE");
        command.CommandText = text.ToString();
        await command.ExecuteNonQueryAsync(ct);
    }

    private async Task<(Item Item, StockBalance Balance)> LockAsync(Guid itemId, Guid warehouseId, CancellationToken ct)
    {
        await PrepareAsync([(itemId, warehouseId)], ct);
        return _locked[(itemId, warehouseId)];
    }

    /// <summary>Lines are saved together with the document. Queries on layers and batches need the earlier lines of the same item first.</summary>
    private async Task FlushAsync(Guid itemId, CancellationToken ct)
    {
        if (!_unsaved.Contains(itemId)) return;
        await db.SaveChangesAsync(ct);
        _unsaved.Clear();
    }

    public async Task ReceiveAsync(StockRequest r, decimal value, CancellationToken ct = default)
    {
        Check(r);
        if (value < 0) throw new ValidationException("The stock value cannot be negative.");
        var (item, balance) = await LockAsync(r.ItemId, r.WarehouseId, ct);
        if (item.TrackBatch && string.IsNullOrWhiteSpace(r.BatchNo)) throw new ValidationException($"{item.Code} needs a batch number.");
        if (item.TrackBatch) await RecordBatchAsync(item, r, ct);
        value = Money.RoundFor(value, _currency!);
        var move = Add(r, r.Qty, value, null);
        Receive(item, balance, move, r.Qty, value);
        if (item.TrackSerial) await MoveSerialsAsync(item, move, r.Serials, ct);
    }

    private void Receive(Item item, StockBalance b, StockMove move, decimal qty, decimal value)
    {
        b.Qty += qty;
        b.Value += value;
        if (item.Costing == CostingMethod.Fifo)
            db.Add(new StockLayer { CompanyId = b.CompanyId, ItemId = item.Id, WarehouseId = b.WarehouseId, MoveId = move.Id, Qty = qty, Remaining = qty, RemainingValue = value });
    }

    private async Task RecordBatchAsync(Item item, StockRequest r, CancellationToken ct)
    {
        var (id, no) = (item.Id, r.BatchNo!.Trim());
        var batch = await db.Set<Batch>().FirstOrDefaultAsync(b => b.ItemId == id && b.BatchNo == no, ct);
        if (batch is null) db.Add(new Batch { Code = $"{item.Code}/{no}", Name = $"{item.Name} {no}", ItemId = id, BatchNo = no, ExpiresOn = r.ExpiresOn, ReceivedOn = r.Date });
        else if (r.ExpiresOn is { } date && batch.ExpiresOn != date)
        {
            if (batch.ExpiresOn is not null) throw new BusinessRuleException($"Batch {no} of {item.Code} expires on {batch.ExpiresOn:dd MMM yyyy}, not on {date:dd MMM yyyy}.");
            batch.ExpiresOn = date;
        }
    }

    /// <summary>Sales may not take an expired batch; counts, transfers and returns to the supplier may.</summary>
    private static bool Sale(StockRequest r) => r.SourceType is "deliveries" or "work-orders";

    public async Task<decimal> IssueAsync(StockRequest r, CancellationToken ct = default)
    {
        Check(r);
        var (item, balance) = await LockAsync(r.ItemId, r.WarehouseId, ct);
        if (item.TrackBatch && string.IsNullOrWhiteSpace(r.BatchNo))
        {
            // First expired, first out: whole batches in the order they expire, the last one partly.
            await FlushAsync(item.Id, ct);
            var (itemId, warehouse, today) = (r.ItemId, r.WarehouseId, r.Date);
            var stock = await db.Set<StockMove>().Where(m => m.ItemId == itemId && m.WarehouseId == warehouse && m.BatchNo != null).GroupBy(m => m.BatchNo!).Select(g => new { Batch = g.Key, Qty = g.Sum(m => m.Qty) }).Where(x => x.Qty > 0).ToListAsync(ct);
            var expiry = await db.Set<Batch>().Where(b => b.ItemId == itemId).ToDictionaryAsync(b => b.BatchNo, b => b.ExpiresOn, ct);
            var usable = stock.Select(s => (s.Batch, s.Qty, Expires: expiry.GetValueOrDefault(s.Batch))).Where(s => !Sale(r) || s.Expires is null || s.Expires >= today).OrderBy(s => s.Expires ?? DateOnly.MaxValue).ThenBy(s => s.Batch).ToList();
            if (usable.Sum(s => s.Qty) < r.Qty) throw new BusinessRuleException($"{item.Code} {item.Name}: {usable.Sum(s => s.Qty):0.####} usable in stock, {r.Qty:0.####} needed.");
            decimal left = r.Qty, total = 0;
            foreach (var s in usable)
            {
                if (left <= 0) break;
                var take = Math.Min(left, s.Qty);
                total += await IssueAsync(r with { Qty = take, BatchNo = s.Batch }, ct);
                left -= take;
            }
            return total;
        }
        // Stock set aside for other orders is not there for this issue.
        var (resItem, resWarehouse, mine) = (r.ItemId, r.WarehouseId, r.ReservedFor);
        var others = await db.Set<StockReservation>().Where(x => x.ItemId == resItem && x.WarehouseId == resWarehouse && x.OrderId != mine).SumAsync(x => x.Qty, ct);
        if (others > 0 && balance.Qty - others < r.Qty) throw new BusinessRuleException($"{item.Code} {item.Name}: {balance.Qty - others:0.####} free in stock, {others:0.####} reserved for orders, {r.Qty:0.####} needed.");
        if (item.TrackBatch && Sale(r) && await db.Set<Batch>().Where(b => b.ItemId == item.Id && b.BatchNo == r.BatchNo).Select(b => b.ExpiresOn).FirstOrDefaultAsync(ct) is { } expired && expired < r.Date)
            throw new BusinessRuleException($"Batch {r.BatchNo} of {item.Code} expired on {expired:dd MMM yyyy}.");
        if (balance.Qty < r.Qty) throw new BusinessRuleException($"{item.Code} {item.Name}: {balance.Qty:0.####} in stock, {r.Qty:0.####} needed.");
        if (item.TrackBatch || item.Costing == CostingMethod.Fifo) await FlushAsync(item.Id, ct);
        if (item.TrackBatch) await CheckBatchAsync(item, r, ct);
        decimal value;
        if (r.Qty == balance.Qty) value = balance.Value; // the last unit takes the rounding remainder
        else if (item.Costing == CostingMethod.Average) value = Money.RoundFor(balance.Value * r.Qty / balance.Qty, _currency!);
        else value = 0;
        if (item.Costing == CostingMethod.Fifo) value = await ConsumeLayersAsync(r, ct);
        balance.Qty -= r.Qty;
        balance.Value -= value;
        var move = Add(r, -r.Qty, -value, null);
        if (item.TrackSerial) await MoveSerialsAsync(item, move, r.Serials, ct);
        return value;
    }

    /// <summary>Puts the units in the warehouse of the movement, or takes them out of it.</summary>
    private async Task MoveSerialsAsync(Item item, StockMove move, string? text, CancellationToken ct)
    {
        var serials = SerialText.Parse(text);
        if (serials.Count != Math.Abs(move.Qty)) throw new ValidationException($"{item.Code} needs {Math.Abs(move.Qty):0.####} serial numbers, {serials.Count} were entered.");
        var known = await db.Set<SerialNumber>().Where(s => s.ItemId == item.Id && serials.Contains(s.Serial)).ToDictionaryAsync(s => s.Serial, ct);
        foreach (var serial in serials)
        {
            var s = known.GetValueOrDefault(serial);
            if (move.Qty > 0)
            {
                if (s?.WarehouseId is not null) throw new BusinessRuleException($"{item.Code} {serial} is already in stock.");
                if (s is null)
                {
                    var code = $"{item.Code}/{serial}";
                    if (code.Length > 64) throw new ValidationException($"The serial number {serial} is too long.");
                    db.Add(s = new SerialNumber { CompanyId = move.CompanyId, Code = code, Name = item.Name, Serial = serial, ItemId = item.Id, ReceivedNo = move.SourceNo, ReceivedOn = move.Date });
                }
                s.WarehouseId = move.WarehouseId;
            }
            else
            {
                if (s?.WarehouseId != move.WarehouseId) throw new BusinessRuleException($"{item.Code} {serial} is not in this warehouse.");
                s.WarehouseId = null;
            }
            (s.LastNo, s.LastOn) = (move.SourceNo, move.Date);
        }
        move.Serials = string.Join('\n', serials);
        await db.SaveChangesAsync(ct); // the next line may name the same unit
    }

    public async Task<decimal> AddCostAsync(StockRequest r, string receiptType, Guid receiptId, decimal value, CancellationToken ct = default)
    {
        if (value <= 0) throw new ValidationException("The amount is not valid.");
        var (item, b) = await LockAsync(r.ItemId, r.WarehouseId, ct);
        await FlushAsync(item.Id, ct);
        var all = await db.Set<StockMove>().AsNoTracking().Where(m => m.SourceType == receiptType && m.SourceId == receiptId && m.ItemId == r.ItemId && m.WarehouseId == r.WarehouseId && m.Qty != 0).ToListAsync(ct);
        var reversed = all.Where(m => m.ReversalOfId is not null).Select(m => m.ReversalOfId).ToHashSet();
        var receipts = all.Where(m => m.Qty > 0 && m.ReversalOfId is null && !reversed.Contains(m.Id)).OrderBy(m => m.Id).ToList();
        var total = receipts.Sum(m => m.Qty);
        if (total == 0) throw new BusinessRuleException($"{item.Code} was not received with this document.");
        decimal given = 0, kept = 0, before = 0;
        var left = b.Qty;
        foreach (var m in receipts)
        {
            // Running totals, so the parts add up to exactly the whole.
            var share = Money.RoundFor(value * (before + m.Qty) / total, _currency!) - given;
            before += m.Qty;
            given += share;
            var layer = item.Costing == CostingMethod.Fifo ? await db.Set<StockLayer>().FirstAsync(l => l.MoveId == m.Id, ct) : null;
            // With a moving average nobody knows which units are left; as many as there are in stock can be of this receipt.
            var present = layer?.Remaining ?? Math.Min(left, m.Qty);
            left -= layer is null ? present : 0;
            var part = Money.RoundFor(share * present / m.Qty, _currency!);
            if (part == 0) continue;
            b.Value += part;
            if (layer is not null) layer.RemainingValue += part;
            var move = Add(r with { Qty = 0 }, 0, part, null);
            (move.AdjustsMoveId, move.AdjustedQty) = (m.Id, present);
            kept += part;
        }
        return kept;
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

    public async Task<decimal> ReserveAsync(Guid orderId, string orderNo, Guid itemId, Guid warehouseId, decimal qty, CancellationToken ct = default)
    {
        if (qty <= 0) return 0;
        var (_, balance) = await LockAsync(itemId, warehouseId, ct);
        var taken = await db.Set<StockReservation>().Where(x => x.ItemId == itemId && x.WarehouseId == warehouseId).SumAsync(x => x.Qty, ct);
        var reserve = Math.Min(qty, Math.Max(0, balance.Qty - taken));
        if (reserve > 0) db.Add(new StockReservation { CompanyId = ctx.CompanyId, OrderId = orderId, OrderNo = orderNo, ItemId = itemId, WarehouseId = warehouseId, Qty = reserve });
        await db.SaveChangesAsync(ct);
        return reserve;
    }

    public async Task ReleaseAsync(Guid orderId, Guid? itemId = null, decimal? qty = null, CancellationToken ct = default)
    {
        var rows = await db.Set<StockReservation>().Where(x => x.OrderId == orderId && (itemId == null || x.ItemId == itemId)).OrderBy(x => x.Id).ToListAsync(ct);
        var left = qty ?? decimal.MaxValue;
        foreach (var x in rows)
        {
            if (left <= 0) break;
            var take = Math.Min(left, x.Qty);
            x.Qty -= take;
            left -= take;
            if (x.Qty == 0) db.Remove(x);
        }
        await db.SaveChangesAsync(ct);
    }

    public async Task ReverseAsync(string sourceType, Guid sourceId, DateOnly date, CancellationToken ct = default)
    {
        var moves = await db.Set<StockMove>().AsNoTracking().Where(m => m.SourceType == sourceType && m.SourceId == sourceId).ToListAsync(ct);
        var done = moves.Where(m => m.ReversalOfId is not null).Select(m => m.ReversalOfId).ToHashSet();
        await PrepareAsync(moves.Select(m => (m.ItemId, m.WarehouseId)), ct);
        var units = new List<(Item Item, StockMove Move, string Serials)>();
        // Put issued stock back before removing received stock, so a cancelled transfer or work order does not run short.
        foreach (var m in moves.Where(m => m.ReversalOfId is null && !done.Contains(m.Id)).OrderBy(m => m.Qty))
        {
            var (item, b) = await LockAsync(m.ItemId, m.WarehouseId, ct);
            var r = new StockRequest(m.SourceType, m.SourceId, m.SourceNo, date < m.Date ? m.Date : date, m.ItemId, m.WarehouseId, Math.Abs(m.Qty), m.BatchNo);
            var reversal = Add(r, -m.Qty, -m.Value, m.Id);
            if (m.Serials is not null) units.Add((item, reversal, m.Serials));
            if (m.Qty < 0) Receive(item, b, reversal, -m.Qty, -m.Value);
            else
            {
                // The journal is reversed at the original value, so the stock must still be able to give up exactly that value.
                b.Qty -= m.Qty;
                b.Value -= m.Value;
                var origin = m.AdjustsMoveId ?? m.Id;
                var layer = item.Costing == CostingMethod.Fifo ? await db.Set<StockLayer>().FirstOrDefaultAsync(l => l.MoveId == origin, ct) : null;
                if (b.Qty < 0 || b.Value < 0 || (b.Qty == 0 && b.Value != 0) || (layer is not null && layer.Remaining != (m.AdjustsMoveId is null ? layer.Qty : m.AdjustedQty)))
                    throw new BusinessRuleException($"{item.Code} from {m.SourceNo} has already been used. Adjust the stock instead of cancelling.");
                if (layer is null) continue;
                if (m.AdjustsMoveId is null) layer.Remaining = layer.RemainingValue = 0; else layer.RemainingValue -= m.Value;
            }
        }
        // For single units it is the other way round: a unit has to leave one warehouse before it can be in the other.
        foreach (var (item, move, serials) in units.OrderBy(u => u.Move.Qty)) await MoveSerialsAsync(item, move, serials, ct);
        await db.SaveChangesAsync(ct);
        _unsaved.Clear();
    }

    public async Task<(decimal Qty, decimal Value)> MovedAsync(string sourceType, Guid sourceId, Guid itemId, CancellationToken ct = default)
    {
        await FlushAsync(itemId, ct);
        var moves = await db.Set<StockMove>().AsNoTracking().Where(m => m.SourceType == sourceType && m.SourceId == sourceId && m.ItemId == itemId).Select(m => new { m.Qty, m.Value }).ToListAsync(ct);
        return (moves.Sum(m => m.Qty), moves.Sum(m => m.Value));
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
        _unsaved.Add(r.ItemId);
        return m;
    }
}
