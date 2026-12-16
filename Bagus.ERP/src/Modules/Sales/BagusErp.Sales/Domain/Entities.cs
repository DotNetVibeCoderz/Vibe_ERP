using BagusErp.Abstractions;

namespace BagusErp.Sales.Domain;

[ErpType("quotations", "Quotations", Prefix = "QTN", Icon = "RequestQuote")]
public sealed class Quotation : TradeDocument;

[ErpType("sales-orders", "Sales orders", Prefix = "SO", Icon = "ShoppingCart")]
public sealed class SalesOrder : TradeDocument;

[ErpType("deliveries", "Deliveries", Prefix = "DO", Icon = "LocalShipping")]
public sealed class Delivery : TradeDocument;

[ErpType("sales-invoices", "Sales invoices", Prefix = "INV", Icon = "Receipt")]
public sealed class SalesInvoice : TradeDocument;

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
