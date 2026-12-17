using BagusErp.Abstractions;
using BagusErp.Finance.Contracts;
using BagusErp.Finance.Domain;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Documents;
using BagusErp.Kernel.Platform;
using Microsoft.EntityFrameworkCore;

namespace BagusErp.Finance.Application;

public sealed class JournalHandler(ErpDbContext db, Ledger ledger) : DocumentHandler<JournalEntry>
{
    protected override async Task BeforeSaveAsync(JournalEntry j, CancellationToken ct)
    {
        await ledger.CheckPeriodAsync(j.Date, ct);
        j.Total = j.Lines.Sum(l => l.Debit);
    }

    protected override async Task ValidateAsync(JournalEntry j, CancellationToken ct)
    {
        if (j.Lines.Count < 2) throw new ValidationException("A journal needs at least two lines.");
        if (j.Lines.Any(l => l.Debit < 0 || l.Credit < 0 || (l.Debit != 0) == (l.Credit != 0))) throw new ValidationException("Each line needs either a debit or a credit, greater than zero.");
        var difference = j.Lines.Sum(l => l.Debit - l.Credit);
        if (difference != 0) throw new ValidationException($"Debit and credit differ by {difference:N2}.");
        if (j.ReverseOn <= j.Date) throw new ValidationException("The reversal must be after the journal.");
        var ids = j.Lines.Select(l => l.AccountId).Distinct().ToArray();
        var accounts = await db.Set<Account>().AsNoTracking().Where(a => ids.Contains(a.Id) && a.Active).ToDictionaryAsync(a => a.Id, ct);
        if (accounts.Count != ids.Length) throw new ValidationException("An account is missing or inactive.");
        if (j.Lines.Find(l => l.CostCenterId is null && accounts[l.AccountId].RequireCostCenter) is { } bare) throw new ValidationException($"Line {bare.LineNo}: account {accounts[bare.AccountId].Code} needs a cost center.");
    }

    protected override async Task PostAsync(JournalEntry j, CancellationToken ct)
    {
        await ledger.CheckPeriodAsync(j.Date, ct);
        if (j.ReverseOn is { } date) await ledger.ReverseEntryAsync(j, date, ct);
    }

    protected override async Task CancelAsync(JournalEntry j, CancellationToken ct)
    {
        if (j.IsAuto) throw new BusinessRuleException($"{j.DocNo} was created automatically. Cancel {j.SourceNo} instead.");
        var id = j.Id;
        // A journal that reversed itself is already undone; what is left to undo is nothing but the days in between, so both are taken back.
        foreach (var reversal in await db.Set<JournalEntry>().AsNoTracking().Where(x => x.ReversalOfId == id && x.PostedAt != null).ToListAsync(ct)) await ledger.ReverseEntryAsync(reversal, reversal.Date, ct);
        await ledger.ReverseEntryAsync(j, j.ReverseOn is null ? db.Today : j.Date, ct);
    }
}

