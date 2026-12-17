using BagusErp.Abstractions;
using BagusErp.Finance.Contracts;
using BagusErp.Finance.Domain;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Documents;
using BagusErp.Kernel.Platform;
using BagusErp.Kernel.Reporting;
using Microsoft.EntityFrameworkCore;

namespace BagusErp.Finance.Application;

public sealed class LoanHandler(ErpDbContext db, Ledger ledger) : DocumentHandler<Loan>
{
    /// <summary>The schedule: monthly, from a month after the date. Interest is charged on what is still owed.</summary>
    public static List<LoanLine> Schedule(Loan loan, int decimals)
    {
        var lines = new List<LoanLine>();
        var rate = loan.RatePct / 100 / 12;
        var left = loan.Principal;
        // One rounded amount each month; the last instalment takes what rounding left.
        var annuity = Money.Round(rate == 0 ? loan.Principal / loan.Months : loan.Principal * rate / (1 - (decimal)Math.Pow((double)(1 + rate), -loan.Months)), decimals);
        for (var i = 1; i <= loan.Months; i++)
        {
            var interest = Money.Round(left * rate, decimals);
            var principal = i == loan.Months ? left : Money.Round(loan.Method == LoanMethod.Annuity ? annuity - interest : loan.Principal / loan.Months, decimals);
            lines.Add(new LoanLine { LineNo = i, Due = loan.Date.AddMonths(i), Principal = principal, Interest = interest });
            left -= principal;
        }
        return lines;
    }

    protected override async Task BeforeSaveAsync(Loan loan, CancellationToken ct)
    {
        if (loan.Principal <= 0 || loan.Months is < 1 or > 600 || loan.RatePct is < 0 or > 100) throw new ValidationException("Amount, months or interest is not valid.");
        loan.Lines = Schedule(loan, Money.Decimals(await ledger.BaseCurrencyAsync(ct)));
        loan.Outstanding = loan.Principal;
    }

    protected override Task PostAsync(Loan loan, CancellationToken ct) =>
        ledger.PostAsync(new("loans", loan.Id, loan.DocNo, loan.Date, $"Loan {loan.DocNo}", [new("", loan.Principal, AccountId: loan.BankAccountId), new(AccountKeys.LoanPayable, -loan.Principal, null, loan.LenderId)]), ct);

    protected override Task CancelAsync(Loan loan, CancellationToken ct) =>
        loan.Lines.Exists(l => l.PaidWith is not null) ? throw new BusinessRuleException($"Instalments of {loan.DocNo} are paid. A loan that has been repaid cannot be cancelled.") : ledger.ReverseAsync("loans", loan.Id, db.Today, ct);
}

public sealed class LoanService(ErpDbContext db, ErpContext ctx, Ledger ledger)
{
    /// <summary>Pays the next open instalment from a cash or bank account and books principal and interest.</summary>
    public Task<string> RepayAsync(Guid loanId, Guid accountId, DateOnly? date = null, CancellationToken ct = default)
    {
        ctx.Require("finance.loans.update");
        return db.InTransactionAsync(async () =>
        {
            var loan = await db.Set<Loan>().FirstOrDefaultAsync(l => l.Id == loanId, ct) ?? throw new NotFoundException("Record was not found.");
            if (loan.Status != DocumentStatus.Posted) throw new BusinessRuleException($"{loan.DocNo} is not posted.");
            var line = loan.Lines.Where(l => l.PaidWith is null).MinBy(l => l.LineNo) ?? throw new BusinessRuleException($"{loan.DocNo} is paid in full.");
            var day = date ?? ctx.Today;
            await ledger.PostAsync(new("loans", loan.Id, $"{loan.DocNo}/{line.LineNo}", day, $"Instalment {line.LineNo} of {loan.DocNo}",
                [new(AccountKeys.LoanPayable, line.Principal, null, loan.LenderId), new(AccountKeys.InterestExpense, line.Interest), new("", -(line.Principal + line.Interest), AccountId: accountId)]), ct);
            line.PaidWith = $"{day:yyyy-MM-dd}";
            loan.Outstanding -= line.Principal;
            await db.SaveChangesAsync(ct);
            return line.PaidWith;
        }, ct);
    }

    public async Task<TableModel> RegisterAsync(CancellationToken ct)
    {
        var holders = await db.Set<Shareholder>().AsNoTracking().Where(s => s.Active).OrderByDescending(s => s.Shares).ToListAsync(ct);
        var all = holders.Sum(s => s.Shares);
        return new("", [new("Name", "Name"), new("Shares", "Shares", true), new("Part %", "Part %", true), new("Nominal", "Nominal", true), new("Since", "Since")],
            [.. holders.Select(s => new object?[] { s.Name, (decimal)s.Shares, all == 0 ? 0 : Money.Round(100m * s.Shares / all, 2), s.Shares * s.Nominal, s.Since })]);
    }

    public async Task<TableModel> GuaranteesAsync(DateOnly to, CancellationToken ct)
    {
        var rows = await db.Set<BankGuarantee>().AsNoTracking().Where(g => g.Active && g.Until >= to).OrderBy(g => g.Until).ToListAsync(ct);
        var ids = rows.SelectMany(g => new[] { g.BankId, g.BeneficiaryId ?? Guid.Empty }).Distinct().ToArray();
        var names = await db.Set<Partner>().AsNoTracking().Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Name, ct);
        return new("", [new("Code", "Code"), new("Bank", "Bank"), new("In favour of", "In favour of"), new("Until", "Until"), new("Days left", "Days left", true), new("Amount", "Amount", true)],
            [.. rows.Select(g => new object?[] { g.Code, names.GetValueOrDefault(g.BankId), g.BeneficiaryId is { } b ? names.GetValueOrDefault(b) : null, g.Until, (decimal)(g.Until.DayNumber - to.DayNumber), g.Amount })]);
    }
}
