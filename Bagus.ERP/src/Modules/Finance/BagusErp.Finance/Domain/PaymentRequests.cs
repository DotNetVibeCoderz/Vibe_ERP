using System.ComponentModel.DataAnnotations;
using BagusErp.Abstractions;

namespace BagusErp.Finance.Domain;

/// <summary>
/// Asks a customer to pay an invoice through a link. Posting makes the link; a confirmation from the payment service books the money as a
/// receipt. Cancelling makes the link stop working.
/// </summary>
[ErpType("payment-requests", "Payment requests", Prefix = "PRQ", Icon = "Link")]
public sealed class PaymentRequest : Document
{
    [Field("Invoice", Order = 1, List = true, Required = true, Ref = "open-items")] public Guid OpenItemId { get; set; }
    [Field("Amount", Order = 2, List = true)] public decimal Amount { get; set; }
    /// <summary>The account where the money arrives: a bank account, or a clearing account of the payment service.</summary>
    [Field("Paid into", Order = 3, Required = true, Ref = "accounts")] public Guid AccountId { get; set; }
    /// <summary>"transfer" shows the transfer instructions; other values name a payment service a plugin adds.</summary>
    [Field("Payment service", Order = 4), MaxLength(32)] public string Gateway { get; set; } = "transfer";
    [Field("Link", Order = 100, ReadOnly = true), MaxLength(512)] public string? Link { get; set; }
    [Field("Paid", Order = 101, List = true, ReadOnly = true)] public decimal Paid { get; set; }
    [Field("Receipt", Order = 102, ReadOnly = true), MaxLength(64)] public string? PaymentNo { get; set; }
    [MaxLength(64)] public string? Token { get; set; }
    public override decimal ApprovalAmount => Amount;
}