public sealed class PaymentHandler(ErpDbContext db, ILedger ledger, TaxService tax, NumberingService numbers) : DocumentHandler<Payment>
{
    protected override async Task BeforeSaveAsync(Payment p, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(p.WithholdingCode) || p.WithholdingBase <= 0) return;
        // Their own slip has the last word when a customer withholds; only fill in what is empty.
        if (p.Direction == PaymentDirection.Receive && p.Withholding != 0) return;
        p.Withholding = (await tax.WithholdAsync(p.WithholdingCode, p.WithholdingBase, p.Date, p.Currency, p.Direction == PaymentDirection.Receive || await HasTaxIdAsync(p.PartnerId, ct), ct)).Tax;
    }

    private async Task<bool> HasTaxIdAsync(Guid partner, CancellationToken ct) => !string.IsNullOrWhiteSpace(await db.Set<Partner>().Where(x => x.Id == partner).Select(x => x.TaxId).FirstOrDefaultAsync(ct));

    protected override async Task ValidateAsync(Payment p, CancellationToken ct)
    {
        if (p.Amount <= 0 || p.Withholding < 0 || p.ExchangeRate <= 0) throw new ValidationException("The amount is not valid.");
        if (!await db.Set<Account>().AnyAsync(a => a.Id == p.AccountId && a.IsCash && a.Active, ct)) throw new ValidationException("Choose a cash or bank account.");
        if (p.Lines.Any(l => l.Amount <= 0) || p.Lines.Select(l => l.OpenItemId).Distinct().Count() != p.Lines.Count) throw new ValidationException("List each invoice once, with an amount greater than zero.");
        if (p.Lines.Sum(l => l.Amount) > p.Amount + p.Withholding) throw new ValidationException("The allocated amount is more than the payment.");
        await ItemsAsync(p, ct);
    }

    private async Task<Dictionary<Guid, OpenItem>> ItemsAsync(Payment p, CancellationToken ct)
    {
        var kind = p.Direction == PaymentDirection.Receive ? OpenItemKind.Receivable : OpenItemKind.Payable;
        var ids = p.Lines.Select(l => l.OpenItemId).ToArray();
        var items = await db.Set<OpenItem>().Where(i => ids.Contains(i.Id)).ToDictionaryAsync(i => i.Id, ct);
        foreach (var l in p.Lines)
        {
            if (!items.TryGetValue(l.OpenItemId, out var i) || i.PartnerId != p.PartnerId || i.Kind != kind) throw new ValidationException($"Line {l.LineNo}: the invoice does not belong to this partner.");
            if (i.Currency != p.Currency) throw new ValidationException($"Line {l.LineNo}: {i.Code} is in {i.Currency}.");
            if (p.Status != DocumentStatus.Posted && l.Amount > i.Amount - i.Paid) throw new BusinessRuleException($"{i.Code} has only {i.Amount - i.Paid:N2} open.");
        }
        return items;
    }

    protected override async Task PostAsync(Payment p, CancellationToken ct)
    {
        var items = await ItemsAsync(p, ct);
        var receive = p.Direction == PaymentDirection.Receive;
        var sign = receive ? 1 : -1;
        var lines = new List<PostingLine>
        {
            new("", sign * p.Amount * p.ExchangeRate, p.Reference, null, p.AccountId),
            new(receive ? AccountKeys.WithholdingPrepaid : AccountKeys.WithholdingPayable, sign * p.Withholding * p.ExchangeRate)
        };
        foreach (var l in p.Lines)
        {
            var i = items[l.OpenItemId];
            i.Paid += l.Amount;
            i.Active = i.Paid < i.Amount;
            lines.Add(new(receive ? AccountKeys.Receivable : AccountKeys.Payable, -sign * l.Amount * i.ExchangeRate, i.Code, p.PartnerId));
        }
        var advance = p.Amount + p.Withholding - p.Lines.Sum(l => l.Amount);
        lines.Add(new(receive ? AccountKeys.CustomerAdvance : AccountKeys.VendorAdvance, -sign * advance * p.ExchangeRate, null, p.PartnerId));
        // What remains is the realised exchange difference between invoice and payment rates.
        lines.Add(new(AccountKeys.FxGainLoss, -lines.Sum(l => l.Amount)));
        await ledger.PostAsync(new("payments", p.Id, p.DocNo, p.Date, $"{(receive ? "Receipt" : "Payment")} {p.DocNo}", lines), ct);
        if (p.Withholding > 0 && !string.IsNullOrEmpty(p.WithholdingCode)) await AddSlipAsync(p, receive, ct);
    }

    private async Task AddSlipAsync(Payment p, bool receive, CancellationToken ct)
    {
        if (p.WithholdingBase <= 0) throw new ValidationException("Enter the base of the withholding tax.");
        var partner = await db.Set<Partner>().AsNoTracking().FirstAsync(x => x.Id == p.PartnerId, ct);
        var rule = await tax.RuleAsync(p.WithholdingCode!, ct);
        var @base = Money.Round(p.WithholdingBase * p.ExchangeRate, 0);
        var amount = Money.Round(p.Withholding * p.ExchangeRate, 0);
        db.Add(new WithholdingSlip
        {
            CompanyId = p.CompanyId, Code = await numbers.NextAsync("withholding-slips", receive ? "BPR" : "BPU", p.Date, ct), Name = partner.Name, Issued = !receive, Date = p.Date, PartnerId = p.PartnerId,
            TaxCode = rule.Code, ObjectCode = rule.TransactionCode, Base = @base, Tax = amount, Rate = Money.Round(amount / @base * 100, 4), PaymentNo = p.DocNo, PaymentId = p.Id
        });
        await db.SaveChangesAsync(ct);
    }

    protected override async Task CancelAsync(Payment p, CancellationToken ct)
    {
        var items = await ItemsAsync(p, ct);
        foreach (var l in p.Lines) { var i = items[l.OpenItemId]; i.Paid -= l.Amount; i.Active = true; }
        var id = p.Id;
        foreach (var slip in await db.Set<WithholdingSlip>().Where(s => s.PaymentId == id).ToListAsync(ct)) slip.Active = false;
        await ledger.ReverseAsync("payments", p.Id, db.Today, ct);
    }
}

