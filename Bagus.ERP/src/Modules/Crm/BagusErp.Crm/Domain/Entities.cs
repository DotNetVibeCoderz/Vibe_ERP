using System.ComponentModel.DataAnnotations;
using BagusErp.Abstractions;

namespace BagusErp.Crm.Domain;

public enum LeadStage { New, Qualified, Proposal, Negotiation, Won, Lost }

[ErpType("leads", "Leads and opportunities", Prefix = "LEAD", Icon = "FilterAlt")]
public sealed class Lead : MasterEntity
{
    [Field("Stage", Order = 1, List = true)] public LeadStage Stage { get; set; }
    [Field("Company name", Order = 2, List = true)] public string? CompanyName { get; set; }
    [Field("Contact", Order = 3)] public string? Contact { get; set; }
    [Field("Email", Order = 4)] public string? Email { get; set; }
    [Field("Phone", Order = 5)] public string? Phone { get; set; }
    [Field("Expected value", Order = 6, List = true)] public decimal Amount { get; set; }
    [Field("Probability %", Order = 7, List = true)] public int Probability { get; set; } = 10;
    [Field("Expected close", Order = 8, List = true)] public DateOnly? ExpectedClose { get; set; }
    [Field("Source", Order = 9)] public string? Source { get; set; }
    [Field("Notes", Order = 10, Multiline = true)] public string? Notes { get; set; }
    [Field("Customer", Order = 11, Ref = "partners")] public Guid? PartnerId { get; set; }
}

public enum TicketStatus { Open, InProgress, Waiting, Closed }
public enum TicketPriority { Low, Normal, High, Urgent }

[ErpType("tickets", "Tickets", Prefix = "TCK", Icon = "SupportAgent")]
public sealed class Ticket : MasterEntity
{
    [Field("Status", Order = 1, List = true)] public TicketStatus Status { get; set; }
    [Field("Priority", Order = 2, List = true)] public TicketPriority Priority { get; set; } = TicketPriority.Normal;
    [Field("Customer", Order = 3, List = true, Ref = "partners")] public Guid? PartnerId { get; set; }
    [Field("Description", Order = 4, Multiline = true)] public string? Description { get; set; }
    [Field("Source", Order = 5, List = true), MaxLength(128)] public string? Source { get; set; }
    [Field("Answer by", Order = 6, List = true, ReadOnly = true)] public DateTime? RespondBy { get; set; }
    [Field("Solve by", Order = 7, ReadOnly = true)] public DateTime? ResolveBy { get; set; }
    [Field("Answered at", Order = 8, ReadOnly = true)] public DateTime? RespondedAt { get; set; }
    [Field("Solved at", Order = 9, ReadOnly = true)] public DateTime? ResolvedAt { get; set; }
    /// <summary>An answer or a solution came, or is still due, after its deadline.</summary>
    [Field("Late", Order = 10, List = true, ReadOnly = true)] public bool Late { get; set; }
}

[ErpType("projects", "Projects", Prefix = "PRJ", Icon = "Assignment")]
public sealed class Project : MasterEntity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    [Field("Customer", Order = 1, List = true, Ref = "partners")] public Guid? PartnerId { get; set; }
    [Field("Start", Order = 2, List = true)] public DateOnly? Start { get; set; }
    [Field("End", Order = 3, List = true)] public DateOnly? End { get; set; }
    [Field("Budget", Order = 4, List = true)] public decimal Budget { get; set; }
    [Field("Billing rate per hour", Order = 5)] public decimal HourlyRate { get; set; }
    [Field("Tax", Order = 6, Ref = "tax-rules", RefByCode = true), MaxLength(32)] public string? TaxCode { get; set; }
}

public enum TaskState { Todo, Doing, Done }

[ErpType("project-tasks", "Project tasks", Prefix = "TSK", Icon = "TaskAlt")]
public sealed class ProjectTask : MasterEntity
{
    [Field("Project", Order = 1, List = true, Required = true, Ref = "projects")] public Guid ProjectId { get; set; }
    [Field("Status", Order = 2, List = true)] public TaskState State { get; set; }
    [Field("Assignee", Order = 3, List = true, Ref = "employees")] public Guid? AssigneeId { get; set; }
    [Field("Start", Order = 4, List = true)] public DateOnly Start { get; set; } = ErpClock.DefaultToday;
    [Field("End", Order = 5, List = true)] public DateOnly End { get; set; } = ErpClock.DefaultToday.AddDays(7);
}

[ErpType("timesheets", "Timesheets", Prefix = "TS", Icon = "Timer")]
public sealed class Timesheet : Document
{
    [Field("Project", Order = 1, List = true, Required = true, Ref = "projects")] public Guid ProjectId { get; set; }
    [Field("Employee", Order = 2, List = true, Ref = "employees")] public Guid? EmployeeId { get; set; }
    [Field("Total hours", Order = 100, List = true, ReadOnly = true)] public decimal TotalHours { get; set; }
    [Field("Billed", Order = 101, List = true, ReadOnly = true)] public bool Billed { get; set; }
    public List<TimesheetLine> Lines { get; set; } = [];
}

public sealed class TimesheetLine : DocumentLine
{
    [Field("Date", Order = 1, Required = true)] public DateOnly Date { get; set; } = ErpClock.DefaultToday;
    [Field("Task", Order = 2, Ref = "project-tasks")] public Guid? TaskId { get; set; }
    [Field("Description", Order = 3)] public string? Description { get; set; }
    [Field("Hours", Order = 4)] public decimal Hours { get; set; } = 1;
}
