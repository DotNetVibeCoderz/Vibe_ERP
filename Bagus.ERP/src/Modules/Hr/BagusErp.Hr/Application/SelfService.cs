using BagusErp.Abstractions;
using BagusErp.Hr.Domain;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Documents;
using BagusErp.Kernel.Platform;
using Microsoft.EntityFrameworkCore;

namespace BagusErp.Hr.Application;

public sealed record Payslip(int Year, int Month, decimal Gross, decimal Tax, decimal Bpjs, decimal Net);
public sealed record MyRequest(string DocNo, string Kind, DateOnly From, DateOnly To, decimal Amount, DocumentStatus Status);
public sealed record MySelf(string Name, string? Position, int LeaveAllowed, int LeaveUsed, IReadOnlyList<Payslip> Payslips, IReadOnlyList<MyRequest> Requests);

/// <summary>What employees see and ask for themselves. It needs only hr.self.use, and every call is about the employee of the signed-in user.</summary>
public sealed class SelfService(ErpDbContext db, ErpContext ctx, DocumentService documents, ParameterService parameters)
{
    public const string Use = "hr.self.use";

    private async Task<Employee> MeAsync(CancellationToken ct)
    {
        ctx.Require(Use);
        var user = ctx.UserName;
        return await db.Set<Employee>().AsNoTracking().FirstOrDefaultAsync(e => e.Active && e.UserName == user, ct) ?? throw new BusinessRuleException("Your user is not linked to an employee. Ask HR to enter your user name on your employee record.");
    }

    public async Task<MySelf> OverviewAsync(CancellationToken ct = default)
    {
        var e = await MeAsync(ct);
        var (allowed, used) = await LeaveBalance.OfAsync(db, parameters, e.Id, ctx.Today.Year, Guid.Empty, ct);
        var slips = await db.Set<PayrollRun>().AsNoTracking().Where(p => p.Status == DocumentStatus.Posted).OrderByDescending(p => p.Year).ThenByDescending(p => p.Month).Take(12)
            .SelectMany(p => p.Lines.Where(l => l.EmployeeId == e.Id), (p, l) => new Payslip(p.Year, p.Month, l.BaseSalary + l.Allowance + l.Overtime + l.Thr + l.OtherPay - l.Deduction, l.Tax, l.EmployeeBpjs, l.Net)).ToListAsync(ct);
        var leave = await db.Set<LeaveRequest>().AsNoTracking().Where(l => l.EmployeeId == e.Id && l.From.Year >= ctx.Today.Year - 1).OrderByDescending(l => l.From).Take(20).Select(l => new MyRequest(l.DocNo, l.Type.ToString(), l.From, l.To, l.Days, l.Status)).ToListAsync(ct);
        var overtime = await db.Set<OvertimeRequest>().AsNoTracking().Where(o => o.EmployeeId == e.Id).OrderByDescending(o => o.Date).Take(20).Select(o => new MyRequest(o.DocNo, "Overtime", o.Date, o.Date, o.Hours, o.Status)).ToListAsync(ct);
        return new(e.Name, e.Position, allowed, used, slips, [.. leave.Concat(overtime).OrderByDescending(r => r.From)]);
    }

    public async Task<string> RequestLeaveAsync(LeaveType type, DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        var e = await MeAsync(ct);
        var doc = new LeaveRequest { Date = ctx.Today, EmployeeId = e.Id, Type = type, From = from, To = to };
        await documents.InsertAsync(doc, ct);
        await documents.ApplyAsync(doc, DocumentAction.Submit, null, ct);
        return doc.DocNo;
    }

    public async Task<string> RequestOvertimeAsync(DateOnly date, decimal hours, string reason, CancellationToken ct = default)
    {
        var e = await MeAsync(ct);
        var doc = new OvertimeRequest { Date = date, EmployeeId = e.Id, Hours = hours, Reason = reason };
        await documents.InsertAsync(doc, ct);
        await documents.ApplyAsync(doc, DocumentAction.Submit, null, ct);
        return doc.DocNo;
    }
}
