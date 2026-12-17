using BagusErp.Abstractions;

namespace BagusErp.Finance.Contracts;

/// <summary>Logical accounts. The chart of accounts maps each one to a real account.</summary>
public static class AccountKeys
{
    public const string Receivable = "receivable", Payable = "payable", Cash = "cash", Bank = "bank", Inventory = "inventory",
        GoodsReceivedNotInvoiced = "grni", Wip = "wip", Sales = "sales", ServiceRevenue = "service-revenue", Cogs = "cogs",
        Expense = "expense", VatOut = "vat-out", VatIn = "vat-in", WithholdingPayable = "wht-payable", WithholdingPrepaid = "wht-prepaid",
        PriceVariance = "price-variance", StockAdjustment = "stock-adjustment", FxGainLoss = "fx", CustomerAdvance = "customer-advance",
        VendorAdvance = "vendor-advance", OverheadAbsorbed = "overhead-absorbed", SalaryExpense = "salary-expense", BpjsExpense = "bpjs-expense",
        SalaryPayable = "salary-payable", Pph21Payable = "pph21-payable", BpjsPayable = "bpjs-payable", RetainedEarnings = "retained-earnings",
        LuxuryTaxPayable = "luxury-tax-payable", FxUnrealised = "fx-unrealised", CommissionExpense = "commission-expense", CommissionPayable = "commission-payable",
        DeferredRevenue = "deferred-revenue", PrepaidExpense = "prepaid-expense", EmployeeAdvance = "employee-advance", EmployeePayable = "employee-payable",
        LoanPayable = "loan-payable", InterestExpense = "interest-expense", CashOverShort = "cash-over-short", EmployeeLoan = "employee-loan";
}

/// <summary>One journal line in base currency. Positive is debit, negative is credit.</summary>
/// <param name="CostCenterId">For revenue and expense; without it the cost center of the request is used.</param>
public sealed record PostingLine(string AccountKey, decimal Amount, string? Description = null, Guid? PartnerId = null, Guid? AccountId = null, Guid? CostCenterId = null);

/// <param name="CostCenterId">Given to every revenue and expense line that has none of its own.</param>
public sealed record PostingRequest(string SourceType, Guid SourceId, string SourceNo, DateOnly Date, string Description, IReadOnlyList<PostingLine> Lines, Guid? CostCenterId = null);

/// <summary>Posting engine. Must be called inside the document's transaction.</summary>
public interface ILedger
{
    Task PostAsync(PostingRequest request, CancellationToken ct = default);
    /// <summary>Writes reversing journals for everything the source posted.</summary>
    Task ReverseAsync(string sourceType, Guid sourceId, DateOnly date, CancellationToken ct = default);
    Task<string> BaseCurrencyAsync(CancellationToken ct = default);
}

/// <summary>Books revenue or cost that was put on the balance sheet in equal parts at the end of each month, all at once and with the same source, so cancelling the document takes back every part.</summary>
public static class Deferrals
{
    public const int MaxMonths = 120;

    /// <summary>Equal parts on the last day of each month, starting with the month of the date. Working from running totals makes the parts add up exactly.</summary>
    public static IEnumerable<(DateOnly Date, decimal Amount)> Spread(decimal amount, DateOnly from, int months, int decimals)
    {
        for (var i = 0; i < months; i++)
        {
            var month = new DateOnly(from.Year, from.Month, 1).AddMonths(i);
            yield return (month.AddMonths(1).AddDays(-1), Money.Round(amount * (i + 1) / months, decimals) - Money.Round(amount * i / months, decimals));
        }
    }

