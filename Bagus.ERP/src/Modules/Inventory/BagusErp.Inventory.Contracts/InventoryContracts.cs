namespace BagusErp.Inventory.Contracts;

public sealed record ItemInfo(Guid Id, string Code, string Name, bool IsStock, decimal SalesPrice, decimal PurchasePrice, string? TaxCode,
    string Uom, bool IsManufactured, decimal ReorderPoint, decimal ReorderQty, int LeadTimeDays, string? Barcode, string? Category = null, IReadOnlyList<ItemPart>? Parts = null, IReadOnlyDictionary<string, decimal>? Units = null)
{
    /// <summary>Base units in one of the given unit; empty means the base unit. Throws for a unit the item does not have.</summary>
    public decimal Factor(string? unit) =>
        string.IsNullOrWhiteSpace(unit) || unit.Equals(Uom, StringComparison.OrdinalIgnoreCase) ? 1
        : Units?.FirstOrDefault(u => u.Key.Equals(unit.Trim(), StringComparison.OrdinalIgnoreCase)) is { Key: not null } u ? u.Value
        : throw new Abstractions.ValidationException($"{Code} has no unit {unit}.");

    /// <summary>Sold as one item; delivering it takes its parts out of stock.</summary>
    public bool IsBundle => Parts is { Count: > 0 };
}

public sealed record ItemPart(Guid ItemId, decimal Qty);

public interface IItemCatalog
{
    Task<IReadOnlyDictionary<Guid, ItemInfo>> GetAsync(IEnumerable<Guid> ids, CancellationToken ct = default);
    Task<IReadOnlyList<ItemInfo>> SearchAsync(string? text, int take, CancellationToken ct = default);
}

/// <param name="BatchNo">On an issue of an item with batches it may be empty: the batches that expire first are taken.</param>
/// <param name="ExpiresOn">On a receipt: when the batch expires.</param>
public sealed record StockRequest(string SourceType, Guid SourceId, string SourceNo, DateOnly Date, Guid ItemId, Guid WarehouseId, decimal Qty, string? BatchNo = null, string? Serials = null, DateOnly? ExpiresOn = null);

/// <summary>Stock ledger. Each call locks the item/warehouse balance, so it must run inside the document's transaction.</summary>
public interface IStockLedger
{
    /// <summary>Locks the balances a document will move, in one step. Optional, but call it first when a document has more than a few lines: it shortens the time others wait.</summary>
    Task PrepareAsync(IEnumerable<(Guid ItemId, Guid WarehouseId)> places, CancellationToken ct = default);
    /// <summary>Adds stock with the given total value in base currency.</summary>
    Task ReceiveAsync(StockRequest request, decimal value, CancellationToken ct = default);
    /// <summary>Removes stock and returns its cost (moving average or FIFO). Never lets stock go negative.</summary>
    Task<decimal> IssueAsync(StockRequest request, CancellationToken ct = default);
    /// <summary>
    /// Adds cost to goods that a source received earlier, such as freight and duty. Returns the part that went to goods still in stock; the rest
    /// belongs to goods that have been sold or used.
    /// </summary>
    Task<decimal> AddCostAsync(StockRequest request, string receiptType, Guid receiptId, decimal value, CancellationToken ct = default);
    /// <summary>Net quantity and value a source moved for one item. Both are negative for a delivery.</summary>
    Task<(decimal Qty, decimal Value)> MovedAsync(string sourceType, Guid sourceId, Guid itemId, CancellationToken ct = default);
    /// <summary>Writes opposite movements for everything the source moved.</summary>
    Task ReverseAsync(string sourceType, Guid sourceId, DateOnly date, CancellationToken ct = default);
}

public sealed record StockLevel(Guid ItemId, string Code, string Name, Guid WarehouseId, string Warehouse, decimal Qty, decimal Value, decimal ReorderPoint);

public interface IStockQueries
{
    Task<IReadOnlyList<StockLevel>> LevelsAsync(Guid? warehouseId = null, CancellationToken ct = default);
    /// <summary>Monthly quantity issued per item, oldest first.</summary>
    Task<IReadOnlyList<(DateOnly Month, decimal Qty)>> MonthlyUsageAsync(Guid itemId, int months, CancellationToken ct = default);
}