public sealed class BankStatementHandler(ErpDbContext db, ILedger ledger) : DocumentHandler<BankStatement>
{
    private const int DayTolerance = 3;

    /// <summary>Matches each line with an unmatched journal line of the same amount within a few days.</summary>
    protected override async Task BeforeSaveAsync(BankStatement s, CancellationToken ct)
    {
        foreach (var l in s.Lines) (l.JournalLineId, l.MatchedJournal, l.RuleId) = (null, null, null);
        if (s.Lines.Count > 0)
        {
            DateOnly from = s.Lines.Min(l => l.Date).AddDays(-DayTolerance), to = s.Lines.Max(l => l.Date).AddDays(DayTolerance);
            var account = s.AccountId;
            var self = s.Id;
            var candidates = await db.Set<JournalEntry>().Where(j => j.PostedAt != null && j.Date >= from && j.Date <= to)
                .SelectMany(j => j.Lines.Where(l => l.AccountId == account), (j, l) => new { l.Id, j.DocNo, j.Date, Amount = l.Debit - l.Credit }).ToListAsync(ct);
            // A draft holds nothing: matching is done again when it is submitted.
            var used = (await db.Set<BankStatement>().Where(b => b.Id != self && b.Status != DocumentStatus.Cancelled && b.Status != DocumentStatus.Draft).SelectMany(b => b.Lines).Where(l => l.JournalLineId != null).Select(l => l.JournalLineId!.Value).ToListAsync(ct)).ToHashSet();
            foreach (var l in s.Lines)
            {
                var hit = candidates.Where(c => !used.Contains(c.Id) && c.Amount == l.Amount && Math.Abs(c.Date.DayNumber - l.Date.DayNumber) <= DayTolerance).MinBy(c => Math.Abs(c.Date.DayNumber - l.Date.DayNumber));
                if (hit is null) continue;
                used.Add(hit.Id);
                (l.JournalLineId, l.MatchedJournal) = (hit.Id, hit.DocNo);
            }
        }
        // What no journal explains may be explained by a rule; the longest matching text wins.
        var rules = await db.Set<BankRule>().AsNoTracking().Where(r => r.Active).ToListAsync(ct);
        foreach (var l in s.Lines.Where(l => l.JournalLineId is null))
            if (rules.Where(r => r.Fits(l, s.AccountId)).OrderByDescending(r => r.Contains.Length).FirstOrDefault() is { } rule) (l.RuleId, l.MatchedJournal) = (rule.Id, $"{rule.Code}");
        s.Unmatched = s.Lines.Count(l => l.JournalLineId is null && l.RuleId is null);
    }

