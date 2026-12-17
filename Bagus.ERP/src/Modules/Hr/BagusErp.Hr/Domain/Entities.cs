using System.ComponentModel.DataAnnotations;
using BagusErp.Abstractions;

namespace BagusErp.Hr.Domain;

[ErpType("departments", "Departments", Icon = "Groups")]
public sealed class Department : MasterEntity;

[ErpType("employees", "Employees", Icon = "Badge")]
public sealed class Employee : MasterEntity, ICompanyOwned
{
    public const string Sensitive = "hr.salary.read";
    public Guid CompanyId { get; set; }
    [Field("Department", Order = 1, List = true, Ref = "departments")] public Guid? DepartmentId { get; set; }
    /// <summary>Salary and employer contributions are costs of this part of the company.</summary>
    [Field("Cost center", Order = 8, Ref = "cost-centers")] public Guid? CostCenterId { get; set; }
    [Field("Position", Order = 2, List = true)] public string? Position { get; set; }
    [Field("Joined on", Order = 3, List = true)] public DateOnly JoinedOn { get; set; } = ErpClock.DefaultToday;
    [Field("Left on", Order = 4)] public DateOnly? LeftOn { get; set; }
    [Field("Email", Order = 5)] public string? Email { get; set; }
    /// <summary>PTKP status: TK/0 … TK/3 or K/0 … K/3.</summary>
    [Field("Tax status (PTKP)", Order = 6), MaxLength(8)] public string TaxStatus { get; set; } = "TK/0";
    [Field("National ID (NIK)", Order = 7, Permission = Sensitive), MaxLength(32)] public string? NationalId { get; set; }
    [Field("Tax ID (NPWP)", Order = 7, Permission = Sensitive), MaxLength(32)] public string? TaxId { get; set; }
    [Field("Base salary", Order = 8, Permission = Sensitive)] public decimal BaseSalary { get; set; }
    [Field("Fixed allowance", Order = 9, Permission = Sensitive)] public decimal Allowance { get; set; }
    [Field("Bank account", Order = 10, Permission = Sensitive)] public string? BankAccount { get; set; }
    [Field("Annual leave (days)", Order = 11)] public int LeaveDays { get; set; } = 12;
}

public enum AttendanceStatus { Present, Late, Sick, Absent }

/// <summary>One sheet per day with one line per employee.</summary>
[ErpType("attendance", "Attendance", Prefix = "ATT", Icon = "Schedule")]
public sealed class AttendanceSheet : Document
{
    public List<AttendanceLine> Lines { get; set; } = [];
}

public sealed class AttendanceLine : DocumentLine
{
    [Field("Employee", Order = 1, Required = true, Ref = "employees")] public Guid EmployeeId { get; set; }
    [Field("Status", Order = 2)] public AttendanceStatus Attendance { get; set; }
    [Field("Hours", Order = 3)] public decimal Hours { get; set; } = 8;
    [Field("Overtime hours", Order = 4)] public decimal Overtime { get; set; }
}

public enum LeaveType { Annual, Sick, Maternity, Unpaid }

[ErpType("leave-requests", "Leave requests", Prefix = "LV", Icon = "BeachAccess")]
public sealed class LeaveRequest : Document
{
    [Field("Employee", Order = 1, List = true, Required = true, Ref = "employees")] public Guid EmployeeId { get; set; }
    [Field("Type", Order = 2, List = true)] public LeaveType Type { get; set; }
    [Field("From", Order = 3, List = true, Required = true)] public DateOnly From { get; set; } = ErpClock.DefaultToday;
    [Field("To", Order = 4, List = true, Required = true)] public DateOnly To { get; set; } = ErpClock.DefaultToday;
    [Field("Working days", Order = 5, List = true, ReadOnly = true)] public int Days { get; set; }
}

[ErpType("payrolls", "Payroll runs", Prefix = "PRL", Icon = "RequestPage")]
public sealed class PayrollRun : Document
{
    [Field("Year", Order = 1, List = true)] public int Year { get; set; } = ErpClock.DefaultToday.Year;
    [Field("Month", Order = 2, List = true)] public int Month { get; set; } = ErpClock.DefaultToday.Month;
    [Field("Gross", Order = 100, List = true, ReadOnly = true)] public decimal Gross { get; set; }
    [Field("Income tax (PPh 21)", Order = 101, ReadOnly = true)] public decimal Tax { get; set; }
    [Field("Net pay", Order = 102, List = true, ReadOnly = true)] public decimal Net { get; set; }
    public List<PayrollLine> Lines { get; set; } = [];
    public override decimal ApprovalAmount => Gross;
}

public sealed class PayrollLine : DocumentLine
{
    [Field("Employee", Order = 1, ReadOnly = true, Ref = "employees")] public Guid EmployeeId { get; set; }
    [Field("Base salary", Order = 2, ReadOnly = true)] public decimal BaseSalary { get; set; }
    [Field("Allowance", Order = 3, ReadOnly = true)] public decimal Allowance { get; set; }
    [Field("Overtime", Order = 4, ReadOnly = true)] public decimal Overtime { get; set; }
    [Field("Deduction", Order = 5, ReadOnly = true)] public decimal Deduction { get; set; }
    [Field("BPJS employee", Order = 6, ReadOnly = true)] public decimal EmployeeBpjs { get; set; }
    [Field("BPJS employer", Order = 7, ReadOnly = true)] public decimal EmployerBpjs { get; set; }
    [Field("Income tax (PPh 21)", Order = 8, ReadOnly = true)] public decimal Tax { get; set; }
    [Field("Net pay", Order = 9, ReadOnly = true)] public decimal Net { get; set; }
    public decimal TaxableGross { get; set; }
    public decimal DeductiblePension { get; set; }
}
