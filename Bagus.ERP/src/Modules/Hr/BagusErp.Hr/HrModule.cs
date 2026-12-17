using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using BagusErp.Kernel.Platform;
using BagusErp.Abstractions;
using BagusErp.Finance.Contracts;
using BagusErp.Hr.Contracts;
using BagusErp.Hr.Domain;
using BagusErp.Kernel;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Reporting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace BagusErp.Hr;

public static class WorkCalendar
{
    /// <summary>Monday to Friday. Public holidays are not considered.</summary>
    public static int WorkingDays(DateOnly from, DateOnly to)
    {
        var n = 0;
        for (var d = from; d <= to; d = d.AddDays(1)) if (d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday)) n++;
        return n;
    }

    /// <summary>Overtime on a working day: 1.5 × for the first hour, 2 × after that, on 1/173 of the monthly wage.</summary>
    public static decimal OvertimePay(decimal monthlyWage, decimal hours) => hours <= 0 ? 0 : monthlyWage / 173m * (Math.Min(hours, 1) * 1.5m + Math.Max(hours - 1, 0) * 2m);
}

public sealed class EmployeeRule : IRecordRule
{
    private static readonly string[] Statuses = ["TK/0", "TK/1", "TK/2", "TK/3", "K/0", "K/1", "K/2", "K/3"];

    public Task CheckAsync(AuditableEntity record, CancellationToken ct)
    {
        var e = (Employee)record;
        if (!Statuses.Contains(e.TaxStatus)) throw new ValidationException($"The tax status must be one of {string.Join(", ", Statuses)}.");
        if (e.BaseSalary < 0 || e.Allowance < 0) throw new ValidationException("Salary cannot be negative.");
        return Task.CompletedTask;
    }
}

/// <summary>Annual leave of a year: the days of the employee, plus what is left of last year up to the parameter hr.leave-carry-over-days.</summary>
public static class LeaveBalance
{
    public const string CarryOver = "hr.leave-carry-over-days";

    public static async Task<(int Allowed, int Used)> OfAsync(ErpDbContext db, ParameterService parameters, Guid employee, int year, Guid except, CancellationToken ct)
    {
        var days = await db.Set<Employee>().Where(e => e.Id == employee).Select(e => e.LeaveDays).FirstAsync(ct);
        var taken = db.Set<LeaveRequest>().AsNoTracking().Where(x => x.Id != except && x.EmployeeId == employee && x.Type == LeaveType.Annual && x.Status != DocumentStatus.Cancelled && x.Status != DocumentStatus.Draft);
        Task<int> Used(int y) { DateOnly a = new(y, 1, 1), b = new(y, 12, 31); return taken.Where(x => x.From >= a && x.From <= b).SumAsync(x => x.Days, ct); }
        var carry = (int)await parameters.GetDecimalAsync(CarryOver, 0, new DateOnly(year, 1, 1), ct);
        var left = carry > 0 ? Math.Clamp(days - await Used(year - 1), 0, carry) : 0;
        return (days + left, await Used(year));
    }
}

public sealed class LeaveHandler(ErpDbContext db, ParameterService parameters) : DocumentHandler<LeaveRequest>
{
    protected override Task BeforeSaveAsync(LeaveRequest r, CancellationToken ct)
    {
        if (r.To < r.From) throw new ValidationException("The end date is before the start date.");
        r.Days = WorkCalendar.WorkingDays(r.From, r.To);
        return Task.CompletedTask;
    }

    protected override async Task ValidateAsync(LeaveRequest r, CancellationToken ct)
    {
        if (r.Days == 0) throw new ValidationException("The period has no working days.");
        Guid id = r.Id, employee = r.EmployeeId;
        DateOnly from = r.From, to = r.To;
        var others = db.Set<LeaveRequest>().AsNoTracking().Where(x => x.Id != id && x.EmployeeId == employee && x.Status != DocumentStatus.Cancelled && x.Status != DocumentStatus.Draft);
        if (await others.AnyAsync(x => x.From <= to && x.To >= from, ct)) throw new BusinessRuleException("The employee already has leave in this period.");
        if (r.Type != LeaveType.Annual) return;
        var (allowed, used) = await LeaveBalance.OfAsync(db, parameters, employee, from.Year, id, ct);
        if (used + r.Days > allowed) throw new BusinessRuleException($"Only {allowed - used} days of annual leave are left.");
    }
}

