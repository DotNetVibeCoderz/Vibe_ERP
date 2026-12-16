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
public sealed class PurchaseOrder : TradeDocument;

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
