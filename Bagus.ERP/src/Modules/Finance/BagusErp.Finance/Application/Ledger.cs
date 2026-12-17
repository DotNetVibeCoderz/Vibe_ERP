using BagusErp.Abstractions;
using BagusErp.Finance.Contracts;
using BagusErp.Finance.Domain;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Documents;
using BagusErp.Kernel.Platform;
using Microsoft.EntityFrameworkCore;

namespace BagusErp.Finance.Application;

public sealed class Ledger(ErpDbContext db, ErpContext ctx, NumberingService numbers) : ILedger
{
    public async Task PostAsync(PostingRequest r, CancellationToken ct = default)
    {
        if (db.Database.CurrentTransaction is null) throw new InvalidOperationException("Posting needs the document's transaction.");
        await CheckPeriodAsync(r.Date, ct);
        var currency = await BaseCurrencyAsync(ct);
        var keys = r.Lines.Where(l => l.AccountId is null).Select(l => l.AccountKey).Append(AccountKeys.FxGainLoss).Distinct().ToArray();
        var accounts = (await db.Set<Account>().AsNoTracking().Where(a => a.Active && a.SystemKey != null && keys.Contains(a.SystemKey)).ToListAsync(ct)).GroupBy(a => a.SystemKey!).ToDictionary(g => g.Key, g => g.First().Id);
        Guid Resolve(string key) => accounts.TryGetValue(key, out var id) ? id : throw new BusinessRuleException($"No account has the posting key '{key}'. Set it in the chart of accounts.");

        var resolved = r.Lines.Select(l => (Line: l, Account: l.AccountId ?? Resolve(l.AccountKey))).ToList();
        var ids = resolved.Select(x => x.Account).Distinct().ToArray();
        var info = await db.Set<Account>().AsNoTracking().Where(a => ids.Contains(a.Id)).ToDictionaryAsync(a => a.Id, ct);
        bool Result(Guid account) => info.TryGetValue(account, out var a) && a.Type is AccountType.Revenue or AccountType.Expense;
        var lines = resolved.GroupBy(x => (x.Account, x.Line.PartnerId, x.Line.Description, CostCenter: x.Line.CostCenterId ?? (Result(x.Account) ? r.CostCenterId : null)))
            .Select(g => (g.Key.Account, g.Key.PartnerId, g.Key.Description, g.Key.CostCenter, Amount: Money.RoundFor(g.Sum(x => x.Line.Amount), currency))).Where(l => l.Amount != 0).ToList();
        if (lines.Where(l => l.CostCenter is null && info.GetValueOrDefault(l.Account)?.RequireCostCenter == true).Select(l => (Guid?)l.Account).FirstOrDefault() is { } bare) throw new BusinessRuleException($"Account {info[bare].Code} needs a cost center. Choose one on {r.SourceNo}.");
        if (lines.Count == 0) return;
        var difference = lines.Sum(l => l.Amount);
        if (difference != 0)
        {
            // Converting each line separately can leave a few units of rounding; anything larger is a bug in the caller.
            if (Math.Abs(difference) > r.Lines.Count * (Money.Decimals(currency) == 0 ? 1m : 0.01m)) throw new BusinessRuleException($"The journal for {r.SourceNo} does not balance ({difference:N2}).");
            lines.Add((Resolve(AccountKeys.FxGainLoss), null, "Rounding", null, -difference));
        }
        await AddAsync(r.Date, r.Description, r.SourceType, r.SourceId, r.SourceNo, null, Book.All,
            lines.Select(l => new JournalLine { AccountId = l.Account, PartnerId = l.PartnerId, Description = l.Description, CostCenterId = l.CostCenter, Debit = Math.Max(l.Amount, 0), Credit = Math.Max(-l.Amount, 0) }), ct);
    }

    public async Task ReverseAsync(string sourceType, Guid sourceId, DateOnly date, CancellationToken ct = default)
    {
        var entries = await db.Set<JournalEntry>().AsNoTracking().Where(j => j.SourceType == sourceType && j.SourceId == sourceId && j.PostedAt != null).ToListAsync(ct);
        var done = entries.Where(j => j.ReversalOfId is not null).Select(j => j.ReversalOfId).ToHashSet();
        foreach (var j in entries.Where(j => j.ReversalOfId is null && !done.Contains(j.Id))) await ReverseEntryAsync(j, date, ct);
    }

