using BagusErp.Abstractions;
using BagusErp.Finance.Contracts;
using BagusErp.Hr.Domain;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Documents;
using Microsoft.EntityFrameworkCore;

namespace BagusErp.Hr.Application;

public sealed class CashAdvanceHandler(ErpDbContext db, ILedger ledger) : DocumentHandler<CashAdvance>
{
    protected override async Task ValidateAsync(CashAdvance a, CancellationToken ct)
    {
        if (a.Amount <= 0) throw new ValidationException("The amount must be greater than zero.");
        var employee = a.EmployeeId;
        if (!await db.Set<Employee>().AnyAsync(e => e.Id == employee && e.Active, ct)) throw new ValidationException("Choose an active employee.");
    }

    protected override Task PostAsync(CashAdvance a, CancellationToken ct) =>
        ledger.PostAsync(new("cash-advances", a.Id, a.DocNo, a.Date, $"Cash advance {a.DocNo}: {a.Purpose}", [new(AccountKeys.EmployeeAdvance, a.Amount), new("", -a.Amount, AccountId: a.CashAccountId)]), ct);

    protected override Task CancelAsync(CashAdvance a, CancellationToken ct) =>
        a.Settled != 0 ? throw new BusinessRuleException($"Expense claims use {a.DocNo}. Cancel them first.") : ledger.ReverseAsync("cash-advances", a.Id, db.Today, ct);
}

public sealed class ExpenseClaimHandler(ErpDbContext db, ILedger ledger) : DocumentHandler<ExpenseClaim>
{
    private async Task<CashAdvance?> AdvanceAsync(ExpenseClaim c, CancellationToken ct)
    {
        if (c.AdvanceId is not { } id) return null;
        var a = await db.Set<CashAdvance>().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new ValidationException("The cash advance was not found.");
        return a.Status == DocumentStatus.Posted && a.EmployeeId == c.EmployeeId ? a : throw new BusinessRuleException($"{a.DocNo} is not a posted advance of this employee.");
    }

    protected override Task BeforeSaveAsync(ExpenseClaim c, CancellationToken ct)
    {
        c.Total = c.Lines.Sum(l => l.Amount);
        return Task.CompletedTask;
    }

    protected override async Task ValidateAsync(ExpenseClaim c, CancellationToken ct)
    {
        if (c.Lines.Count == 0) throw new ValidationException("Add at least one line.");
        if (c.Lines.Find(l => l.Amount <= 0) is { } bad) throw new ValidationException($"Line {bad.LineNo}: the amount must be greater than zero.");
        var employee = c.EmployeeId;
        if (!await db.Set<Employee>().AnyAsync(e => e.Id == employee && e.Active, ct)) throw new ValidationException("Choose an active employee.");
        await AdvanceAsync(c, ct);
    }

    protected override async Task PostAsync(ExpenseClaim c, CancellationToken ct)
    {
        var employee = c.EmployeeId;
        var center = await db.Set<Employee>().Where(e => e.Id == employee).Select(e => e.CostCenterId).FirstAsync(ct);
        var lines = c.Lines.Select(l => new PostingLine("", l.Amount, l.Description, AccountId: l.AccountId, CostCenterId: l.CostCenterId ?? center)).ToList();
        if (await AdvanceAsync(c, ct) is { } advance)
        {
            c.FromAdvance = Math.Min(c.Total, advance.Amount - advance.Settled);
            advance.Settled += c.FromAdvance;
            lines.Add(new(AccountKeys.EmployeeAdvance, -c.FromAdvance, advance.DocNo));
        }
        var rest = c.Total - c.FromAdvance;
        lines.Add(c.CashAccountId is { } cash ? new("", -rest, AccountId: cash) : new(AccountKeys.EmployeePayable, -rest));
        await ledger.PostAsync(new("expense-claims", c.Id, c.DocNo, c.Date, $"Expense claim {c.DocNo}", lines), ct);
    }

    protected override async Task CancelAsync(ExpenseClaim c, CancellationToken ct)
    {
        if (await AdvanceAsync(c, ct) is { } advance) advance.Settled -= c.FromAdvance;
        await ledger.ReverseAsync("expense-claims", c.Id, db.Today, ct);
    }
}
