using System.Text.Json.Nodes;
using BagusErp.Abstractions;
using BagusErp.Hr.Application;
using BagusErp.Hr.Domain;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Documents;
using Microsoft.EntityFrameworkCore;

namespace BagusErp.Tests;

/// <summary>Recruitment, onboarding and exit, appraisals, training and self-service.</summary>
public class PeopleTests(ErpFixture erp) : IClassFixture<ErpFixture>
{
    private static DateOnly Today => ErpFixture.Today;

    [Fact]
    public async Task An_applicant_is_hired_onboarded_and_leaves_through_checklists()
    {
        await erp.MasterAsync("checklist-templates", new { code = "ONB", name = "Orientasi", kind = "Onboarding", lines = new[] { new { task = "Laptop", responsible = "IT" }, new { task = "BPJS", responsible = "HR" } } });
        await erp.MasterAsync("checklist-templates", new { code = "EXIT", name = "Keluar", kind = "Exit", lines = new[] { new { task = "Kembalikan laptop" } } });
        var opening = await erp.MasterAsync("job-openings", new { code = "JOB-1", name = "Akuntan", position = "Akuntan", openings = 1, salary = 7_000_000 });
        var ana = await erp.MasterAsync("applicants", new { code = "APL-1", name = "Ana", openingId = opening, email = "ana@contoh.example" });
        var bob = await erp.MasterAsync("applicants", new { code = "APL-2", name = "Bob", openingId = opening });
        var employee = await erp.Run<RecruitmentService, Guid>(s => s.HireAsync(ana, Today));
        await Assert.ThrowsAsync<BusinessRuleException>(() => erp.Run<RecruitmentService, Guid>(s => s.HireAsync(bob, Today))); // the one place is filled
        Assert.Equal(7_000_000m, (decimal)(await erp.GetAsync("employees", employee))["baseSalary"]!);

        var onboarding = await erp.As(erp.Admin, sp => sp.GetRequiredService<ErpDbContext>().Set<HrChecklist>().Where(c => c.EmployeeId == employee).Select(c => c.Id).SingleAsync());
        await Assert.ThrowsAsync<BusinessRuleException>(() => erp.PostAsync("hr-checklists", onboarding));
        var d = await erp.GetAsync("hr-checklists", onboarding);
        foreach (var l in d["lines"]!.AsArray()) l!["done"] = true;
        await erp.Run<DocumentService, JsonObject>(s => s.UpdateAsync("hr-checklists", onboarding, d, (int)d["version"]!));
        await erp.PostAsync("hr-checklists", onboarding);

        var exit = await erp.DraftAsync("hr-checklists", new { employeeId = employee, kind = "Exit", lastDay = Today.AddDays(30) });
        var x = await erp.GetAsync("hr-checklists", exit);
        Assert.Equal("Kembalikan laptop", x["lines"]![0]!["task"]!.ToString());
        x["lines"]![0]!["done"] = true;
        await erp.Run<DocumentService, JsonObject>(s => s.UpdateAsync("hr-checklists", exit, x, (int)x["version"]!));
        await erp.PostAsync("hr-checklists", exit);
        Assert.Equal(Today.AddDays(30).ToString("yyyy-MM-dd"), (await erp.GetAsync("employees", employee))["leftOn"]!.ToString());
    }

    [Fact]
    public async Task Appraisals_weigh_goals_and_passed_training_gives_a_skill()
    {
        var e = await erp.MasterAsync("employees", new { code = "PP-1", name = "Citra", baseSalary = 1 });
        await Assert.ThrowsAsync<ValidationException>(async () => await erp.PostAsync("appraisals", await erp.DraftAsync("appraisals", new { employeeId = e, period = "2026", lines = new[] { new { goal = "Target", weight = 50, rating = 4 } } })));
        var a = await erp.PostAsync("appraisals", await erp.DraftAsync("appraisals", new { employeeId = e, period = "2026 H2", lines = new[] { new { goal = "Penjualan", weight = 60, rating = 4 }, new { goal = "Laporan", weight = 40, rating = 3 } } }));
        Assert.Equal(3.6m, (decimal)(await erp.GetAsync("appraisals", a))["score"]!);
        await erp.MasterAsync("trainings", new { code = "TR-1", name = "Excel lanjutan", skill = "Excel", level = 3, lines = new[] { new { employeeId = e, passed = true } } });
        Assert.Equal(3, await erp.As(erp.Admin, sp => sp.GetRequiredService<ErpDbContext>().Set<EmployeeSkill>().Where(s => s.EmployeeId == e && s.Skill == "Excel").Select(s => s.Level).SingleAsync()));
    }

    [Fact]
    public async Task Employees_see_only_themselves_and_ask_for_leave()
    {
        var me = erp.User("dina", null, [], SelfService.Use);
        await Assert.ThrowsAsync<BusinessRuleException>(() => erp.As(me, sp => sp.GetRequiredService<SelfService>().OverviewAsync()));
        var e = await erp.MasterAsync("employees", new { code = "PP-DINA", name = "Dina", userName = "dina", baseSalary = 1, leaveDays = 12, joinedOn = Today.AddYears(-1) });
        var day = Today.AddDays(14);
        while (day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) day = day.AddDays(1);
        var no = await erp.As(me, sp => sp.GetRequiredService<SelfService>().RequestLeaveAsync(LeaveType.Annual, day, day));
        var mine = await erp.As(me, sp => sp.GetRequiredService<SelfService>().OverviewAsync());
        Assert.Equal(("Dina", no), (mine.Name, mine.Requests.Single().DocNo));
        await Assert.ThrowsAsync<ForbiddenException>(() => erp.As(me, sp => sp.GetRequiredService<EntityService>().GetAsync("employees", e)));
    }
}
