using System.ComponentModel.DataAnnotations;
using BagusErp.Abstractions;
using BagusErp.Inventory.Contracts;

namespace BagusErp.Inventory.Application;

public sealed record StockQuestion([Required] string ItemCode);
public sealed record WarehouseQty(string Warehouse, decimal Qty);
public sealed record StockAnswer(string Item, decimal Qty, decimal ReorderPoint, bool Low, WarehouseQty[] Warehouses);

public sealed class StockOnHandFunction(IStockQueries stock) : ErpFunction<StockQuestion, StockAnswer>
{
    public override string Key => "inventory-stock-on-hand";
    public override string Title => "Stock on hand";
    public override string Description => "Quantity of one item, in total and per warehouse, and whether it is at or below its reorder point.";
    public override string Permission => "inventory.reports.read";
    public override bool ReadOnly => true;

    protected override async Task<StockAnswer> RunAsync(StockQuestion q, CancellationToken ct)
    {
        var rows = (await stock.LevelsAsync(null, ct)).Where(l => l.Code.Equals(q.ItemCode, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (rows.Length == 0) throw new NotFoundException($"{q.ItemCode} has no stock.");
        var qty = rows.Sum(r => r.Qty);
        return new(rows[0].Name, qty, rows[0].ReorderPoint, qty <= rows[0].ReorderPoint, [.. rows.Select(r => new WarehouseQty(r.Warehouse, r.Qty))]);
    }
}
