using BagusErp.Abstractions;
using BagusErp.Finance.Contracts;
using BagusErp.Finance.Domain;
using BagusErp.Kernel.Data;
using Microsoft.EntityFrameworkCore;

namespace BagusErp.Tests;

/// <summary>Pay components, THR and employee loans.</summary>
public class PayTests(ErpFixture erp) : IClassFixture<ErpFixture>
{
    [Fact]
    public async Task Thr_components_and_loan_instalments_flow_through_the_payroll()
    {
        var month = new DateOnly(ErpFixture.Today.Year, ErpFixture.Today.Month, 1).AddMonths(-1);
        var cash = await erp.As(erp.Admin, sp => sp.GetRequiredService<ErpDbContext>().Set<Account>().Where(a => a.Code == "1110").Select(a => a.Id).FirstAsync());
        var veteran = await erp.MasterAsync("employees", new { code = "PY-OLD", name = "Lama", joinedOn = month.AddYears(-3), baseSalary = 6_000_000, taxStatus = "TK/0", taxId = "1234" });
        var newcomer = await erp.MasterAsync("employees", new { code = "PY-NEW", name = "Baru", joinedOn = month.AddMonths(-3).AddDays(-5), baseSalary = 6_000_000, taxStatus = "TK/0", taxId = "5678" });
        var transport = await erp.MasterAsync("pay-components", new { code = "TRANSPORT", name = "Uang transport", kind = "Earning", taxable = false });
        var coop = await erp.MasterAsync("pay-components", new { code = "KOPERASI", name = "Iuran koperasi", kind = "Deduction" });
        await erp.MasterAsync("employee-pay", new { code = "EP-1", name = "Transport", employeeId = veteran, componentId = transport, amount = 500_000 });
        await erp.MasterAsync("employee-pay", new { code = "EP-2", name = "Koperasi", employeeId = veteran, componentId = coop, amount = 100_000 });
        var loan = await erp.PostAsync("employee-loans", await erp.DraftAsync("employee-loans", new { employeeId = veteran, amount = 1_000_000, instalment = 400_000, cashAccountId = cash }));

        var run = await erp.PostAsync("payrolls", await erp.DraftAsync("payrolls", new { year = month.Year, month = month.Month, payThr = true }));
        var lines = (await erp.GetAsync("payrolls", run))["lines"]!.AsArray();
        var old = lines.Single(l => l!["employeeId"]!.ToString() == veteran.ToString())!;
        var young = lines.Single(l => l!["employeeId"]!.ToString() == newcomer.ToString())!;
        Assert.Equal(6_000_000m, (decimal)old["thr"]!);
        Assert.Equal(2_000_000m, (decimal)young["thr"]!); // four whole months of twelve, counted to the end of the month
        Assert.Equal((500_000m, 500_000m, 400_000m), ((decimal)old["otherPay"]!, (decimal)old["netDeductions"]!, (decimal)old["loanRepaid"]!));
        Assert.Equal(400_000m, (decimal)(await erp.GetAsync("employee-loans", loan))["repaid"]!);
        Assert.Equal(600_000, await erp.BalanceAsync(AccountKeys.EmployeeLoan));
        Assert.Equal(0, await erp.OutOfBalanceAsync());
        await Assert.ThrowsAsync<BusinessRuleException>(() => erp.ActAsync("employee-loans", loan, DocumentAction.Cancel, "salah"));
        await erp.ActAsync("payrolls", run, DocumentAction.Cancel, "salah");
        Assert.Equal(0m, (decimal)(await erp.GetAsync("employee-loans", loan))["repaid"]!);
    }
}

public class OvertimeTests(ErpFixture erp) : IClassFixture<ErpFixture>
{
    [Fact]
    public async Task Only_approved_overtime_is_paid_and_unused_leave_carries_over()
    {
        var month = new DateOnly(ErpFixture.Today.Year, ErpFixture.Today.Month, 1).AddMonths(-2);
        var day = month.AddDays(3);
        var e = await erp.MasterAsync("employees", new { code = "OT-1", name = "Lembur", joinedOn = month.AddYears(-2), baseSalary = 5_200_000, taxStatus = "TK/0", taxId = "9", leaveDays = 12 });
        await erp.Run<BagusErp.Kernel.Platform.ParameterService>(p => p.SetAsync(BagusErp.Hr.PayrollHandler.OvertimeApproval, "true"));
        await erp.PostAsync("attendance", await erp.DraftAsync("attendance", new { date = day, lines = new[] { new { employeeId = e, attendance = "Present", hours = 8, overtime = 4 } } }));
        await erp.PostAsync("overtime-requests", await erp.DraftAsync("overtime-requests", new { date = day, employeeId = e, hours = 2, reason = "Stok opname" }));
        var run = await erp.PostAsync("payrolls", await erp.DraftAsync("payrolls", new { year = month.Year, month = month.Month }));
        var line = (await erp.GetAsync("payrolls", run))["lines"]!.AsArray().Single(l => l!["employeeId"]!.ToString() == e.ToString())!;
        Assert.Equal(Math.Round(5_200_000m / 173m * 3.5m, 0, MidpointRounding.AwayFromZero), (decimal)line["overtime"]!); // two approved hours of the four
        await erp.Run<BagusErp.Kernel.Platform.ParameterService>(p => p.SetAsync(BagusErp.Hr.PayrollHandler.OvertimeApproval, "false"));

        await erp.Run<BagusErp.Kernel.Platform.ParameterService>(p => p.SetAsync(BagusErp.Hr.LeaveBalance.CarryOver, "5"));
        var lastYear = new DateOnly(ErpFixture.Today.Year - 1, 3, 2);
        await erp.PostAsync("leave-requests", await erp.DraftAsync("leave-requests", new { employeeId = e, type = "Annual", from = lastYear, to = lastYear.AddDays(3) }));
        var (allowed, _) = await erp.As(erp.Admin, sp => BagusErp.Hr.LeaveBalance.OfAsync(sp.GetRequiredService<BagusErp.Kernel.Data.ErpDbContext>(), sp.GetRequiredService<BagusErp.Kernel.Platform.ParameterService>(), e, ErpFixture.Today.Year, Guid.Empty, default));
        Assert.Equal(17, allowed); // twelve, and five of the eight left last year
    }
}
