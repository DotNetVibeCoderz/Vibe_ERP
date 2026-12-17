using System.ComponentModel.DataAnnotations;
using BagusErp.Abstractions;

namespace BagusErp.Sales.Domain;

/// <summary>A document that somebody sold. It is filled in from the user who made it when a salesperson has that user name.</summary>
public interface ISold { Guid? SalesPersonId { get; set; } }

public enum CommissionBasis { Invoiced, Paid }

[ErpType("sales-people", "Salespeople", Icon = "Badge")]
public sealed class SalesPerson : MasterEntity
{
    [Field("User name", Order = 1, List = true), MaxLength(128)] public string? UserName { get; set; }
    [Field("Commission %", Order = 2, List = true)] public decimal RatePct { get; set; }
    /// <summary>When commission is earned: as soon as the invoice is posted, or once it is paid in full.</summary>
    [Field("Earned when", Order = 3, List = true)] public CommissionBasis Basis { get; set; } = CommissionBasis.Paid;
    /// <summary>With a partner, commission becomes a bill that can be paid like any other.</summary>
    [Field("Paid to partner", Order = 4, Ref = "partners")] public Guid? PartnerId { get; set; }
}

/// <summary>A discount on items, a category or everything, for a period. With a coupon code it is given only to documents that carry the code.</summary>
[ErpType("promotions", "Promotions", Icon = "LocalOffer")]
public sealed class Promotion : MasterEntity
{
    [Field("Discount %", Order = 1, List = true, Required = true)] public decimal DiscountPct { get; set; }
    [Field("Item", Order = 2, List = true, Ref = "items")] public Guid? ItemId { get; set; }
    [Field("Item category", Order = 3, List = true), MaxLength(128)] public string? Category { get; set; }
    [Field("Minimum qty", Order = 4)] public decimal MinQty { get; set; }
    [Field("From", Order = 5, List = true)] public DateOnly? From { get; set; }
    [Field("To", Order = 6, List = true)] public DateOnly? To { get; set; }
    [Field("Coupon code", Order = 7, List = true), MaxLength(32)] public string? CouponCode { get; set; }
    /// <summary>Invoices that may use the coupon; zero means no limit.</summary>
    [Field("Uses allowed", Order = 8)] public int MaxUses { get; set; }
    [Field("Used", Order = 9, List = true, ReadOnly = true)] public int Used { get; set; }

    public bool Fits(DateOnly date, string? coupon) => Active && (From is null || From <= date) && (To is null || To >= date) && (CouponCode is null || string.Equals(CouponCode, coupon, StringComparison.OrdinalIgnoreCase));
}

/// <summary>The cash of one cashier between opening and closing the till.</summary>
[ErpType("cashier-shifts", "Cashier shifts", Prefix = "SFT", Icon = "Schedule")]
public sealed class CashierShift : Document
{
    [Field("Cash account", Order = 1, List = true, Required = true, Ref = "accounts")] public Guid CashAccountId { get; set; }
    [Field("Opening cash", Order = 2, List = true)] public decimal Opening { get; set; }
    [Field("Counted at closing", Order = 3, List = true)] public decimal Counted { get; set; }
    [Field("Expected", Order = 100, List = true, ReadOnly = true)] public decimal Expected { get; set; }
    [Field("Difference", Order = 101, List = true, ReadOnly = true)] public decimal Difference { get; set; }
    [Field("Closed at", Order = 102, ReadOnly = true)] public DateTime? ClosedAt { get; set; }
    public override decimal ApprovalAmount => Math.Abs(Difference);
}

[ErpType("territories", "Sales territories", Icon = "Map")]
public sealed class Territory : MasterEntity
{
    [Field("Part of", Order = 1, List = true, Ref = "territories")] public Guid? ParentId { get; set; }
    [Field("Salesperson", Order = 2, List = true, Ref = "sales-people")] public Guid? SalesPersonId { get; set; }
}

/// <summary>Net sales to reach in a period, by a salesperson, a territory, or both.</summary>
[ErpType("sales-targets", "Sales targets", Icon = "Flag")]
public sealed class SalesTarget : MasterEntity
{
    [Field("Salesperson", Order = 1, List = true, Ref = "sales-people")] public Guid? SalesPersonId { get; set; }
    [Field("Territory", Order = 2, List = true, Ref = "territories")] public Guid? TerritoryId { get; set; }
    [Field("From", Order = 3, List = true, Required = true)] public DateOnly From { get; set; } = new(ErpClock.DefaultToday.Year, 1, 1);
    [Field("To", Order = 4, List = true, Required = true)] public DateOnly To { get; set; } = new(ErpClock.DefaultToday.Year, 12, 31);
    [Field("Net sales", Order = 5, List = true)] public decimal Amount { get; set; }
}

[ErpType("commission-runs", "Sales commission", Prefix = "COM", Icon = "Percent")]
public sealed class CommissionRun : Document
{
    [Field("Invoices up to", Order = 1, List = true)] public DateOnly? Until { get; set; }
    [Field("Salesperson", Order = 2, List = true, Ref = "sales-people")] public Guid? SalesPersonId { get; set; }
    [Field("Total", Order = 100, List = true, ReadOnly = true)] public decimal Total { get; set; }
    public List<CommissionLine> Lines { get; set; } = [];
    public override decimal ApprovalAmount => Total;
}

