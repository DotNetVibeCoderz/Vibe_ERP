using System.ComponentModel.DataAnnotations;
using BagusErp.Abstractions;

namespace BagusErp.Manufacturing.Domain;

/// <summary>Production planned ahead of orders, such as for a season. MRP treats it as demand within its dates.</summary>
[ErpType("production-plans", "Master production schedule", Icon = "EventNote")]
public sealed class ProductionPlan : MasterEntity
{
    [Field("Item", Order = 1, List = true, Required = true, Ref = "items")] public Guid ItemId { get; set; }
    [Field("From", Order = 2, List = true, Required = true)] public DateOnly From { get; set; } = ErpClock.DefaultToday;
    [Field("To", Order = 3, List = true, Required = true)] public DateOnly To { get; set; } = ErpClock.DefaultToday.AddMonths(1);
    [Field("Qty", Order = 4, List = true, Required = true)] public decimal Qty { get; set; }
}

/// <summary>A change to a bill of materials. Posting it replaces the materials and keeps the old ones as an inactive revision.</summary>
[ErpType("engineering-changes", "Engineering changes", Prefix = "ECO", Icon = "ChangeCircle")]
public sealed class EngineeringChange : Document
{
    [Field("Bill of materials", Order = 1, List = true, Required = true, Ref = "boms")] public Guid BomId { get; set; }
    [Field("Reason", Order = 2, List = true, Required = true, Multiline = true)] public string Reason { get; set; } = "";
    [Field("Old revision kept as", Order = 100, ReadOnly = true), MaxLength(64)] public string? ArchivedAs { get; set; }
    public List<EngineeringChangeLine> Lines { get; set; } = [];
}

public sealed class EngineeringChangeLine : DocumentLine
{
    [Field("Material", Order = 1, Required = true, Ref = "items")] public Guid ItemId { get; set; }
    [Field("Qty", Order = 2, Required = true)] public decimal Qty { get; set; } = 1;
    [Field("Scrap %", Order = 3)] public decimal ScrapPct { get; set; }
    [Field("By-product", Order = 4)] public bool ByProduct { get; set; }
    [Field("Cost share %", Order = 5)] public decimal CostSharePct { get; set; }
}

public enum JobState { Waiting, Running, Paused, Done }

/// <summary>One operation of a released work order at its work center, with the time it really took.</summary>
[ErpType("job-cards", "Job cards", ReadOnly = true, Icon = "Assignment")]
public sealed class JobCard : MasterEntity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    [Field("Work order", Order = 1, List = true, Ref = "work-orders")] public Guid WorkOrderId { get; set; }
    [Field("Operation", Order = 2, List = true), MaxLength(128)] public string Operation { get; set; } = "";
    [Field("Work center", Order = 3, List = true, Ref = "work-centers")] public Guid WorkCenterId { get; set; }
    [Field("State", Order = 4, List = true)] public JobState State { get; set; }
    [Field("Planned hours", Order = 5, List = true)] public decimal PlannedHours { get; set; }
    [Field("Hours worked", Order = 6, List = true)] public decimal Hours { get; set; }
    [Field("Qty done", Order = 7, List = true)] public decimal QtyDone { get; set; }
    [Field("By", Order = 8, List = true), MaxLength(128)] public string? Operator { get; set; }
    public DateTime? RunningSince { get; set; }
    public int Step { get; set; }
}