    /// <summary>The logical account, or the fallback when the chart of accounts has none for it.</summary>
    public async Task<string> KeyOrAsync(string key, string fallback, CancellationToken ct) =>
        await db.Set<Account>().AnyAsync(a => a.Active && a.SystemKey == key, ct) ? key : fallback;

    internal async Task ReverseEntryAsync(JournalEntry j, DateOnly date, CancellationToken ct)
    {
        if (date < j.Date) date = j.Date;
        await CheckPeriodAsync(date, ct);
        await AddAsync(date, $"Reversal of {j.DocNo}", j.SourceType, j.SourceId, j.SourceNo ?? j.DocNo, j.Id, j.Book,
            j.Lines.OrderBy(l => l.LineNo).Select(l => new JournalLine { AccountId = l.AccountId, PartnerId = l.PartnerId, Description = l.Description, CostCenterId = l.CostCenterId, Debit = l.Credit, Credit = l.Debit }), ct);
    }

    private async Task AddAsync(DateOnly date, string description, string? type, Guid? id, string? no, Guid? reversalOf, Book book, IEnumerable<JournalLine> lines, CancellationToken ct)
    {
        var j = new JournalEntry
        {
            CompanyId = ctx.CompanyId, BranchId = ctx.BranchId, CreatedByUserId = ctx.UserId, Date = date, Description = description, SourceType = type, SourceId = id, SourceNo = no,
            IsAuto = true, Status = DocumentStatus.Posted, PostedAt = DateTime.UtcNow, PostedBy = ctx.UserName, ReversalOfId = reversalOf, Book = book, Lines = [.. lines]
        };
        for (var i = 0; i < j.Lines.Count; i++) j.Lines[i].LineNo = i + 1;
        j.Total = j.Lines.Sum(l => l.Debit);
        // The number is shared by everyone who posts. Write everything else first, so it is locked for as short as possible.
        if (db.ChangeTracker.HasChanges()) await db.SaveChangesAsync(ct);
        j.DocNo = await numbers.NextAsync("journals", "JV", date, ct);
        db.Add(j);
        await db.SaveChangesAsync(ct);
    }

    public async Task CheckPeriodAsync(DateOnly date, CancellationToken ct)
    {
        if (await db.Set<FiscalPeriod>().AnyAsync(p => p.Year == date.Year && p.Month == date.Month, ct)) throw new BusinessRuleException($"The period {date:yyyy-MM} is closed.");
    }

    public async Task<string> BaseCurrencyAsync(CancellationToken ct = default)
    {
        var id = ctx.CompanyId;
        return await db.Set<Company>().Where(c => c.Id == id).Select(c => c.Currency).FirstAsync(ct);
    }
}

public sealed class PeriodService(ErpDbContext db, ErpContext ctx)
{
    public Task<List<FiscalPeriod>> ClosedAsync(CancellationToken ct = default) => db.Set<FiscalPeriod>().AsNoTracking().OrderByDescending(p => p.Year).ThenByDescending(p => p.Month).ToListAsync(ct);

    public async Task CloseAsync(int year, int month, CancellationToken ct = default)
    {
        ctx.Require("finance.periods.close");
        if (month is < 1 or > 12) throw new ValidationException("The month is not valid.");
        var from = new DateOnly(year, month, 1);
        var to = from.AddMonths(1).AddDays(-1);
        var open = await db.Set<JournalEntry>().CountAsync(j => j.Date >= from && j.Date <= to && (j.Status == DocumentStatus.Draft || j.Status == DocumentStatus.Submitted || j.Status == DocumentStatus.Approved), ct);
        if (open > 0) throw new BusinessRuleException($"{open} journals in this period are not posted yet.");
        if (await db.Set<FiscalPeriod>().AnyAsync(p => p.Year == year && p.Month == month, ct)) return;
        db.Add(new FiscalPeriod { Year = year, Month = month, ClosedAt = DateTime.UtcNow, ClosedBy = ctx.UserName });
        await db.SaveChangesAsync(ct);
    }

