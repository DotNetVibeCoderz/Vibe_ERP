using System.ComponentModel.DataAnnotations;
using BagusErp.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace BagusErp.Inventory.Domain;

public enum ItemType { Stock, Service, NonStock, Bundle }
public enum CostingMethod { Average, Fifo }

[ErpType("items", "Items", Icon = "Inventory2")]
public sealed class Item : MasterEntity
{
    [Field("Type", Order = 1, List = true)] public ItemType Type { get; set; }
    [Field("Category", Order = 2, List = true), MaxLength(128)] public string? Category { get; set; }
    [Field("Unit", Order = 3, List = true, Required = true), MaxLength(16)] public string Uom { get; set; } = "PCS";
    [Field("Barcode", Order = 4), MaxLength(64)] public string? Barcode { get; set; }
    [Field("Sales price", Order = 5, List = true)] public decimal SalesPrice { get; set; }
    [Field("Purchase price", Order = 6)] public decimal PurchasePrice { get; set; }
    [Field("Tax", Order = 7, Ref = "tax-rules", RefByCode = true), MaxLength(32)] public string? TaxCode { get; set; }
    [Field("Costing method", Order = 8)] public CostingMethod Costing { get; set; }
    [Field("Track batches", Order = 9)] public bool TrackBatch { get; set; }
    /// <summary>Every unit has its own number, which is entered on each document that moves it.</summary>
    [Field("Track serial numbers", Order = 9)] public bool TrackSerial { get; set; }
    [Field("Manufactured", Order = 10)] public bool IsManufactured { get; set; }
    [Field("Reorder point", Order = 11)] public decimal ReorderPoint { get; set; }
    [Field("Reorder quantity", Order = 12)] public decimal ReorderQty { get; set; }
    [Field("Lead time (days)", Order = 13)] public int LeadTimeDays { get; set; } = 7;
    /// <summary>Months of warranty from the delivery to the customer.</summary>
    [Field("Warranty (months)", Order = 16)] public int WarrantyMonths { get; set; }
    /// <summary>Customers can order it in the portal shop.</summary>
    [Field("In the web shop", Order = 17)] public bool InShop { get; set; }
    /// <summary>The item this one is a variant of, such as a size or colour of a shirt.</summary>
    [Field("Variant of", Order = 14, List = true, Ref = "items")] public Guid? TemplateId { get; set; }
    /// <summary>What sets the variant apart, as "Size: L; Colour: Red".</summary>
    [Field("Variant", Order = 15, List = true), MaxLength(256)] public string? Attributes { get; set; }
    /// <summary>The parts of a bundle, per unit of the bundle.</summary>
    public List<ItemComponent> Lines { get; set; } = [];
}

public sealed class ItemComponent : DocumentLine
{
    [Field("Part", Order = 1, Required = true, Ref = "items")] public Guid PartId { get; set; }
    [Field("Qty", Order = 2, Required = true)] public decimal Qty { get; set; } = 1;
}

[ErpType("warehouses", "Warehouses", Icon = "Warehouse")]
public sealed class Warehouse : MasterEntity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    [Field("City", Order = 1, List = true)] public string? City { get; set; }
    [Field("Address", Order = 2, Multiline = true)] public string? Address { get; set; }
}

/// <summary>Rack position, shown in the 3D warehouse.</summary>
[ErpType("bins", "Storage bins", Icon = "GridView")]
public sealed class Bin : MasterEntity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    [Field("Warehouse", Order = 1, List = true, Required = true, Ref = "warehouses")] public Guid WarehouseId { get; set; }
    [Field("Item", Order = 2, List = true, Ref = "items")] public Guid? ItemId { get; set; }
    [Field("Aisle (X)", Order = 3, List = true)] public int X { get; set; }
    [Field("Level (Y)", Order = 4, List = true)] public int Y { get; set; }
    [Field("Bay (Z)", Order = 5, List = true)] public int Z { get; set; }
    [Field("Capacity", Order = 6, List = true)] public decimal Capacity { get; set; } = 100;
}

/// <summary>One movement in the stock ledger. Never updated or deleted.</summary>
public sealed class StockMove : TenantEntity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public DateOnly Date { get; set; }
    public Guid ItemId { get; set; }
    public Guid WarehouseId { get; set; }
    [MaxLength(64)] public string? BatchNo { get; set; }
    /// <summary>Positive in, negative out.</summary>
    public decimal Qty { get; set; }
    public decimal Value { get; set; }
    [MaxLength(64)] public string SourceType { get; set; } = "";
    public Guid SourceId { get; set; }
    [MaxLength(64)] public string SourceNo { get; set; } = "";
    public Guid? ReversalOfId { get; set; }
    /// <summary>Serial numbers that moved, one per line.</summary>
    public string? Serials { get; set; }
    /// <summary>For cost added later: the movement that brought the goods in, and how much of it was still there.</summary>
    public Guid? AdjustsMoveId { get; set; }
    public decimal AdjustedQty { get; set; }
}