public sealed class CommissionLine : DocumentLine
{
    [Field("Salesperson", Order = 1, ReadOnly = true, Ref = "sales-people")] public Guid SalesPersonId { get; set; }
    [Field("Document id", Order = 2, Hidden = true)] public Guid SourceId { get; set; }
    [Field("Document", Order = 3, ReadOnly = true), MaxLength(64)] public string DocumentNo { get; set; } = "";
    [Field("Date", Order = 4, ReadOnly = true)] public DateOnly DocumentDate { get; set; }
    [Field("Net sales", Order = 5, ReadOnly = true)] public decimal Base { get; set; }
    [Field("Rate %", Order = 6)] public decimal RatePct { get; set; }
    [Field("Commission", Order = 7, ReadOnly = true)] public decimal Amount { get; set; }
}

[ErpType("quotations", "Quotations", Prefix = "QTN", Icon = "RequestQuote")]
public sealed class Quotation : TradeDocument, ISold
{
    [Field("Salesperson", Order = 7, Ref = "sales-people")] public Guid? SalesPersonId { get; set; }
}

/// <summary>
/// A blanket order: quantities and prices agreed for a period. Orders made from it take its prices and use up its quantities.
/// </summary>
[ErpType("sales-contracts", "Sales contracts", Prefix = "SC", Icon = "Handshake")]
public sealed class SalesContract : TradeDocument, ISold
{
    [Field("Salesperson", Order = 7, Ref = "sales-people")] public Guid? SalesPersonId { get; set; }
    [Field("Valid until", Order = 10, List = true, Required = true)] public DateOnly ValidUntil { get; set; } = ErpClock.DefaultToday.AddYears(1);
}

[ErpType("sales-orders", "Sales orders", Prefix = "SO", Icon = "ShoppingCart")]
public sealed class SalesOrder : TradeDocument, ISold
{
    [Field("Contract", Order = 0, List = true, Ref = "sales-contracts")] public Guid? ContractId { get; set; }
    [Field("Salesperson", Order = 7, Ref = "sales-people")] public Guid? SalesPersonId { get; set; }
}

/// <summary>Items lent to a customer for a daily rate. Posting hands them over; returning them makes the invoice for the days used.</summary>
[ErpType("rentals", "Rentals", Prefix = "RNT", Icon = "EventSeat")]
public sealed class Rental : TradeDocument
{
    [Field("Until", Order = 10, List = true, Required = true)] public DateOnly Until { get; set; } = ErpClock.DefaultToday.AddDays(7);
    [Field("Returned on", Order = 11, List = true, ReadOnly = true)] public DateOnly? ReturnedOn { get; set; }
    [Field("Invoice", Order = 12, ReadOnly = true), MaxLength(64)] public string? InvoiceNo { get; set; }
}

/// <summary>The promise to repair or replace what was sold, until a date. Made by the delivery, one per serial number.</summary>
[ErpType("warranties", "Warranties", ReadOnly = true, Icon = "VerifiedUser")]
public sealed class Warranty : MasterEntity
{
    [Field("Customer", Order = 1, List = true, Ref = "partners")] public Guid PartnerId { get; set; }
    [Field("Item", Order = 2, List = true, Ref = "items")] public Guid ItemId { get; set; }
    [Field("Serial number", Order = 3, List = true), MaxLength(64)] public string? Serial { get; set; }
    [Field("Qty", Order = 4)] public decimal Qty { get; set; } = 1;
    [Field("From", Order = 5, List = true)] public DateOnly From { get; set; }
    [Field("Until", Order = 6, List = true)] public DateOnly Until { get; set; }
    [Field("Delivery", Order = 7, List = true), MaxLength(64)] public string DeliveryNo { get; set; } = "";
    public Guid DeliveryId { get; set; }
}

/// <summary>A courier or freight company. Its tracking address holds {0} where the tracking number goes.</summary>
[ErpType("carriers", "Carriers", Icon = "LocalShipping")]
public sealed class Carrier : MasterEntity
{
    [Field("Tracking address", Order = 1), MaxLength(256)] public string? TrackingUrl { get; set; }
    [Field("Partner", Order = 2, Ref = "partners")] public Guid? PartnerId { get; set; }
}

[ErpType("deliveries", "Deliveries", Prefix = "DO", Icon = "LocalShipping")]
public sealed class Delivery : TradeDocument, ISold
{
    [Field("Carrier", Order = 11, List = true, Ref = "carriers")] public Guid? CarrierId { get; set; }
    [Field("Tracking number", Order = 12, List = true), MaxLength(64)] public string? TrackingNo { get; set; }
    [Field("Packages", Order = 13)] public int Packages { get; set; }
    [Field("Weight (kg)", Order = 14)] public decimal WeightKg { get; set; }
    /// <summary>Delivered by the supplier straight to the customer; no stock leaves.</summary>
    [Field("Shipped by supplier", Order = 15, List = true, ReadOnly = true)] public bool DropShip { get; set; }
    [Field("Salesperson", Order = 7, Ref = "sales-people")] public Guid? SalesPersonId { get; set; }
}

[ErpType("sales-invoices", "Sales invoices", Prefix = "INV", Icon = "Receipt")]
public sealed class SalesInvoice : TradeDocument, ISold
{
    /// <summary>The cashier shift of a sale at the point of sale.</summary>
    public Guid? ShiftId { get; set; }
    [Field("Salesperson", Order = 7, Ref = "sales-people")] public Guid? SalesPersonId { get; set; }
    public Guid? CommissionRunId { get; set; }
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
public sealed class CreditNote : TradeDocument, ISold
{
    [Field("Salesperson", Order = 7, Ref = "sales-people")] public Guid? SalesPersonId { get; set; }
    public Guid? CommissionRunId { get; set; }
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
