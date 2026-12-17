using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;

namespace BagusErp.Abstractions;

public abstract class Entity
{
    /// <summary>UUIDv7, so keys are time-ordered and index friendly.</summary>
    public Guid Id { get; set; } = SequentialId.Next();
}

public interface ITenantOwned { Guid TenantId { get; set; } }

public interface ICompanyOwned { Guid CompanyId { get; set; } }

public abstract class TenantEntity : Entity, ITenantOwned
{
    public Guid TenantId { get; set; }
}

public abstract class AuditableEntity : TenantEntity
{
    public DateTime CreatedAt { get; set; }
    [MaxLength(128)] public string CreatedBy { get; set; } = "";
    public DateTime? UpdatedAt { get; set; }
    [MaxLength(128)] public string? UpdatedBy { get; set; }
    /// <summary>Optimistic concurrency token, incremented on every save.</summary>
    public int Version { get; set; }
    /// <summary>Custom field values as a JSON object.</summary>
    public string? CustomData { get; set; }
}

/// <summary>Master data: never hard-deleted once used, only deactivated.</summary>
public abstract class MasterEntity : AuditableEntity
{
    [Field("Code", Order = -20, List = true, Required = true), MaxLength(64)] public string Code { get; set; } = "";
    [Field("Name", Order = -19, List = true, Required = true), MaxLength(256)] public string Name { get; set; } = "";
    [Field("Active", Order = 900, List = true)] public bool Active { get; set; } = true;
}

public enum DocumentStatus { Draft, Submitted, Approved, Posted, Cancelled }

public enum DocumentAction { Submit, Approve, Reject, Post, Cancel }

/// <summary>Business document that follows Draft → Submitted → Approved → Posted → Cancelled.</summary>
public abstract class Document : AuditableEntity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    [Field("Number", Order = -20, List = true, ReadOnly = true), MaxLength(64)] public string DocNo { get; set; } = "";
    [Field("Date", Order = -19, List = true, Required = true)] public DateOnly Date { get; set; } = ErpClock.DefaultToday;
    [Field("Status", Order = -10, List = true, ReadOnly = true)] public DocumentStatus Status { get; set; }
    [Field("Branch", Order = 800, Ref = "branches")] public Guid? BranchId { get; set; }
    [Field("Notes", Order = 900, Multiline = true)] public string? Notes { get; set; }
    public Guid CreatedByUserId { get; set; }
    public DateTime? PostedAt { get; set; }
    [MaxLength(128)] public string? PostedBy { get; set; }
    public DateTime? CancelledAt { get; set; }
    public string? CancelReason { get; set; }
    [MaxLength(64)] public string? SourceType { get; set; }
    public Guid? SourceId { get; set; }
    /// <summary>Amount used for approval thresholds, in base currency.</summary>
    public virtual decimal ApprovalAmount => 0m;
}

public abstract class DocumentLine
{
    public Guid Id { get; set; } = SequentialId.Next();
    public int LineNo { get; set; }
}

/// <summary>Line shared by every sales and purchasing document.</summary>
public class TradeLine : DocumentLine
{
    [Field("Item", Order = 1, Ref = "items")] public Guid? ItemId { get; set; }
    [Field("Description", Order = 2)] public string? Description { get; set; }
    [Field("Qty", Order = 3, Required = true)] public decimal Qty { get; set; } = 1;
    /// <summary>Empty means the base unit of the item. Price and quantities on the line are in this unit.</summary>
    [Field("Unit", Order = 3), MaxLength(16)] public string? Unit { get; set; }
    /// <summary>Base units in one unit of the line.</summary>
    [Field("Units per", Order = 3, ReadOnly = true, Hidden = true)] public decimal UnitFactor { get; set; } = 1;
    /// <summary>The quantity in the base unit, as stock counts it.</summary>
    public decimal StockQty => Qty * UnitFactor;
    [Field("Unit price", Order = 4)] public decimal UnitPrice { get; set; }
    [Field("Disc %", Order = 5), Precision(9, 4)] public decimal DiscountPct { get; set; }
    [Field("Tax", Order = 6, Ref = "tax-rules", RefByCode = true), MaxLength(32)] public string? TaxCode { get; set; }
    [Field("Batch", Order = 7), MaxLength(64)] public string? BatchNo { get; set; }
    /// <summary>On a goods receipt: when the batch expires.</summary>
    [Field("Expires on", Order = 7)] public DateOnly? ExpiresOn { get; set; }
    /// <summary>Separated by commas or new lines. A range is written as SN001..SN020.</summary>
    [Field("Serial numbers", Order = 7)] public string? Serials { get; set; }
    /// <summary>On an invoice: revenue or cost counts in equal parts over this many months, from the month of the invoice.</summary>
    [Field("Spread over months", Order = 7)] public int DeferMonths { get; set; }
    [Field("Amount", Order = 8, ReadOnly = true)] public decimal LineTotal { get; set; }
    [Field("Tax amount", Order = 9, ReadOnly = true)] public decimal TaxAmount { get; set; }
    public decimal TaxBase { get; set; }
    /// <summary>Luxury goods tax, included in <see cref="TaxAmount"/>.</summary>
    [Field("Luxury tax (PPnBM)", Order = 9, ReadOnly = true, Hidden = true)] public decimal LuxuryTax { get; set; }
    /// <summary>What the line costs a buyer who can reclaim VAT: the price and the luxury tax.</summary>
    public decimal Cost => LineTotal + LuxuryTax;
    [Field("Fulfilled", Order = 10, ReadOnly = true)] public decimal FulfilledQty { get; set; }
    [Field("Invoiced", Order = 11, ReadOnly = true)] public decimal InvoicedQty { get; set; }
    [Field("Returned", Order = 12, ReadOnly = true)] public decimal ReturnedQty { get; set; }
    /// <summary>The order line this line fulfils or invoices.</summary>
    [Field("Source line", Order = 99, Hidden = true)] public Guid? SourceLineId { get; set; }
}