    public async Task ReopenAsync(int year, int month, CancellationToken ct = default)
    {
        ctx.Require("finance.periods.reopen");
        if (await db.Set<FiscalPeriod>().FirstOrDefaultAsync(p => p.Year == year && p.Month == month, ct) is { } p) { db.Remove(p); await db.SaveChangesAsync(ct); }
    }
}

public sealed class TaxService(ErpDbContext db, ErpContext ctx, ErpCache cache) : ITaxCalculator, ITaxTables
{
    private readonly Dictionary<string, TaxRule?> _rules = [];

    public async Task<TaxResult> CalculateAsync(string taxCode, decimal amount, DateOnly date, string currency, CancellationToken ct = default) => Calculate(await RuleAsync(taxCode, ct), amount, date, currency);

    public async Task<TaxRule> RuleAsync(string taxCode, CancellationToken ct = default)
    {
        if (!_rules.TryGetValue(taxCode, out var rule)) _rules[taxCode] = rule = await cache.GetAsync(ctx, $"tax-rule:{taxCode}", [typeof(TaxRule)], TimeSpan.FromMinutes(10),
                () => db.Set<TaxRule>().AsNoTracking().FirstOrDefaultAsync(r => r.Code == taxCode, ct), ct);
        return rule ?? throw new ValidationException($"Unknown tax code '{taxCode}'.");
    }

    /// <summary>Tax to withhold. It is higher for a party without a tax ID.</summary>
    public async Task<TaxResult> WithholdAsync(string taxCode, decimal amount, DateOnly date, string currency, bool hasTaxId, CancellationToken ct = default)
    {
        var rule = await RuleAsync(taxCode, ct);
        if (rule.Kind != TaxKind.Withholding) throw new ValidationException($"{rule.Code} is not a withholding tax.");
        var r = Calculate(rule, amount, date, currency);
        var surcharge = hasTaxId ? 0 : rule.Lines.Where(l => l.EffectiveFrom <= date).MaxBy(l => l.EffectiveFrom)!.NoTaxIdSurcharge;
        return r with { Tax = Money.RoundFor(r.Tax * (1 + surcharge / 100), currency) };
    }

    public static TaxResult Calculate(TaxRule rule, decimal amount, DateOnly date, string currency)
    {
        var rate = rule.Lines.Where(l => l.EffectiveFrom <= date).MaxBy(l => l.EffectiveFrom) ?? throw new BusinessRuleException($"Tax {rule.Code} has no rate for {date:yyyy-MM-dd}.");
        // The tax is computed from the unrounded base: 12% × 11/12 must equal exactly 11%.
        var exact = amount * rate.BaseNumerator / rate.BaseDenominator;
        var luxury = Money.RoundFor(amount * rate.LuxuryRate / 100m, currency);
        return new TaxResult(Money.RoundFor(exact, currency), Money.RoundFor(amount * rate.BaseNumerator * rate.Rate / (rate.BaseDenominator * 100m), currency) + luxury, luxury);
    }

    public async Task<IReadOnlyList<TaxBracket>> GetAsync(string code, DateOnly date, CancellationToken ct = default)
    {
        var table = await cache.GetAsync(ctx, $"tax-table:{code}", [typeof(TaxTable)], TimeSpan.FromMinutes(10),
            () => db.Set<TaxTable>().AsNoTracking().FirstOrDefaultAsync(t => t.Code == code, ct), ct) ?? throw new BusinessRuleException($"Tax table '{code}' is missing.");
        var from = table.Lines.Where(l => l.EffectiveFrom <= date).Select(l => l.EffectiveFrom).DefaultIfEmpty().Max();
        var rows = table.Lines.Where(l => l.EffectiveFrom == from).OrderBy(l => l.UpTo ?? decimal.MaxValue).Select(l => new TaxBracket(l.UpTo, l.Rate)).ToList();
        return rows.Count > 0 ? rows : throw new BusinessRuleException($"Tax table '{code}' has no rows for {date:yyyy-MM-dd}.");
    }
}

