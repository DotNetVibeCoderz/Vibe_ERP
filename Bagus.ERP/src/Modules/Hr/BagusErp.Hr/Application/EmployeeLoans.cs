using BagusErp.Abstractions;
using BagusErp.Finance.Contracts;
using BagusErp.Hr.Domain;
using BagusErp.Kernel.Data;
using Microsoft.EntityFrameworkCore;

namespace BagusErp.Hr.Application;

public sealed class EmployeeLoanHandler(ErpDbContext db, ILedger ledger) : DocumentHandler<EmployeeLoan>
{
    protected override async Task ValidateAsync(EmployeeLoan l, CancellationToken ct)
    {
        if (l.Amount <= 0 || l.Instalment <= 0 || l.Instalment > l.Amount) throw new ValidationException("Amount and monthly deduction must be above zero, the deduction no more than the amount.");
        var employee = l.EmployeeId;
        if (!await db.Set<Employee>().AnyAsync(e => e.Id == employee && e.Active, ct)) throw new ValidationException("Choose an active employee.");
    }

    protected override Task PostAsync(EmployeeLoan l, CancellationToken ct) =>
        ledger.PostAsync(new("employee-loans", l.Id, l.DocNo, l.Date, $"Employee loan {l.DocNo}", [new(AccountKeys.EmployeeLoan, l.Amount), new("", -l.Amount, AccountId: l.CashAccountId)]), ct);

    protected override Task CancelAsync(EmployeeLoan l, CancellationToken ct) =>
        l.Repaid != 0 ? throw new BusinessRuleException($"Payrolls have repaid part of {l.DocNo}. Cancel them first.") : ledger.ReverseAsync("employee-loans", l.Id, db.Today, ct);
}