/// <summary>Another unit an item is bought or sold in, such as a box of 24.</summary>
[ErpType("item-units", "Units of items", Icon = "Straighten")]
public sealed class ItemUnit : MasterEntity
{
    [Field("Item", Order = 1, List = true, Required = true, Ref = "items")] public Guid ItemId { get; set; }
    [Field("Unit", Order = 2, List = true, Required = true), MaxLength(16)] public string Unit { get; set; } = "";
    [Field("Base units in one", Order = 3, List = true, Required = true)] public decimal Factor { get; set; } = 1;
    [Field("Barcode", Order = 4), MaxLength(64)] public string? Barcode { get; set; }
}

/// <summary>A batch of an item and when it expires. Made by the first receipt of the batch.</summary>
[ErpType("batches", "Batches", ReadOnly = true, Icon = "Inventory")]
public sealed class Batch : MasterEntity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    [Field("Item", Order = 1, List = true, Ref = "items")] public Guid ItemId { get; set; }
    [Field("Batch", Order = 2, List = true), MaxLength(64)] public string BatchNo { get; set; } = "";
    [Field("Expires on", Order = 3, List = true)] public DateOnly? ExpiresOn { get; set; }
    [Field("Received on", Order = 4, List = true)] public DateOnly ReceivedOn { get; set; }
}

/// <summary>One unit of an item. The code is the item code and the serial number, because two items may share a number.</summary>
[ErpType("serial-numbers", "Serial numbers", ReadOnly = true, Icon = "QrCode2")]
public sealed class SerialNumber : MasterEntity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    [Field("Serial number", Order = 1, List = true), MaxLength(64)] public string Serial { get; set; } = "";
    [Field("Item", Order = 2, List = true, Ref = "items")] public Guid ItemId { get; set; }
    /// <summary>Empty when the unit is not in stock.</summary>
    [Field("Warehouse", Order = 3, List = true, Ref = "warehouses")] public Guid? WarehouseId { get; set; }
    [Field("Received with", Order = 4, List = true), MaxLength(64)] public string ReceivedNo { get; set; } = "";
    [Field("Received on", Order = 5)] public DateOnly ReceivedOn { get; set; }
    [Field("Last document", Order = 6, List = true), MaxLength(64)] public string LastNo { get; set; } = "";
    [Field("Last moved on", Order = 7, List = true)] public DateOnly LastOn { get; set; }
}

public sealed class StockBalance : TenantEntity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public Guid ItemId { get; set; }
    public Guid WarehouseId { get; set; }
    public decimal Qty { get; set; }
    public decimal Value { get; set; }
    public long LockCount { get; set; }
}

/// <summary>Stock set aside for an order. Other issues may not take it.</summary>
public sealed class StockReservation : TenantEntity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public Guid OrderId { get; set; }
    [MaxLength(64)] public string OrderNo { get; set; } = "";
    public Guid ItemId { get; set; }
    public Guid WarehouseId { get; set; }
    public decimal Qty { get; set; }
}

/// <summary>FIFO cost layer.</summary>
public sealed class StockLayer : TenantEntity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public Guid ItemId { get; set; }
    public Guid WarehouseId { get; set; }
    public Guid MoveId { get; set; }
    public decimal Qty { get; set; }
    public decimal Remaining { get; set; }
    public decimal RemainingValue { get; set; }
}

[ErpType("stock-transfers", "Stock transfers", Prefix = "TRF", Icon = "SwapHoriz")]
public sealed class StockTransfer : Document
{
    [Field("From warehouse", Order = 1, List = true, Required = true, Ref = "warehouses")] public Guid FromWarehouseId { get; set; }
    [Field("To warehouse", Order = 2, List = true, Required = true, Ref = "warehouses")] public Guid ToWarehouseId { get; set; }
    public List<StockTransferLine> Lines { get; set; } = [];
}

public sealed class StockTransferLine : DocumentLine
{
    [Field("Item", Order = 1, Required = true, Ref = "items")] public Guid ItemId { get; set; }
    [Field("Qty", Order = 2, Required = true)] public decimal Qty { get; set; } = 1;
    [Field("Batch", Order = 3), MaxLength(64)] public string? BatchNo { get; set; }
    [Field("Serial numbers", Order = 4)] public string? Serials { get; set; }
}

[ErpType("stock-counts", "Stock counts", Prefix = "OPN", Icon = "FactCheck")]
public sealed class StockCount : Document
{
    [Field("Warehouse", Order = 1, List = true, Required = true, Ref = "warehouses")] public Guid WarehouseId { get; set; }
    [Field("Difference value", Order = 100, List = true, ReadOnly = true)] public decimal DifferenceValue { get; set; }
    public List<StockCountLine> Lines { get; set; } = [];
    public override decimal ApprovalAmount => Math.Abs(DifferenceValue);
}

public sealed class StockCountLine : DocumentLine
{
    [Field("Item", Order = 1, Required = true, Ref = "items")] public Guid ItemId { get; set; }
    [Field("Counted", Order = 2)] public decimal CountedQty { get; set; }
    [Field("In system", Order = 3, ReadOnly = true)] public decimal SystemQty { get; set; }
    [Field("Difference", Order = 4, ReadOnly = true)] public decimal Difference { get; set; }
    [Field("Batch", Order = 5), MaxLength(64)] public string? BatchNo { get; set; }
    /// <summary>The units that are missing, or the ones that were found.</summary>
    [Field("Serial numbers of the difference", Order = 6)] public string? Serials { get; set; }
}
