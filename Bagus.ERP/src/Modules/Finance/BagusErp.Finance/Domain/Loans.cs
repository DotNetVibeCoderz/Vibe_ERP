using Microsoft.EntityFrameworkCore;
using System.ComponentModel.DataAnnotations;
using BagusErp.Abstractions;

namespace BagusErp.Finance.Domain;

public enum LoanMethod { Annuity, EqualPrincipal }

/// <summary>Money borrowed and paid back in instalments. Posting books the money received; each instalment is booked when it is paid.</summary>
[ErpType("loans", "Loans", Prefix = "LOAN", Icon = "AccountBalanceWallet")]
public sealed class Loan : Document
{
    [Field("Lender", Order = 1, List = true, Required = true, Ref = "partners")] public Guid LenderId { get; set; }
    [Field("Amount", Order = 2, List = true, Required = true)] public decimal Principal { get; set; }
    [Field("Interest % a year", Order = 3, List = true), Precision(9, 4)] public decimal RatePct { get; set; }
    [Field("Months", Order = 4, List = true, Required = true)] public int Months { get; set; } = 12;
    [Field("Instalments", Order = 5)] public LoanMethod Method { get; set; }
    [Field("Received in", Order = 6, Required = true, Ref = "accounts")] public Guid BankAccountId { get; set; }
    [Field("Still owed", Order = 100, List = true, ReadOnly = true)] public decimal Outstanding { get; set; }
    public List<LoanLine> Lines { get; set; } = [];
    public override decimal ApprovalAmount => Principal;
}

public sealed class LoanLine : DocumentLine
{
    [Field("Due", Order = 1, ReadOnly = true)] public DateOnly Due { get; set; }
    [Field("Principal", Order = 2, ReadOnly = true)] public decimal Principal { get; set; }
    [Field("Interest", Order = 3, ReadOnly = true)] public decimal Interest { get; set; }
    [Field("Paid with", Order = 4, ReadOnly = true), MaxLength(64)] public string? PaidWith { get; set; }
}

/// <summary>A guarantee a bank gave for the company, such as a tender or performance bond. Its end date is what matters.</summary>
[ErpType("bank-guarantees", "Bank guarantees", Icon = "VerifiedUser")]
public sealed class BankGuarantee : MasterEntity
{
    [Field("Bank", Order = 1, List = true, Required = true, Ref = "partners")] public Guid BankId { get; set; }
    [Field("In favour of", Order = 2, List = true, Ref = "partners")] public Guid? BeneficiaryId { get; set; }
    [Field("Amount", Order = 3, List = true)] public decimal Amount { get; set; }
    [Field("Currency", Order = 4), MaxLength(3)] public string Currency { get; set; } = "IDR";
    [Field("From", Order = 5, List = true)] public DateOnly From { get; set; } = ErpClock.DefaultToday;
    [Field("Until", Order = 6, List = true)] public DateOnly Until { get; set; } = ErpClock.DefaultToday.AddYears(1);
    [Field("Cash margin held", Order = 7)] public decimal Margin { get; set; }
    [Field("Purpose", Order = 8, Multiline = true)] public string? Purpose { get; set; }
}

/// <summary>An owner of shares. The register lists holdings and their part of all shares.</summary>
[ErpType("shareholders", "Shareholders", Icon = "Groups")]
public sealed class Shareholder : MasterEntity
{
    [Field("Partner", Order = 1, Ref = "partners")] public Guid? PartnerId { get; set; }
    [Field("Tax ID (NPWP)", Order = 2), MaxLength(32)] public string? TaxId { get; set; }
    [Field("Shares", Order = 3, List = true)] public long Shares { get; set; }
    [Field("Nominal value a share", Order = 4)] public decimal Nominal { get; set; }
    [Field("Since", Order = 5, List = true)] public DateOnly? Since { get; set; }
}
