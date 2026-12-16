using BagusErp.Abstractions;

namespace BagusErp.Sales.Domain;

[ErpType("quotations", "Quotations", Prefix = "QTN", Icon = "RequestQuote")]
public sealed class Quotation : TradeDocument;

[ErpType("sales-orders", "Sales orders", Prefix = "SO", Icon = "ShoppingCart")]
public sealed class SalesOrder : TradeDocument;

[ErpType("deliveries", "Deliveries", Prefix = "DO", Icon = "LocalShipping")]
public sealed class Delivery : TradeDocument;

[ErpType("sales-invoices", "Sales invoices", Prefix = "INV", Icon = "Receipt")]
public sealed class SalesInvoice : TradeDocument
{
    [Field("Credited", Order = 103, ReadOnly = true)] public decimal Credited { get; set; }
}

/// <summary>Goods that come back from a customer. Stock returns at the cost it left with.</summary>
[ErpType("sales-returns", "Sales returns", Prefix = "SR", Icon = "AssignmentReturn")]
public sealed class SalesReturn : TradeDocument
{
    [Field("Delivery", Order = 0, List = true, Required = true, Ref = "deliveries")] public Guid DeliveryId { get; set; }
}

/// <summary>
/// Reduces an invoice. The open invoice is settled first; anything above it becomes payable to the customer and can be refunded with a payment.
/// </summary>
[ErpType("credit-notes", "Credit notes", Prefix = "CN", Icon = "CreditScore")]
public sealed class CreditNote : TradeDocument
{
    [Field("Invoice", Order = 0, List = true, Required = true, Ref = "sales-invoices")] public Guid InvoiceId { get; set; }
    [Field("Settled against invoice", Order = 103, ReadOnly = true)] public decimal Applied { get; set; }
}

/// <summary>Prices for one customer, or for everyone when no customer is set.</summary>
[ErpType("price-lists", "Price lists", Icon = "Sell")]
public sealed class PriceList : MasterEntity
{
    [Field("Customer", Order = 1, List = true, Ref = "partners")] public Guid? PartnerId { get; set; }
    [Field("Valid from", Order = 2, List = true)] public DateOnly? ValidFrom { get; set; }
    [Field("Valid to", Order = 3, List = true)] public DateOnly? ValidTo { get; set; }
    public List<PriceListLine> Lines { get; set; } = [];
}

public sealed class PriceListLine : DocumentLine
{
    [Field("Item", Order = 1, Required = true, Ref = "items")] public Guid ItemId { get; set; }
    [Field("Minimum qty", Order = 2)] public decimal MinQty { get; set; } = 1;
    [Field("Price", Order = 3)] public decimal Price { get; set; }
}