public sealed class PayrollHandler(ErpDbContext db, ILedger ledger, IPayrollCalculator calculator, ParameterService parameters) : DocumentHandler<PayrollRun>
{
    public const string OvertimeApproval = "hr.overtime-needs-approval";

    protected override async Task BeforeSaveAsync(PayrollRun run, CancellationToken ct)
    {
        if (run.Month is < 1 or > 12) throw new ValidationException("The month is not valid.");
        int year = run.Year, month = run.Month; var self = run.Id;
        if (await db.Set<PayrollRun>().AnyAsync(p => p.Id != self && p.Year == year && p.Month == month && p.Status != DocumentStatus.Cancelled, ct)) throw new BusinessRuleException($"There is already a payroll for {year}-{month:00}.");
        DateOnly from = new(year, month, 1), to = from.AddMonths(1).AddDays(-1), januari = new(year, 1, 1);
        var employees = await db.Set<Employee>().AsNoTracking().Where(e => e.Active && e.JoinedOn <= to && (e.LeftOn == null || e.LeftOn >= from)).OrderBy(e => e.Code).ToListAsync(ct);
        var worked = await db.Set<AttendanceSheet>().AsNoTracking().Where(a => a.Status == DocumentStatus.Posted && a.Date >= from && a.Date <= to).SelectMany(a => a.Lines, (a, l) => new { a.Date, l.EmployeeId, l.Overtime }).Where(l => l.Overtime > 0).ToListAsync(ct);
        // With approval required, each day pays no more overtime than was approved for it.
        if (await parameters.GetBoolAsync(OvertimeApproval, false, ct))
        {
            var approved = (await db.Set<OvertimeRequest>().AsNoTracking().Where(o => o.Status == DocumentStatus.Posted && o.Date >= from && o.Date <= to).Select(o => new { o.EmployeeId, o.Date, o.Hours }).ToListAsync(ct))
                .GroupBy(o => (o.EmployeeId, o.Date)).ToDictionary(g => g.Key, g => g.Sum(x => x.Hours));
            worked = [.. worked.Select(w => w with { Overtime = Math.Min(w.Overtime, approved.GetValueOrDefault((w.EmployeeId, w.Date))) })];
        }
        var overtime = worked.Where(w => w.Overtime > 0).ToLookup(w => w.EmployeeId);
        var unpaid = (await db.Set<LeaveRequest>().AsNoTracking().Where(l => l.Status == DocumentStatus.Posted && l.Type == LeaveType.Unpaid && l.From <= to && l.To >= from).ToListAsync(ct)).ToLookup(l => l.EmployeeId);
        var history = (await db.Set<PayrollRun>().AsNoTracking().Where(p => p.Year == year && p.Month < month && p.Status == DocumentStatus.Posted).SelectMany(p => p.Lines).ToListAsync(ct)).ToLookup(l => l.EmployeeId);
        var workDays = WorkCalendar.WorkingDays(from, to);
        var ids = employees.Select(e => e.Id).ToArray();
        var components = await db.Set<PayComponent>().AsNoTracking().ToDictionaryAsync(c => c.Id, ct);
        var pay = (await db.Set<EmployeePay>().AsNoTracking().Where(p => p.Active && ids.Contains(p.EmployeeId) && (p.From == null || p.From <= to) && (p.To == null || p.To >= from)).ToListAsync(ct)).ToLookup(p => p.EmployeeId);
        var loans = (await db.Set<EmployeeLoan>().AsNoTracking().Where(l => l.Status == DocumentStatus.Posted && l.Repaid < l.Amount && ids.Contains(l.EmployeeId)).OrderBy(l => l.Id).ToListAsync(ct)).ToLookup(l => l.EmployeeId);
        run.Lines.Clear();
        foreach (var e in employees)
        {
            // Joining or leaving mid-month is paid pro rata.
            DateOnly first = e.JoinedOn > from ? e.JoinedOn : from, last = e.LeftOn < to ? e.LeftOn.Value : to;
            var share = first == from && last == to ? 1m : (decimal)WorkCalendar.WorkingDays(first, last) / workDays;
            var wage = e.BaseSalary + e.Allowance;
            var absent = unpaid[e.Id].Sum(l => WorkCalendar.WorkingDays(l.From < from ? from : l.From, l.To > to ? to : l.To));
            var line = new PayrollLine
            {
                LineNo = run.Lines.Count + 1, EmployeeId = e.Id, BaseSalary = Money.Round(e.BaseSalary * share, 0), Allowance = Money.Round(e.Allowance * share, 0),
                Overtime = Money.Round(overtime[e.Id].Sum(o => WorkCalendar.OvertimePay(wage, o.Overtime)), 0), Deduction = Money.Round(wage * absent / workDays, 0)
            };
            var startOfWork = e.JoinedOn > januari ? e.JoinedOn : januari;
            // THR: a month's wage after twelve months of service, a share for each whole month before; nothing in the first month.
            var service = (to.Year - e.JoinedOn.Year) * 12 + to.Month - e.JoinedOn.Month - (to.Day < e.JoinedOn.Day ? 1 : 0);
            line.Thr = run.PayThr && service >= 1 ? Money.Round(wage * Math.Min(service, 12) / 12, 0) : 0;
            var mine = pay[e.Id].Where(p => components.ContainsKey(p.ComponentId)).ToList();
            var taxablePay = mine.Where(p => components[p.ComponentId] is { Kind: PayKind.Earning, Taxable: true }).Sum(p => p.Amount);
            var freePay = mine.Where(p => components[p.ComponentId] is { Kind: PayKind.Earning, Taxable: false }).Sum(p => p.Amount);
            line.OtherPay = taxablePay + freePay;
            line.LoanRepaid = loans[e.Id].Sum(l => Math.Min(l.Instalment, l.Amount - l.Repaid));
            line.NetDeductions = mine.Where(p => components[p.ComponentId].Kind == PayKind.Deduction).Sum(p => p.Amount) + line.LoanRepaid;
            var r = await calculator.CalculateAsync(new(line.BaseSalary, line.Allowance, line.Overtime, line.Deduction, e.TaxStatus, to, month == 12 || (e.LeftOn >= from && e.LeftOn <= to), month - startOfWork.Month + 1,
                history[e.Id].Sum(h => h.TaxableGross), history[e.Id].Sum(h => h.Tax), history[e.Id].Sum(h => h.DeductiblePension), !string.IsNullOrWhiteSpace(e.TaxId) || !string.IsNullOrWhiteSpace(e.NationalId), line.Thr + taxablePay), ct);
            (line.EmployeeBpjs, line.EmployerBpjs, line.Tax, line.Net, line.TaxableGross, line.DeductiblePension) = (r.EmployeeBpjs, r.EmployerBpjs, r.IncomeTax, r.NetPay + freePay - line.NetDeductions, r.TaxableGross, r.DeductiblePension);
            run.Lines.Add(line);
        }
        run.Gross = run.Lines.Sum(l => l.BaseSalary + l.Allowance + l.Overtime + l.Thr + l.OtherPay - l.Deduction);
        run.Tax = run.Lines.Sum(l => l.Tax);
        run.Net = run.Lines.Sum(l => l.Net);
    }

