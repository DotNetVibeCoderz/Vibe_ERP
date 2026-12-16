using BagusErp.Abstractions;
using BagusErp.Finance.Contracts;
using BagusErp.Finance.Domain;
using BagusErp.Kernel.Data;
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
        var ids = j.Lines.Select(l => l.AccountId).Distinct().ToArray();
        if (await db.Set<Account>().CountAsync(a => ids.Contains(a.Id) && a.Active, ct) != ids.Length) throw new ValidationException("An account is missing or inactive.");
    }

    protected override Task PostAsync(JournalEntry j, CancellationToken ct) => ledger.CheckPeriodAsync(j.Date, ct);

    protected override async Task CancelAsync(JournalEntry j, CancellationToken ct)
    {
        if (j.IsAuto) throw new BusinessRuleException($"{j.DocNo} was created automatically. Cancel {j.SourceNo} instead.");
        await ledger.ReverseEntryAsync(j, DateOnly.FromDateTime(DateTime.UtcNow), ct);
    }
}

public sealed class PaymentHandler(ErpDbContext db, ILedger ledger) : DocumentHandler<Payment>
{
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
    }

    protected override async Task CancelAsync(Payment p, CancellationToken ct)
    {
        var items = await ItemsAsync(p, ct);
        foreach (var l in p.Lines) { var i = items[l.OpenItemId]; i.Paid -= l.Amount; i.Active = true; }
        await ledger.ReverseAsync("payments", p.Id, DateOnly.FromDateTime(DateTime.UtcNow), ct);
    }
}

public sealed class BankStatementHandler(ErpDbContext db) : DocumentHandler<BankStatement>
{
    private const int DayTolerance = 3;

    /// <summary>Matches each line with an unmatched journal line of the same amount within a few days.</summary>
    protected override async Task BeforeSaveAsync(BankStatement s, CancellationToken ct)
    {
        foreach (var l in s.Lines) { l.JournalLineId = null; l.MatchedJournal = null; }
        if (s.Lines.Count > 0)
        {
            DateOnly from = s.Lines.Min(l => l.Date).AddDays(-DayTolerance), to = s.Lines.Max(l => l.Date).AddDays(DayTolerance);
            var account = s.AccountId;
            var self = s.Id;
            var candidates = await db.Set<JournalEntry>().Where(j => j.PostedAt != null && j.Date >= from && j.Date <= to)
                .SelectMany(j => j.Lines.Where(l => l.AccountId == account), (j, l) => new { l.Id, j.DocNo, j.Date, Amount = l.Debit - l.Credit }).ToListAsync(ct);
            var used = (await db.Set<BankStatement>().Where(b => b.Id != self && b.Status != DocumentStatus.Cancelled).SelectMany(b => b.Lines).Where(l => l.JournalLineId != null).Select(l => l.JournalLineId!.Value).ToListAsync(ct)).ToHashSet();
            foreach (var l in s.Lines)
            {
                var hit = candidates.Where(c => !used.Contains(c.Id) && c.Amount == l.Amount && Math.Abs(c.Date.DayNumber - l.Date.DayNumber) <= DayTolerance).MinBy(c => Math.Abs(c.Date.DayNumber - l.Date.DayNumber));
                if (hit is null) continue;
                used.Add(hit.Id);
                (l.JournalLineId, l.MatchedJournal) = (hit.Id, hit.DocNo);
            }
        }
        s.Unmatched = s.Lines.Count(l => l.JournalLineId is null);
    }

    protected override Task ValidateAsync(BankStatement s, CancellationToken ct) =>
        s.Unmatched > 0 ? throw new BusinessRuleException($"{s.Unmatched} lines have no matching journal. Record them first, then save the statement again.") : Task.CompletedTask;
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
        if (t.Lines.Any(l => l.Rate is < 0 or > 100 || l.BaseNumerator <= 0 || l.BaseDenominator <= 0)) throw new ValidationException("A tax rate is not valid.");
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