    protected override async Task PostAsync(BankStatement s, CancellationToken ct)
    {
        var ruled = s.Lines.Where(l => l.RuleId is not null).ToList();
        if (ruled.Count == 0) return;
        var ids = ruled.Select(l => l.RuleId!.Value).Distinct().ToArray();
        var rules = await db.Set<BankRule>().AsNoTracking().Where(r => ids.Contains(r.Id)).ToDictionaryAsync(r => r.Id, ct);
        foreach (var day in ruled.GroupBy(l => l.Date).OrderBy(g => g.Key))
            await ledger.PostAsync(new("bank-statements", s.Id, s.DocNo, day.Key, $"Bank statement {s.DocNo}",
                [.. day.SelectMany(l => new PostingLine[] { new("", l.Amount, l.Description, AccountId: s.AccountId), new("", -l.Amount, l.Description, AccountId: rules[l.RuleId!.Value].AccountId, CostCenterId: rules[l.RuleId!.Value].CostCenterId) })]), ct);
    }

    protected override Task CancelAsync(BankStatement s, CancellationToken ct) => ledger.ReverseAsync("bank-statements", s.Id, db.Today, ct);

    protected override async Task ValidateAsync(BankStatement s, CancellationToken ct)
    {
        await BeforeSaveAsync(s, ct);
        if (s.Unmatched > 0) throw new BusinessRuleException($"{s.Unmatched} lines have no matching journal. Record them first, then save the statement again.");
    }
}

public sealed class AssetRule : IRecordRule
{
    public Task CheckAsync(AuditableEntity record, CancellationToken ct)
    {
        var a = (FixedAsset)record;
        if (a.LifeMonths <= 0 || a.Cost <= 0 || a.Salvage < 0 || a.Salvage >= a.Cost) throw new ValidationException("Cost, residual value or useful life is not valid.");
        return Task.CompletedTask;
    }
}

public sealed class TaxRuleRule : IRecordRule
{
    public Task CheckAsync(AuditableEntity record, CancellationToken ct)
    {
        var t = (TaxRule)record;
        if (t.Lines.Count == 0) throw new ValidationException("Add at least one line.");
        if (t.Lines.Any(l => l.Rate is < 0 or > 100 || l.LuxuryRate is < 0 or > 200 || l.NoTaxIdSurcharge is < 0 or > 100 || l.BaseNumerator <= 0 || l.BaseDenominator <= 0)) throw new ValidationException("A tax rate is not valid.");
        if (t.Lines.Select(l => l.EffectiveFrom).Distinct().Count() != t.Lines.Count) throw new ValidationException("Each effective date can appear only once.");
        return Task.CompletedTask;
    }
}

public sealed class DepreciationService(ErpDbContext db, ErpContext ctx, Ledger ledger)
{
    /// <summary>Straight-line amount for month n (1-based). The last month takes the rounding difference.</summary>
    public static decimal AmountFor(FixedAsset a, int month, string currency)
    {
        var basis = a.Cost - a.Salvage;
        var monthly = Money.RoundFor(basis / a.LifeMonths, currency);
        return month < a.LifeMonths ? monthly : basis - monthly * (a.LifeMonths - 1);
    }