    protected override Task ValidateAsync(PayrollRun run, CancellationToken ct) => run.Lines.Count == 0 ? throw new ValidationException("There are no active employees in this month.") : Task.CompletedTask;

    protected override async Task PostAsync(PayrollRun run, CancellationToken ct)
    {
        decimal employee = run.Lines.Sum(l => l.EmployeeBpjs), employer = run.Lines.Sum(l => l.EmployerBpjs);
        var ids = run.Lines.Select(l => l.EmployeeId).Distinct().ToArray();
        var centers = await db.Set<Employee>().AsNoTracking().Where(e => ids.Contains(e.Id)).ToDictionaryAsync(e => e.Id, e => e.CostCenterId, ct);
        // The costs per cost center of the employees; the debts are one amount each.
        var lines = run.Lines.GroupBy(l => centers.GetValueOrDefault(l.EmployeeId)).SelectMany(g => new PostingLine[]
        {
            new(AccountKeys.SalaryExpense, g.Sum(l => l.BaseSalary + l.Allowance + l.Overtime + l.Thr + l.OtherPay - l.Deduction), CostCenterId: g.Key), new(AccountKeys.BpjsExpense, g.Sum(l => l.EmployerBpjs), CostCenterId: g.Key)
        }).ToList();
        var repaid = run.Lines.Sum(l => l.LoanRepaid);
        // Deduction components go to the salary account as recoveries; loan instalments reduce what the employees owe.
        lines.AddRange([new(AccountKeys.BpjsPayable, -(employee + employer)), new(AccountKeys.Pph21Payable, -run.Tax), new(AccountKeys.SalaryPayable, -run.Net), new(AccountKeys.EmployeeLoan, -repaid),
            new(AccountKeys.SalaryExpense, -(run.Lines.Sum(l => l.NetDeductions) - repaid))]);
        await RepayAsync(run, 1, ct);
        await ledger.PostAsync(new("payrolls", run.Id, run.DocNo, new DateOnly(run.Year, run.Month, 1).AddMonths(1).AddDays(-1), $"Payroll {run.Year}-{run.Month:00}", lines), ct);
    }