public sealed class Subledger(ErpDbContext db) : ISubledger
{
    public async Task<Guid> OpenAsync(OpenItemRequest r, CancellationToken ct = default)
    {
        var partner = await db.Set<Partner>().Where(p => p.Id == r.PartnerId).Select(p => p.Name).FirstAsync(ct);
        var parts = r.Instalments is { Count: > 1 } list ? list : [(r.DueDate, r.Amount)];
        if (parts.Sum(p => p.Amount) != r.Amount) throw new InvalidOperationException("The instalments do not add up to the amount.");
        var items = parts.Select((p, i) => new OpenItem
        {
            Code = parts.Count > 1 ? $"{r.DocNo}/{i + 1}" : r.DocNo, Name = $"{partner} · {r.Currency} {p.Amount:N0}", Kind = r.Kind, PartnerId = r.PartnerId, Date = r.Date, DueDate = p.Due,
            Currency = r.Currency, ExchangeRate = r.ExchangeRate, Amount = p.Amount, DocType = r.DocType, DocId = r.DocId, Active = p.Amount != 0
        }).ToList();
        db.AddRange(items);
        await db.SaveChangesAsync(ct);
        return items[0].Id;
    }

    private Task<List<OpenItem>> ItemsAsync(string docType, Guid docId, CancellationToken ct) =>
        db.Set<OpenItem>().Where(i => i.DocType == docType && i.DocId == docId).OrderBy(i => i.DueDate).ThenBy(i => i.Code).ToListAsync(ct);

    public async Task VoidAsync(string docType, Guid docId, CancellationToken ct = default)
    {
        var items = await ItemsAsync(docType, docId, ct);
        if (items.Find(i => i.Paid != 0) is { } paid) throw new BusinessRuleException($"{paid.Code} has payments. Cancel them first.");
        foreach (var item in items) (item.Amount, item.Active) = (0, false);
        await db.SaveChangesAsync(ct);
    }

    public async Task<decimal> SettleAsync(string docType, Guid docId, decimal amount, CancellationToken ct = default)
    {
        if (amount == 0) return 0;
        var items = await ItemsAsync(docType, docId, ct);
        var settled = 0m;
        // A credit reduces the last instalments first; undoing it gives back the earliest first.
        foreach (var item in amount > 0 ? Enumerable.Reverse(items) : items)
        {
            var left = Math.Abs(amount) - settled;
            if (left <= 0) break;
            var take = amount > 0 ? Math.Min(left, item.Amount - item.Paid) : Math.Min(left, item.Paid);
            if (take <= 0) continue;
            item.Paid += amount > 0 ? take : -take;
            item.Active = item.Paid < item.Amount;
            settled += take;
        }
        await db.SaveChangesAsync(ct);
        return amount > 0 ? settled : -settled;
    }

    public async Task<Guid?> FindAsync(string docType, Guid docId, CancellationToken ct = default) =>
        (await db.Set<OpenItem>().AsNoTracking().Where(i => i.DocType == docType && i.DocId == docId).OrderBy(i => !i.Active).ThenBy(i => i.DueDate).ThenBy(i => i.Code).FirstOrDefaultAsync(ct))?.Id;

    public async Task<IReadOnlySet<Guid>> SettledAsync(string docType, IReadOnlyCollection<Guid> docIds, CancellationToken ct = default) =>
        docIds.Count == 0 ? new HashSet<Guid>() : (await db.Set<OpenItem>().Where(i => i.DocType == docType && docIds.Contains(i.DocId)).Select(i => new { i.DocId, Open = i.Paid < i.Amount }).ToListAsync(ct))
            .GroupBy(i => i.DocId).Where(g => g.All(i => !i.Open)).Select(g => g.Key).ToHashSet();

    public async Task<decimal> ExposureAsync(Guid partnerId, OpenItemKind kind, CancellationToken ct = default) =>
        (await db.Set<OpenItem>().Where(i => i.PartnerId == partnerId && i.Kind == kind && i.Active).Select(i => new { i.Amount, i.Paid, i.ExchangeRate }).ToListAsync(ct)).Sum(i => (i.Amount - i.Paid) * i.ExchangeRate);
}
