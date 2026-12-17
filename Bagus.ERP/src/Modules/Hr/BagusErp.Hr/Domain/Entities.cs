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
    /// <summary>The user of this employee, for the self-service page.</summary>
    [Field("User name", Order = 12), System.ComponentModel.DataAnnotations.MaxLength(128)] public string? UserName { get; set; }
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

/// <summary>Working hours of a shift. Assign it to employees for periods.</summary>
[ErpType("shifts", "Shifts", Icon = "AccessTime")]
public sealed class Shift : MasterEntity
{
    [Field("Starts", Order = 1, List = true), MaxLength(5)] public string Starts { get; set; } = "08:00";
    [Field("Ends", Order = 2, List = true), MaxLength(5)] public string Ends { get; set; } = "17:00";
    [Field("Break (minutes)", Order = 3)] public int BreakMinutes { get; set; } = 60;
}

[ErpType("shift-assignments", "Shift assignments", Icon = "EventAvailable")]
public sealed class ShiftAssignment : MasterEntity
{
    [Field("Employee", Order = 1, List = true, Required = true, Ref = "employees")] public Guid EmployeeId { get; set; }
    [Field("Shift", Order = 2, List = true, Required = true, Ref = "shifts")] public Guid ShiftId { get; set; }
    [Field("From", Order = 3, List = true, Required = true)] public DateOnly From { get; set; } = ErpClock.DefaultToday;
    [Field("To", Order = 4, List = true)] public DateOnly? To { get; set; }
}

/// <summary>Overtime asked for before it is worked. With approval required, payroll pays only approved hours.</summary>
[ErpType("overtime-requests", "Overtime requests", Prefix = "OT", Icon = "MoreTime")]
public sealed class OvertimeRequest : Document
{
    [Field("Employee", Order = 1, List = true, Required = true, Ref = "employees")] public Guid EmployeeId { get; set; }
    [Field("Hours", Order = 2, List = true, Required = true)] public decimal Hours { get; set; }
    [Field("Reason", Order = 3, Required = true, Multiline = true)] public string Reason { get; set; } = "";
}

public enum PayKind { Earning, Deduction }

/// <summary>A kind of pay beyond the salary: a transport allowance, a cooperative deduction.</summary>
[ErpType("pay-components", "Pay components", Icon = "Payments")]
public sealed class PayComponent : MasterEntity
{
    [Field("Kind", Order = 1, List = true)] public PayKind Kind { get; set; }
    /// <summary>Earnings only: counts for PPh 21. Deductions are always taken from the net pay.</summary>
    [Field("Taxable", Order = 2, List = true)] public bool Taxable { get; set; } = true;
}

/// <summary>A pay component of one employee, for a period.</summary>
[ErpType("employee-pay", "Employee pay components", Icon = "PriceChange")]
public sealed class EmployeePay : MasterEntity
{
    [Field("Employee", Order = 1, List = true, Required = true, Ref = "employees")] public Guid EmployeeId { get; set; }
    [Field("Component", Order = 2, List = true, Required = true, Ref = "pay-components")] public Guid ComponentId { get; set; }
    [Field("Monthly amount", Order = 3, List = true, Permission = Employee.Sensitive)] public decimal Amount { get; set; }
    [Field("From", Order = 4, List = true)] public DateOnly? From { get; set; }
    [Field("To", Order = 5, List = true)] public DateOnly? To { get; set; }
}

/// <summary>Money lent to an employee and paid back by deductions from the salary.</summary>
[ErpType("employee-loans", "Employee loans", Prefix = "ELN", Icon = "Handshake")]
public sealed class EmployeeLoan : Document
{
    [Field("Employee", Order = 1, List = true, Required = true, Ref = "employees")] public Guid EmployeeId { get; set; }
    [Field("Amount", Order = 2, List = true, Required = true)] public decimal Amount { get; set; }
    [Field("Monthly deduction", Order = 3, List = true, Required = true)] public decimal Instalment { get; set; }
    [Field("Paid from", Order = 4, Required = true, Ref = "accounts")] public Guid CashAccountId { get; set; }
    [Field("Repaid", Order = 100, List = true, ReadOnly = true)] public decimal Repaid { get; set; }
    public override decimal ApprovalAmount => Amount;
}

[ErpType("payrolls", "Payroll runs", Prefix = "PRL", Icon = "RequestPage")]
public sealed class PayrollRun : Document
{
    /// <summary>Pays the religious holiday allowance (THR) with this month: a month's wage after a year of service, a share of it before.</summary>
    [Field("With THR", Order = 3, List = true)] public bool PayThr { get; set; }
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
    [Field("THR", Order = 5, ReadOnly = true)] public decimal Thr { get; set; }
    [Field("Other pay", Order = 5, ReadOnly = true)] public decimal OtherPay { get; set; }
    /// <summary>Taken from the net pay: deduction components and loan instalments.</summary>
    [Field("Deducted from net", Order = 5, ReadOnly = true)] public decimal NetDeductions { get; set; }
    [Field("Loan repaid", Order = 5, ReadOnly = true)] public decimal LoanRepaid { get; set; }
    [Field("BPJS employee", Order = 6, ReadOnly = true)] public decimal EmployeeBpjs { get; set; }
    [Field("BPJS employer", Order = 7, ReadOnly = true)] public decimal EmployerBpjs { get; set; }
    [Field("Income tax (PPh 21)", Order = 8, ReadOnly = true)] public decimal Tax { get; set; }
    [Field("Net pay", Order = 9, ReadOnly = true)] public decimal Net { get; set; }
    public decimal TaxableGross { get; set; }
    public decimal DeductiblePension { get; set; }
}