    protected override async Task CancelAsync(PayrollRun run, CancellationToken ct)
    {
        await RepayAsync(run, -1, ct);
        await ledger.ReverseAsync("payrolls", run.Id, db.Today, ct);
    }

    /// <summary>Spreads the instalments of each line over the employee's open loans, oldest first.</summary>
    private async Task RepayAsync(PayrollRun run, int sign, CancellationToken ct)
    {
        foreach (var l in run.Lines.Where(l => l.LoanRepaid > 0))
        {
            var employee = l.EmployeeId;
            var loans = await db.Set<EmployeeLoan>().Where(x => x.EmployeeId == employee && x.Status == DocumentStatus.Posted).OrderBy(x => sign > 0 ? x.Id : Guid.Empty).ToListAsync(ct);
            var left = l.LoanRepaid;
            foreach (var x in sign > 0 ? loans : Enumerable.Reverse(loans))
            {
                var take = sign > 0 ? Math.Min(left, x.Amount - x.Repaid) : Math.Min(left, x.Repaid);
                x.Repaid += sign * take;
                left -= take;
                if (left <= 0) break;
            }
        }
    }
}

public sealed class HrQueries(ErpDbContext db, ErpContext ctx)
{
    public async Task<DashboardModel> DashboardAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        ctx.Require("hr.reports.read");
        var staff = await db.Set<Employee>().AsNoTracking().Where(e => e.Active && e.JoinedOn <= to && (e.LeftOn == null || e.LeftOn > to)).Select(e => new { e.DepartmentId, e.JoinedOn }).ToListAsync(ct);
        var departments = await db.Set<Department>().AsNoTracking().ToDictionaryAsync(d => d.Id, d => d.Name, ct);
        var attendance = await db.Set<AttendanceSheet>().AsNoTracking().Where(a => a.Status == DocumentStatus.Posted && a.Date >= from && a.Date <= to).SelectMany(a => a.Lines).GroupBy(l => l.Attendance).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct);
        var leave = await db.Set<LeaveRequest>().AsNoTracking().CountAsync(l => l.Status == DocumentStatus.Submitted, ct);
        var total = attendance.Sum(a => a.Count);
        var present = attendance.Where(a => a.Key is AttendanceStatus.Present or AttendanceStatus.Late).Sum(a => a.Count);
        var byDepartment = staff.GroupBy(s => s.DepartmentId is { } d ? departments.GetValueOrDefault(d, "–") : "–").OrderByDescending(g => g.Count()).ToArray();
        var kpis = new List<Kpi> { new("Employees", staff.Count, Href: "/m/employees"), new("Attendance rate", total == 0 ? 0 : (decimal)present / total, "P1", Href: "/d/attendance"), new("Leave to approve", leave, Href: "/d/leave-requests") };
        var charts = new List<ChartModel>
        {
            new("Employees by department", ChartKind.Bar, [.. byDepartment.Select(g => g.Key)], [new("Employees", [.. byDepartment.Select(g => (decimal)g.Count())])], "/m/employees"),
            new("Attendance", ChartKind.Pie, [.. attendance.Select(a => a.Key.ToString())], [new("Days", [.. attendance.Select(a => (decimal)a.Count)])])
        };
        if (ctx.Can(Employee.Sensitive))
        {
            int start = from.Year * 100 + from.Month, end = to.Year * 100 + to.Month;
            var runs = await db.Set<PayrollRun>().AsNoTracking().Where(p => p.Status == DocumentStatus.Posted && p.Year * 100 + p.Month >= start && p.Year * 100 + p.Month <= end).OrderBy(p => p.Year).ThenBy(p => p.Month).Select(p => new { p.Year, p.Month, p.Gross, p.Net }).ToListAsync(ct);
            kpis.Add(new("Payroll cost", runs.Sum(r => r.Gross), Href: "/d/payrolls"));
            charts.Add(new("Payroll per month", ChartKind.Column, [.. runs.Select(r => new DateOnly(r.Year, r.Month, 1).ToString("MMM yy"))], [new("Gross", [.. runs.Select(r => r.Gross)]), new("Net pay", [.. runs.Select(r => r.Net)])], "/d/payrolls"));
        }
        return new DashboardModel("Human resources", from, to, [.. kpis], [.. charts], []);
    }
}

