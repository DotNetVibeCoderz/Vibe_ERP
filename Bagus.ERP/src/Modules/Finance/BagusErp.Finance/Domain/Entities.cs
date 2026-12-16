using System.ComponentModel.DataAnnotations;
using BagusErp.Abstractions;
using BagusErp.Finance.Contracts;
using Microsoft.EntityFrameworkCore;

namespace BagusErp.Finance.Domain;

public enum AccountType { Asset, Liability, Equity, Revenue, Expense }
public enum CashFlowClass { Operating, Investing, Financing }

/// <summary>Chart of accounts, shared by all companies of a tenant so they can be consolidated.</summary>
[ErpType("accounts", "Chart of accounts", Icon = "AccountTree")]
public sealed class Account : MasterEntity
{
    [Field("Type", Order = 1, List = true, Required = true)] public AccountType Type { get; set; }
    [Field("Cash or bank", Order = 2, List = true)] public bool IsCash { get; set; }
    [Field("Cash flow class", Order = 3)] public CashFlowClass CashFlow { get; set; }
    /// <summary>Logical account this one serves, see <see cref="AccountKeys"/>.</summary>
    [Field("Posting key", Order = 4, List = true), MaxLength(64)] public string? SystemKey { get; set; }
}

/// <summary>Which ledger a journal belongs to. "All" journals count in both books.</summary>
public enum Book { All, Commercial, Fiscal }

[ErpType("journals", "Journals", Prefix = "JV", Icon = "MenuBook")]
public sealed class JournalEntry : Document
{
    [Field("Description", Order = 1, List = true, Required = true)] public string Description { get; set; } = "";
    [Field("Book", Order = 2, List = true)] public Book Book { get; set; }
    [Field("Automatic", Order = 3, List = true, ReadOnly = true)] public bool IsAuto { get; set; }
    [Field("Source", Order = 4, List = true, ReadOnly = true), MaxLength(64)] public string? SourceNo { get; set; }
    [Field("Total", Order = 100, List = true, ReadOnly = true)] public decimal Total { get; set; }
    public Guid? ReversalOfId { get; set; }
    public List<JournalLine> Lines { get; set; } = [];
    public override decimal ApprovalAmount => Total;
}

public sealed class JournalLine : DocumentLine
{
    [Field("Account", Order = 1, Required = true, Ref = "accounts")] public Guid AccountId { get; set; }
    [Field("Description", Order = 2)] public string? Description { get; set; }
    [Field("Partner", Order = 3, Ref = "partners")] public Guid? PartnerId { get; set; }
    [Field("Debit", Order = 4)] public decimal Debit { get; set; }
    [Field("Credit", Order = 5)] public decimal Credit { get; set; }
}

public sealed class FiscalPeriod : TenantEntity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public int Year { get; set; }
    public int Month { get; set; }
    public DateTime ClosedAt { get; set; }
    public string ClosedBy { get; set; } = "";
}

public enum TaxKind { Vat, Withholding }

/// <summary>Tax code with one line per effective date. Old transactions keep using the line of their own date.</summary>
[ErpType("tax-rules", "Tax rules", Icon = "Percent")]
public sealed class TaxRule : MasterEntity
{
    [Field("Kind", Order = 1, List = true)] public TaxKind Kind { get; set; }
    /// <summary>Kode transaksi faktur pajak, e.g. 04.</summary>
    [Field("Transaction code", Order = 2, List = true), MaxLength(8)] public string? TransactionCode { get; set; }
    public List<TaxRate> Lines { get; set; } = [];
}

public sealed class TaxRate : DocumentLine
{
    [Field("Effective from", Order = 1, Required = true)] public DateOnly EffectiveFrom { get; set; }
    [Field("Rate %", Order = 2), Precision(9, 4)] public decimal Rate { get; set; }
    /// <summary>The tax base is amount × numerator / denominator, e.g. 11/12 for DPP nilai lain.</summary>
    [Field("Base numerator", Order = 3)] public int BaseNumerator { get; set; } = 1;
    [Field("Base denominator", Order = 4)] public int BaseDenominator { get; set; } = 1;
}

[ErpType("tax-tables", "Tax tables", Icon = "TableRows")]
public sealed class TaxTable : MasterEntity
{
    public List<TaxTableRow> Lines { get; set; } = [];
}

public sealed class TaxTableRow : DocumentLine
{
    [Field("Effective from", Order = 1, Required = true)] public DateOnly EffectiveFrom { get; set; }
    /// <summary>Upper bound, inclusive. Empty for the last row.</summary>
    [Field("Up to", Order = 2)] public decimal? UpTo { get; set; }
    [Field("Rate %", Order = 3), Precision(9, 4)] public decimal Rate { get; set; }
}

