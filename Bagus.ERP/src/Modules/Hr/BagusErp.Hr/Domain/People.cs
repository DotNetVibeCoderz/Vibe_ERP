using System.ComponentModel.DataAnnotations;
using BagusErp.Abstractions;

namespace BagusErp.Hr.Domain;

[ErpType("job-openings", "Job openings", Icon = "Work")]
public sealed class JobOpening : MasterEntity
{
    [Field("Department", Order = 1, List = true, Ref = "departments")] public Guid? DepartmentId { get; set; }
    [Field("Position", Order = 2, List = true, Required = true), MaxLength(128)] public string Position { get; set; } = "";
    [Field("Openings", Order = 3, List = true)] public int Openings { get; set; } = 1;
    [Field("Offered salary", Order = 4, Permission = Employee.Sensitive)] public decimal Salary { get; set; }
    [Field("Description", Order = 5, Multiline = true)] public string? Description { get; set; }
}

public enum ApplicantStage { Applied, Screening, Interview, Offer, Hired, Rejected }

[ErpType("applicants", "Applicants", Icon = "PersonSearch")]
public sealed class Applicant : MasterEntity
{
    [Field("Job opening", Order = 1, List = true, Required = true, Ref = "job-openings")] public Guid OpeningId { get; set; }
    [Field("Stage", Order = 2, List = true)] public ApplicantStage Stage { get; set; }
    [Field("Email", Order = 3, List = true), MaxLength(256)] public string? Email { get; set; }
    [Field("Phone", Order = 4), MaxLength(64)] public string? Phone { get; set; }
    [Field("Rating (1-5)", Order = 5, List = true)] public int Rating { get; set; }
    [Field("Notes", Order = 6, Multiline = true)] public string? Notes { get; set; }
    [Field("Employee", Order = 7, ReadOnly = true, Ref = "employees")] public Guid? EmployeeId { get; set; }
}

public enum ChecklistKind { Onboarding, Exit }

/// <summary>The tasks every new or leaving employee goes through. A checklist copies them.</summary>
[ErpType("checklist-templates", "Checklist templates", Icon = "Checklist")]
public sealed class ChecklistTemplate : MasterEntity
{
    [Field("Kind", Order = 1, List = true)] public ChecklistKind Kind { get; set; }
    public List<ChecklistTask> Lines { get; set; } = [];
}

/// <summary>Onboarding or exit of one employee. Posting it needs every task done; an exit sets the last day of the employee.</summary>
[ErpType("hr-checklists", "Onboarding and exit", Prefix = "CHK", Icon = "FactCheck")]
public sealed class HrChecklist : Document
{
    [Field("Employee", Order = 1, List = true, Required = true, Ref = "employees")] public Guid EmployeeId { get; set; }
    [Field("Kind", Order = 2, List = true)] public ChecklistKind Kind { get; set; }
    [Field("Last working day", Order = 3)] public DateOnly? LastDay { get; set; }
    public List<ChecklistTask> Lines { get; set; } = [];
}

public sealed class ChecklistTask : DocumentLine
{
    [Field("Task", Order = 1, Required = true)] public string Task { get; set; } = "";
    [Field("Who", Order = 2), MaxLength(128)] public string? Responsible { get; set; }
    [Field("Done", Order = 3)] public bool Done { get; set; }
}

[ErpType("appraisals", "Appraisals", Prefix = "APR", Icon = "Grade")]
public sealed class Appraisal : Document
{
    [Field("Employee", Order = 1, List = true, Required = true, Ref = "employees")] public Guid EmployeeId { get; set; }
    [Field("Period", Order = 2, List = true, Required = true), MaxLength(64)] public string Period { get; set; } = "";
    [Field("Reviewer", Order = 3, List = true), MaxLength(128)] public string? Reviewer { get; set; }
    [Field("Score", Order = 100, List = true, ReadOnly = true)] public decimal Score { get; set; }
    [Field("Summary", Order = 4, Multiline = true)] public string? Summary { get; set; }
    public List<AppraisalGoal> Lines { get; set; } = [];
}

public sealed class AppraisalGoal : DocumentLine
{
    [Field("Goal", Order = 1, Required = true)] public string Goal { get; set; } = "";
    [Field("Weight %", Order = 2, Required = true)] public decimal Weight { get; set; }
    [Field("Score (1-5)", Order = 3)] public decimal Rating { get; set; }
}

[ErpType("trainings", "Training", Icon = "School")]
public sealed class Training : MasterEntity
{
    [Field("Date", Order = 1, List = true)] public DateOnly Date { get; set; } = ErpClock.DefaultToday;
    [Field("Trainer", Order = 2, List = true), MaxLength(128)] public string? Trainer { get; set; }
    /// <summary>Those who pass get this skill at the given level.</summary>
    [Field("Skill", Order = 3, List = true), MaxLength(128)] public string? Skill { get; set; }
    [Field("Level reached", Order = 4)] public int Level { get; set; } = 1;
    public List<TrainingAttendee> Lines { get; set; } = [];
}

public sealed class TrainingAttendee : DocumentLine
{
    [Field("Employee", Order = 1, Required = true, Ref = "employees")] public Guid EmployeeId { get; set; }
    [Field("Passed", Order = 2)] public bool Passed { get; set; }
}

[ErpType("employee-skills", "Skills", Icon = "Psychology")]
public sealed class EmployeeSkill : MasterEntity
{
    [Field("Employee", Order = 1, List = true, Required = true, Ref = "employees")] public Guid EmployeeId { get; set; }
    [Field("Skill", Order = 2, List = true, Required = true), MaxLength(128)] public string Skill { get; set; } = "";
    [Field("Level (1-5)", Order = 3, List = true)] public int Level { get; set; } = 1;
}