public sealed class HrModule : IErpModule
{
    public ModuleManifest Manifest { get; } = new("hr", "Human resources", "1.0.0", "finance") { Icon = "Badge", Order = 60 };

    public void ConfigureServices(IServiceCollection s, IConfiguration config)
    {
        s.AddDocumentHandler<LeaveRequest, LeaveHandler>().AddDocumentHandler<PayrollRun, PayrollHandler>().AddDocumentHandler<EmployeeLoan, Application.EmployeeLoanHandler>().AddDocumentHandler<OvertimeRequest, Application.OvertimeHandler>().AddDocumentHandler<HrChecklist, Application.ChecklistHandler>().AddDocumentHandler<Appraisal, Application.AppraisalHandler>().AddRecordRule<Training, Application.TrainingRule>().AddScoped<Application.RecruitmentService>().AddScoped<Application.SelfService>().AddDocumentHandler<CashAdvance, Application.CashAdvanceHandler>().AddDocumentHandler<ExpenseClaim, Application.ExpenseClaimHandler>().AddRecordRule<Employee, EmployeeRule>().AddScoped<HrQueries>();
        s.AddDashboard<HrQueries>("hr", "Human resources", "hr.reports.read", 60, (r, f, t, c) => r.DashboardAsync(f, t, c));
    }

    public void MapEndpoints(IEndpointRouteBuilder r)
    {
        var g = r.MapGroup("/hr").WithTags("Human resources");
        g.MapPost("/applicants/{id:guid}/hire", async (Application.RecruitmentService s, Guid id, DateOnly start, CancellationToken ct) => new { Employee = await s.HireAsync(id, start, ct) }).WithSummary("Make an applicant an employee");
        g.MapGet("/me", (Application.SelfService s, CancellationToken ct) => s.OverviewAsync(ct)).WithSummary("The signed-in employee: leave, payslips and requests");
        g.MapPost("/me/leave", async (Application.SelfService s, LeaveType type, DateOnly from, DateOnly to, CancellationToken ct) => new { Request = await s.RequestLeaveAsync(type, from, to, ct) }).WithSummary("Ask for leave");
        g.MapPost("/me/overtime", async (Application.SelfService s, DateOnly date, decimal hours, string reason, CancellationToken ct) => new { Request = await s.RequestOvertimeAsync(date, hours, reason, ct) }).WithSummary("Ask for overtime");
    }

    public void ContributeUi(IUiRegistry ui) => ui.AddMenu(new("hr", "My page", "/me", "Person", Application.SelfService.Use, 1));
}