    /// <param name="Balance">The account that held the amount: deferred revenue or prepaid expense.</param>
    public static async Task PostAsync(ILedger ledger, string sourceType, Guid sourceId, string sourceNo, DateOnly date, IEnumerable<(string Result, decimal Amount, int Months)> lines, string balance, Guid? costCenter, CancellationToken ct)
    {
        var decimals = Money.Decimals(await ledger.BaseCurrencyAsync(ct));
        var parts = lines.SelectMany(l => Spread(l.Amount, date, l.Months, decimals).Select(p => (p.Date, l.Result, p.Amount)));
        foreach (var month in parts.GroupBy(p => p.Date).OrderBy(g => g.Key))
            await ledger.PostAsync(new(sourceType, sourceId, sourceNo, month.Key, $"{sourceNo}, part of {month.Key:MMM yyyy}",
                [.. month.Select(p => new PostingLine(p.Result, p.Amount)), new(balance, -month.Sum(p => p.Amount))], costCenter), ct);
    }
}

public enum OpenItemKind { Receivable, Payable }

/// <param name="Instalments">Parts with their own due dates that add up to the amount; each becomes an open item.</param>
public sealed record OpenItemRequest(OpenItemKind Kind, Guid PartnerId, string DocType, Guid DocId, string DocNo, DateOnly Date, DateOnly DueDate, string Currency, decimal ExchangeRate, decimal Amount, IReadOnlyList<(DateOnly Due, decimal Amount)>? Instalments = null);

/// <summary>Receivable and payable subledger.</summary>
public interface ISubledger
{
    Task<Guid> OpenAsync(OpenItemRequest request, CancellationToken ct = default);
    /// <summary>Closes the item of a cancelled invoice. Fails when payments are allocated to it.</summary>
    Task VoidAsync(string docType, Guid docId, CancellationToken ct = default);
    /// <summary>Settles up to the given amount of an invoice without money, for credit and debit notes, and returns what was settled. Negative undoes it. Instalments are settled from the last one back.</summary>
    Task<decimal> SettleAsync(string docType, Guid docId, decimal amount, CancellationToken ct = default);
    /// <summary>Id of the first unpaid open item of an invoice, or of its first one.</summary>
    Task<Guid?> FindAsync(string docType, Guid docId, CancellationToken ct = default);
    /// <summary>Which of these invoices have nothing left to pay.</summary>
    Task<IReadOnlySet<Guid>> SettledAsync(string docType, IReadOnlyCollection<Guid> docIds, CancellationToken ct = default);
    /// <summary>Open balance of a partner in base currency.</summary>
    Task<decimal> ExposureAsync(Guid partnerId, OpenItemKind kind, CancellationToken ct = default);
}

public sealed record AgingRow(Guid PartnerId, string Partner, decimal Current, decimal D30, decimal D60, decimal D90, decimal Over90)
{
    public decimal Total => Current + D30 + D60 + D90 + Over90;
}

public interface IFinanceQueries
{
    Task<IReadOnlyList<AgingRow>> AgingAsync(OpenItemKind kind, DateOnly asOf, CancellationToken ct = default);
    Task<(decimal Revenue, decimal Expense)> ProfitAsync(DateOnly from, DateOnly to, CancellationToken ct = default);
    Task<decimal> CashBalanceAsync(DateOnly asOf, CancellationToken ct = default);
    Task<IReadOnlyList<(Guid Id, string Name)>> CashAccountsAsync(CancellationToken ct = default);
}

/// <summary>Tax withheld from one payment. Issued: the company withheld it from a vendor. Received: a customer withheld it from the company.</summary>
public sealed record WithholdingInfo(string Number, bool Issued, DateOnly Date, Guid PartnerId, string TaxCode, string? ObjectCode, decimal Base, decimal Rate, decimal Tax, string DocumentNo, string? OfficialNo);

public interface IWithholdingQueries
{
    Task<IReadOnlyList<WithholdingInfo>> SlipsAsync(DateOnly from, DateOnly to, bool issued, CancellationToken ct = default);
}

public sealed record TaxBracket(decimal? UpTo, decimal Rate);

/// <summary>Effective-dated progressive or step tables, e.g. PPh 21.</summary>
public interface ITaxTables
{
    Task<IReadOnlyList<TaxBracket>> GetAsync(string code, DateOnly date, CancellationToken ct = default);
}