    /// <summary>Posts every month that is due up to the given month. Running it twice has no effect.</summary>
    public async Task<int> RunAsync(int year, int month, CancellationToken ct = default)
    {
        ctx.Require("finance.fixed-assets.depreciate");
        var target = new DateOnly(year, month, 1).AddMonths(1).AddDays(-1);
        return await db.InTransactionAsync(async () =>
        {
            var currency = await ledger.BaseCurrencyAsync(ct);
            var posted = 0;
            foreach (var a in await db.Set<FixedAsset>().Where(a => a.Active && a.DepreciatedMonths < a.LifeMonths && a.AcquiredOn <= target).ToListAsync(ct))
            {
                var due = Math.Min(a.LifeMonths, (target.Year - a.AcquiredOn.Year) * 12 + target.Month - a.AcquiredOn.Month + 1);
                while (a.DepreciatedMonths < due)
                {
                    var n = a.DepreciatedMonths + 1;
                    var amount = AmountFor(a, n, currency);
                    var first = new DateOnly(a.AcquiredOn.Year, a.AcquiredOn.Month, 1).AddMonths(n);
                    a.DepreciatedMonths = n;
                    a.Accumulated += amount;
                    await ledger.PostAsync(new("fixed-assets", a.Id, a.Code, first.AddDays(-1), $"Depreciation {a.Name} {n}/{a.LifeMonths}",
                        [new("", amount, null, null, a.ExpenseAccountId), new("", -amount, null, null, a.AccumulatedAccountId)]), ct);
                    posted++;
                }
            }
            await db.SaveChangesAsync(ct);
            return posted;
        }, ct);
    }
}

public sealed class WithholdingSlipRule : IRecordRule
{
    public Task CheckAsync(AuditableEntity record, CancellationToken ct) =>
        ((WithholdingSlip)record).PaymentId == Guid.Empty ? throw new BusinessRuleException("A withholding slip is made by a payment with a withholding tax code.") : Task.CompletedTask;
}

public sealed class FxRevaluationHandler(ErpDbContext db, Ledger ledger) : DocumentHandler<FxRevaluation>
{
    private const string Type = "fx-revaluations";

    /// <summary>
    /// What was open on the day: today's balance plus what was paid since. A credit note settles an invoice without a date of its own, so one
    /// made after the day counts as if it was there already.
    /// </summary>
    private async Task RefreshAsync(FxRevaluation doc, CancellationToken ct)
    {
        var home = await ledger.BaseCurrencyAsync(ct);
        var date = doc.Date;
        var rates = doc.Lines.Where(l => l.Rate > 0 && l.Currency.Length > 0).GroupBy(l => l.Currency.ToUpperInvariant()).ToDictionary(g => g.Key, g => g.First().Rate);
        var latest = await db.Set<Currency>().AsNoTracking().ToDictionaryAsync(c => c.Code, c => c.Rate, ct);
        decimal RateOf(string currency) => rates.TryGetValue(currency, out var r) ? r : latest.GetValueOrDefault(currency) is > 0 and var l ? l : throw new ValidationException($"Enter a rate for {currency}.");

        var later = (await db.Set<Payment>().AsNoTracking().Where(p => p.Status == DocumentStatus.Posted && p.Date > date && p.Currency != home).SelectMany(p => p.Lines).Select(l => new { l.OpenItemId, l.Amount }).ToListAsync(ct))
            .GroupBy(l => l.OpenItemId).ToDictionary(g => g.Key, g => g.Sum(x => x.Amount));
        var paidLater = later.Keys.ToArray();
        var items = await db.Set<OpenItem>().AsNoTracking().Where(i => i.Currency != home && i.Date <= date && (i.Active || paidLater.Contains(i.Id))).ToListAsync(ct);
        var accounts = doc.Lines.Where(l => l.AccountId is not null).ToList();
        if (doc.Lines.Find(l => l.AccountId is null && items.All(i => !i.Currency.Equals(l.Currency.Trim(), StringComparison.OrdinalIgnoreCase)) && l.Kind == RevaluationKind.Account) is { } bare) throw new ValidationException($"Line {bare.LineNo}: choose a bank account.");
        foreach (var l in accounts)
        {
            l.Currency = l.Currency.Trim().ToUpperInvariant();
            var account = l.AccountId;
            l.Kind = RevaluationKind.Account;
            if (l.Currency == home) throw new ValidationException($"Line {l.LineNo}: {home} is the base currency.");
            l.Rate = RateOf(l.Currency);
            l.BookValue = await db.Set<JournalEntry>().Where(j => j.PostedAt != null && j.Date <= date && (j.Book == Book.All || j.Book == Book.Commercial)).SelectMany(j => j.Lines).Where(x => x.AccountId == account).SumAsync(x => x.Debit - x.Credit, ct);
        }
        var open = items.GroupBy(i => (i.Kind, i.Currency)).OrderBy(g => g.Key.Currency).ThenBy(g => g.Key.Kind).Select(g => new FxRevaluationLine
        {
            Kind = g.Key.Kind == OpenItemKind.Receivable ? RevaluationKind.Receivable : RevaluationKind.Payable, Currency = g.Key.Currency, Rate = RateOf(g.Key.Currency),
            ForeignAmount = g.Sum(i => i.Amount - i.Paid + later.GetValueOrDefault(i.Id)), BookValue = g.Sum(i => Money.RoundFor((i.Amount - i.Paid + later.GetValueOrDefault(i.Id)) * i.ExchangeRate, home))
        }).Where(l => l.ForeignAmount != 0);
        // Lines for invoices are made again each time; of what was sent only the rate counts.
        var all = open.Concat(accounts).ToList();
        doc.Lines.RemoveAll(l => l.AccountId is null);
        doc.Lines.InsertRange(0, all.Except(accounts));
        for (var i = 0; i < all.Count; i++)
        {
            var l = all[i];
            l.LineNo = i + 1;
            l.NewValue = Money.RoundFor(l.ForeignAmount * l.Rate, home);
            // A higher value of a debt is a loss.
            l.Difference = l.Kind == RevaluationKind.Payable ? l.BookValue - l.NewValue : l.NewValue - l.BookValue;
        }
        doc.Difference = all.Sum(l => l.Difference);
    }