public abstract class TradeDocument : Document
{
    [Field("Partner", Order = 1, List = true, Required = true, Ref = "partners")] public Guid PartnerId { get; set; }
    [Field("Due date", Order = 2)] public DateOnly? DueDate { get; set; }
    /// <summary>Splits an invoice into instalments. The default comes from the partner.</summary>
    [Field("Payment term", Order = 2, Ref = "payment-terms")] public Guid? PaymentTermId { get; set; }
    [Field("Currency", Order = 3), MaxLength(3)] public string Currency { get; set; } = "IDR";
    [Field("Exchange rate", Order = 4), Precision(19, 8)] public decimal ExchangeRate { get; set; } = 1;
    [Field("Warehouse", Order = 5, Ref = "warehouses")] public Guid? WarehouseId { get; set; }
    [Field("Reference", Order = 6), MaxLength(128)] public string? Reference { get; set; }
    /// <summary>Revenue and costs of the document count for this part of the company.</summary>
    [Field("Cost center", Order = 8, Ref = "cost-centers")] public Guid? CostCenterId { get; set; }
    /// <summary>Gives the discounts of promotions that ask for this code.</summary>
    [Field("Coupon", Order = 9), MaxLength(32)] public string? CouponCode { get; set; }
    [Field("Subtotal", Order = 100, ReadOnly = true)] public decimal Subtotal { get; set; }
    [Field("Tax total", Order = 101, ReadOnly = true)] public decimal TaxTotal { get; set; }
    [Field("Total", Order = 102, List = true, ReadOnly = true)] public decimal Total { get; set; }
    public List<TradeLine> Lines { get; set; } = [];
    public decimal LuxuryTotal => Lines.Sum(l => l.LuxuryTax);
    public decimal VatTotal => TaxTotal - LuxuryTotal;
    public override decimal ApprovalAmount => Total * ExchangeRate;
}

/// <summary>
/// UUIDv7 values that always increase within this process. Guid.CreateVersion7 is random within a millisecond, which would mix up
/// FIFO layers and cursors when several rows are written at once.
/// </summary>
public static class SequentialId
{
    private static readonly Lock Gate = new();
    private static long _last;

    public static Guid Next()
    {
        long tick;
        lock (Gate)
        {
            // 48 bits of milliseconds followed by a 12-bit counter. A full counter borrows from the next millisecond.
            tick = Math.Max(_last + 1, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() << 12);
            _last = tick;
        }
        Span<byte> b = stackalloc byte[16];
        Guid.CreateVersion7().TryWriteBytes(b, true, out _);
        var ms = tick >> 12;
        for (var i = 5; i >= 0; i--) { b[i] = (byte)ms; ms >>= 8; }
        b[6] = (byte)(0x70 | (tick >> 8 & 0x0F));
        b[7] = (byte)tick;
        return new Guid(b, true);
    }

    /// <summary>The lowest id of a moment, for range queries on ids.</summary>
    public static Guid At(DateTime utc)
    {
        Span<byte> b = stackalloc byte[16];
        b.Clear();
        var ms = new DateTimeOffset(utc, TimeSpan.Zero).ToUnixTimeMilliseconds();
        for (var i = 5; i >= 0; i--) { b[i] = (byte)ms; ms >>= 8; }
        b[6] = 0x70;
        return new Guid(b, true);
    }
}