/// <summary>Open receivable or payable. Code is the invoice number.</summary>
[ErpType("open-items", "Open items", ReadOnly = true, Icon = "PendingActions")]
public sealed class OpenItem : MasterEntity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    [Field("Kind", Order = 1, List = true)] public OpenItemKind Kind { get; set; }
    [Field("Partner", Order = 2, List = true, Ref = "partners")] public Guid PartnerId { get; set; }
    [Field("Date", Order = 3, List = true)] public DateOnly Date { get; set; }
    [Field("Due date", Order = 4, List = true)] public DateOnly DueDate { get; set; }
    [Field("Currency", Order = 5), MaxLength(3)] public string Currency { get; set; } = "IDR";
    [Precision(19, 8)] public decimal ExchangeRate { get; set; } = 1;
    [Field("Amount", Order = 6, List = true)] public decimal Amount { get; set; }
    [Field("Paid", Order = 7, List = true)] public decimal Paid { get; set; }
    [MaxLength(64)] public string DocType { get; set; } = "";
    public Guid DocId { get; set; }
}

public enum PaymentDirection { Receive, Pay }

[ErpType("payments", "Payments", Prefix = "PAY", Icon = "Payments")]
public sealed class Payment : Document
{
    [Field("Direction", Order = 1, List = true)] public PaymentDirection Direction { get; set; }
    [Field("Partner", Order = 2, List = true, Required = true, Ref = "partners")] public Guid PartnerId { get; set; }
    [Field("Cash or bank account", Order = 3, Required = true, Ref = "accounts")] public Guid AccountId { get; set; }
    [Field("Currency", Order = 4), MaxLength(3)] public string Currency { get; set; } = "IDR";
    [Field("Exchange rate", Order = 5), Precision(19, 8)] public decimal ExchangeRate { get; set; } = 1;
    [Field("Amount", Order = 6, List = true, Required = true)] public decimal Amount { get; set; }
    [Field("Withholding tax (PPh)", Order = 7)] public decimal Withholding { get; set; }
    [Field("Reference", Order = 8), MaxLength(128)] public string? Reference { get; set; }
    public List<PaymentLine> Lines { get; set; } = [];
    public override decimal ApprovalAmount => Amount * ExchangeRate;
}

public sealed class PaymentLine : DocumentLine
{
    [Field("Invoice", Order = 1, Required = true, Ref = "open-items")] public Guid OpenItemId { get; set; }
    [Field("Amount", Order = 2, Required = true)] public decimal Amount { get; set; }
}

[ErpType("fixed-assets", "Fixed assets", Icon = "Apartment")]
public sealed class FixedAsset : MasterEntity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    [Field("Acquired on", Order = 1, List = true, Required = true)] public DateOnly AcquiredOn { get; set; } = DateOnly.FromDateTime(DateTime.UtcNow);
    [Field("Cost", Order = 2, List = true)] public decimal Cost { get; set; }
    [Field("Residual value", Order = 3)] public decimal Salvage { get; set; }
    [Field("Useful life (months)", Order = 4)] public int LifeMonths { get; set; } = 48;
    [Field("Asset account", Order = 5, Required = true, Ref = "accounts")] public Guid AssetAccountId { get; set; }
    [Field("Accumulated depreciation account", Order = 6, Required = true, Ref = "accounts")] public Guid AccumulatedAccountId { get; set; }
    [Field("Depreciation expense account", Order = 7, Required = true, Ref = "accounts")] public Guid ExpenseAccountId { get; set; }
    [Field("Months depreciated", Order = 8, ReadOnly = true)] public int DepreciatedMonths { get; set; }
    [Field("Accumulated depreciation", Order = 9, List = true, ReadOnly = true)] public decimal Accumulated { get; set; }
}

[ErpType("budgets", "Budgets", Icon = "Savings")]
public sealed class Budget : MasterEntity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    [Field("Account", Order = 1, List = true, Required = true, Ref = "accounts")] public Guid AccountId { get; set; }
    [Field("Year", Order = 2, List = true)] public int Year { get; set; } = DateTime.UtcNow.Year;
    [Field("Annual amount", Order = 3, List = true)] public decimal Amount { get; set; }
}

[ErpType("bank-statements", "Bank statements", Prefix = "BST", Icon = "AccountBalance")]
public sealed class BankStatement : Document
{
    [Field("Bank account", Order = 1, List = true, Required = true, Ref = "accounts")] public Guid AccountId { get; set; }
    [Field("Closing balance", Order = 2)] public decimal ClosingBalance { get; set; }
    [Field("Unmatched lines", Order = 100, List = true, ReadOnly = true)] public int Unmatched { get; set; }
    public List<BankStatementLine> Lines { get; set; } = [];
}

public sealed class BankStatementLine : DocumentLine
{
    [Field("Date", Order = 1, Required = true)] public DateOnly Date { get; set; }
    [Field("Description", Order = 2)] public string? Description { get; set; }
    /// <summary>Positive for money in, negative for money out.</summary>
    [Field("Amount (+ in, - out)", Order = 3)] public decimal Amount { get; set; }
    [Field("Matched journal", Order = 4, ReadOnly = true), MaxLength(64)] public string? MatchedJournal { get; set; }
    public Guid? JournalLineId { get; set; }
}