    protected override Task BeforeSaveAsync(FxRevaluation doc, CancellationToken ct) => RefreshAsync(doc, ct);

    protected override async Task ValidateAsync(FxRevaluation doc, CancellationToken ct)
    {
        if (doc.Lines.Count == 0) throw new BusinessRuleException("There are no open foreign balances on this date.");
        var (id, date) = (doc.Id, doc.Date);
        if (await db.Set<FxRevaluation>().AnyAsync(x => x.Id != id && x.Date == date && x.Status != DocumentStatus.Cancelled && x.Status != DocumentStatus.Draft, ct)) throw new BusinessRuleException($"There is already a revaluation for {date:yyyy-MM-dd}.");
    }

    protected override async Task PostAsync(FxRevaluation doc, CancellationToken ct)
    {
        var before = doc.Difference;
        await RefreshAsync(doc, ct);
        if (doc.Difference != before) throw new ConflictException("The open balances changed after this revaluation was saved. Open it and save it again.");
        var gain = await ledger.KeyOrAsync(AccountKeys.FxUnrealised, AccountKeys.FxGainLoss, ct);
        var lines = doc.Lines.Select(l => new PostingLine(l.Kind switch { RevaluationKind.Receivable => AccountKeys.Receivable, RevaluationKind.Payable => AccountKeys.Payable, _ => "" }, l.Difference, $"{l.Currency} {l.Rate:0.####}", null, l.AccountId)).ToList();
        lines.Add(new(gain, -doc.Difference));
        await ledger.PostAsync(new(Type, doc.Id, doc.DocNo, doc.Date, $"Revaluation {doc.DocNo}", lines), ct);
        await ledger.PostAsync(new(Type, doc.Id, doc.DocNo, doc.Date.AddDays(1), $"Revaluation {doc.DocNo}, taken back", [.. lines.Select(l => l with { Amount = -l.Amount })]), ct);
    }

    protected override async Task CancelAsync(FxRevaluation doc, CancellationToken ct) => await ledger.ReverseAsync(Type, doc.Id, doc.Date, ct);
}
