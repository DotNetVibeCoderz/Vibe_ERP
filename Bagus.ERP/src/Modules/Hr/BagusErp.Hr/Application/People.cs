using BagusErp.Abstractions;
using BagusErp.Hr.Domain;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Documents;
using Microsoft.EntityFrameworkCore;

namespace BagusErp.Hr.Application;

public sealed class RecruitmentService(ErpDbContext db, ErpContext ctx)
{
    /// <summary>Makes the applicant an employee, with the salary of the opening.</summary>
    public async Task<Guid> HireAsync(Guid applicantId, DateOnly start, CancellationToken ct = default)
    {
        ctx.Require("hr.employees.create");
        return await db.InTransactionAsync(async () =>
        {
            var a = await db.Set<Applicant>().FirstOrDefaultAsync(x => x.Id == applicantId, ct) ?? throw new NotFoundException("Record was not found.");
            if (a.EmployeeId is not null) throw new BusinessRuleException($"{a.Name} is already an employee.");
            var o = await db.Set<JobOpening>().FirstAsync(x => x.Id == a.OpeningId, ct);
            var hired = await db.Set<Applicant>().CountAsync(x => x.OpeningId == o.Id && x.EmployeeId != null, ct);
            if (hired >= o.Openings) throw new BusinessRuleException($"All {o.Openings} places of {o.Position} are filled.");
            var e = new Employee { Code = $"EMP-{a.Code}", Name = a.Name, Email = a.Email, DepartmentId = o.DepartmentId, Position = o.Position, JoinedOn = start, BaseSalary = o.Salary };
            db.Add(e);
            (a.Stage, a.EmployeeId) = (ApplicantStage.Hired, e.Id);
            // Onboarding starts from the template, when there is one.
            if (await db.Set<ChecklistTemplate>().AsNoTracking().Where(t => t.Active && t.Kind == ChecklistKind.Onboarding).OrderBy(t => t.Code).FirstOrDefaultAsync(ct) is { } t)
                db.Add(new HrChecklist { Date = start, EmployeeId = e.Id, Kind = ChecklistKind.Onboarding, Lines = [.. t.Lines.Select(l => new ChecklistTask { LineNo = l.LineNo, Task = l.Task, Responsible = l.Responsible })] });
            await db.SaveChangesAsync(ct);
            return e.Id;
        }, ct);
    }
}

public sealed class ChecklistHandler(ErpDbContext db) : DocumentHandler<HrChecklist>
{
    protected override async Task BeforeSaveAsync(HrChecklist c, CancellationToken ct)
    {
        if (c.Lines.Count > 0) return;
        var kind = c.Kind;
        if (await db.Set<ChecklistTemplate>().AsNoTracking().Where(t => t.Active && t.Kind == kind).OrderBy(t => t.Code).FirstOrDefaultAsync(ct) is { } t)
            c.Lines.AddRange(t.Lines.Select(l => new ChecklistTask { LineNo = l.LineNo, Task = l.Task, Responsible = l.Responsible }));
    }

    protected override Task ValidateAsync(HrChecklist c, CancellationToken ct)
    {
        if (c.Lines.Find(l => !l.Done) is { } open) throw new BusinessRuleException($"Task {open.LineNo} is not done: {open.Task}");
        if (c.Kind == ChecklistKind.Exit && c.LastDay is null) throw new ValidationException("Give the last working day.");
        return Task.CompletedTask;
    }

    protected override async Task PostAsync(HrChecklist c, CancellationToken ct)
    {
        if (c.Kind != ChecklistKind.Exit) return;
        var e = await db.Set<Employee>().FirstAsync(x => x.Id == c.EmployeeId, ct);
        e.LeftOn = c.LastDay;
    }

    protected override async Task CancelAsync(HrChecklist c, CancellationToken ct)
    {
        if (c.Kind == ChecklistKind.Exit && await db.Set<Employee>().FirstOrDefaultAsync(x => x.Id == c.EmployeeId, ct) is { } e && e.LeftOn == c.LastDay) e.LeftOn = null;
    }
}

public sealed class AppraisalHandler : DocumentHandler<Appraisal>
{
    protected override Task BeforeSaveAsync(Appraisal a, CancellationToken ct)
    {
        if (a.Lines.Any(l => l.Weight < 0 || l.Rating is < 0 or > 5)) throw new ValidationException("Weights are positive and scores between 1 and 5.");
        var weight = a.Lines.Sum(l => l.Weight);
        a.Score = weight == 0 ? 0 : Money.Round(a.Lines.Sum(l => l.Weight * l.Rating) / weight, 2);
        return Task.CompletedTask;
    }

    protected override Task ValidateAsync(Appraisal a, CancellationToken ct) =>
        a.Lines.Sum(l => l.Weight) != 100 ? throw new ValidationException("The weights of the goals add up to 100%.") : Task.CompletedTask;
}

/// <summary>Passing a training gives its skill, or raises the level of the skill the employee has.</summary>
public sealed class TrainingRule(ErpDbContext db) : IRecordRule
{
    public async Task CheckAsync(AuditableEntity record, CancellationToken ct)
    {
        var t = (Training)record;
        if (string.IsNullOrWhiteSpace(t.Skill)) return;
        var skill = t.Skill.Trim();
        foreach (var a in t.Lines.Where(l => l.Passed))
        {
            var employee = a.EmployeeId;
            var have = await db.Set<EmployeeSkill>().FirstOrDefaultAsync(s => s.EmployeeId == employee && s.Skill == skill, ct);
            if (have is null) db.Add(new EmployeeSkill { Code = $"{t.Code}-{a.LineNo}", Name = skill, EmployeeId = employee, Skill = skill, Level = t.Level });
            else if (have.Level < t.Level) have.Level = t.Level;
        }
    }
}
