using BagusErp.Abstractions;

namespace BagusErp.Purchasing.Domain;

[ErpType("purchase-requisitions", "Purchase requisitions", Prefix = "PR", Icon = "PlaylistAdd")]
public sealed class PurchaseRequisition : Document
{
    [Field("Needed by", Order = 1, List = true)] public DateOnly? NeededBy { get; set; }
    [Field("Purpose", Order = 2, List = true)] public string? Purpose { get; set; }
    public List<RequisitionLine> Lines { get; set; } = [];
}

public sealed class RequisitionLine : DocumentLine
{
    [Field("Item", Order = 1, Required = true, Ref = "items")] public Guid ItemId { get; set; }
    [Field("Qty", Order = 2, Required = true)] public decimal Qty { get; set; } = 1;
    [Field("Ordered", Order = 3, ReadOnly = true)] public decimal OrderedQty { get; set; }
}

/// <summary>One quote per vendor. Several can start from the same requisition and be compared.</summary>
[ErpType("rfqs", "Requests for quotation", Prefix = "RFQ", Icon = "ContactMail")]
public sealed class Rfq : TradeDocument;

[ErpType("purchase-orders", "Purchase orders", Prefix = "PO", Icon = "ShoppingBag")]
public sealed class PurchaseOrder : TradeDocument
{
    /// <summary>The supplier delivers straight to the customer of this sales order.</summary>
    [Field("Drop ship for", Order = 10, List = true, ReadOnly = true, Ref = "sales-orders")] public Guid? DropShipOrderId { get; set; }
    [Field("Ship to", Order = 11, Multiline = true)] public string? ShipTo { get; set; }
    /// <summary>The supplier confirmed the order in the portal.</summary>
    [Field("Confirmed by supplier", Order = 12, List = true, ReadOnly = true)] public DateOnly? SupplierConfirmedOn { get; set; }
}

[ErpType("goods-receipts", "Goods receipts", Prefix = "GR", Icon = "MoveToInbox")]
public sealed class GoodsReceipt : TradeDocument;

[ErpType("purchase-invoices", "Purchase invoices", Prefix = "PINV", Icon = "ReceiptLong")]
public sealed class PurchaseInvoice : TradeDocument
{
    [Field("Debited", Order = 103, ReadOnly = true)] public decimal Debited { get; set; }
}

/// <summary>Goods sent back to a vendor.</summary>
[ErpType("purchase-returns", "Purchase returns", Prefix = "PRT", Icon = "AssignmentReturn")]
public sealed class PurchaseReturn : TradeDocument
{
    [Field("Goods receipt", Order = 0, List = true, Required = true, Ref = "goods-receipts")] public Guid ReceiptId { get; set; }
}

/// <summary>Reduces a purchase invoice. An amount above the open balance becomes receivable from the vendor.</summary>
[ErpType("debit-notes", "Debit notes", Prefix = "DN", Icon = "RequestPage")]
public sealed class DebitNote : TradeDocument
{
    [Field("Invoice", Order = 0, List = true, Required = true, Ref = "purchase-invoices")] public Guid InvoiceId { get; set; }
    [Field("Settled against invoice", Order = 103, ReadOnly = true)] public decimal Applied { get; set; }
}

public enum CostShare { Value, Quantity }

/// <summary>
/// Freight, duty, insurance and handling that belong to the goods of one receipt. They are added to the value of the stock, and to the cost of
/// sales for what has been sold already. The bills themselves are booked as normal purchase invoices; this document takes the amount out of the
/// expense account they went to.
/// </summary>
[ErpType("landed-costs", "Landed costs", Prefix = "LC", Icon = "DirectionsBoat")]
public sealed class LandedCost : Document
{
    [Field("Goods receipt", Order = 1, List = true, Required = true, Ref = "goods-receipts")] public Guid ReceiptId { get; set; }
    [Field("Share by", Order = 2, List = true)] public CostShare ShareBy { get; set; }
    [Field("Total", Order = 100, List = true, ReadOnly = true)] public decimal Total { get; set; }
    [Field("Added to stock", Order = 101, ReadOnly = true)] public decimal ToStock { get; set; }
    public List<LandedCostLine> Lines { get; set; } = [];
    public override decimal ApprovalAmount => Total;
}

public sealed class LandedCostLine : DocumentLine
{
    [Field("Description", Order = 1, Required = true)] public string Description { get; set; } = "";
    /// <summary>In the base currency, without VAT.</summary>
    [Field("Amount", Order = 2, Required = true)] public decimal Amount { get; set; }
    /// <summary>Empty: the general expense account, where purchase invoices without goods are booked.</summary>
    [Field("Taken from account", Order = 3, Ref = "accounts")] public Guid? AccountId { get; set; }
}
