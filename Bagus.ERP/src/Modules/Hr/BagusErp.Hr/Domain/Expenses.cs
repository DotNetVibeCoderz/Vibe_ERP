using System.ComponentModel.DataAnnotations;
using BagusErp.Abstractions;

namespace BagusErp.Hr.Domain;

/// <summary>Cash given to an employee for costs to come. It is open until expense claims account for it.</summary>
[ErpType("cash-advances", "Cash advances", Prefix = "ADV", Icon = "Savings")]
public sealed class CashAdvance : Document
{
    [Field("Employee", Order = 1, List = true, Required = true, Ref = "employees")] public Guid EmployeeId { get; set; }
    [Field("Purpose", Order = 2, List = true, Required = true), MaxLength(256)] public string Purpose { get; set; } = "";
    [Field("Amount", Order = 3, List = true, Required = true)] public decimal Amount { get; set; }
    [Field("Paid from", Order = 4, Required = true, Ref = "accounts")] public Guid CashAccountId { get; set; }
    [Field("Accounted for", Order = 100, List = true, ReadOnly = true)] public decimal Settled { get; set; }
    public override decimal ApprovalAmount => Amount;
}

/// <summary>Costs an employee paid, with receipts as attachments. An advance is used first; the rest is paid out or owed.</summary>
[ErpType("expense-claims", "Expense claims", Prefix = "EXP", Icon = "ReceiptLong")]
public sealed class ExpenseClaim : Document
{
    [Field("Employee", Order = 1, List = true, Required = true, Ref = "employees")] public Guid EmployeeId { get; set; }
    [Field("Against advance", Order = 2, List = true, Ref = "cash-advances")] public Guid? AdvanceId { get; set; }
    /// <summary>Pays what the advance does not cover. Without it, the company owes the employee.</summary>
    [Field("Pay the rest from", Order = 3, Ref = "accounts")] public Guid? CashAccountId { get; set; }
    [Field("Total", Order = 100, List = true, ReadOnly = true)] public decimal Total { get; set; }
    [Field("From the advance", Order = 101, ReadOnly = true)] public decimal FromAdvance { get; set; }
    public List<ExpenseLine> Lines { get; set; } = [];
    public override decimal ApprovalAmount => Total;
}

public sealed class ExpenseLine : DocumentLine
{
    [Field("Spent on", Order = 1)] public DateOnly? SpentOn { get; set; }
    [Field("Description", Order = 2, Required = true)] public string Description { get; set; } = "";
    [Field("Expense account", Order = 3, Required = true, Ref = "accounts")] public Guid AccountId { get; set; }
    [Field("Amount", Order = 4, Required = true)] public decimal Amount { get; set; }
    /// <summary>Without one, the cost center of the employee.</summary>
    [Field("Cost center", Order = 5, Ref = "cost-centers")] public Guid? CostCenterId { get; set; }
}
