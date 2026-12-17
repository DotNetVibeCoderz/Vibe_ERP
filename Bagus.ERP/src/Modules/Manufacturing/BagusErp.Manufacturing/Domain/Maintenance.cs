using System.ComponentModel.DataAnnotations;
using BagusErp.Abstractions;

namespace BagusErp.Manufacturing.Domain;

/// <summary>A machine or tool that needs care. With an interval, a preventive order is drafted when it is due.</summary>
[ErpType("equipment", "Equipment", Icon = "Build")]
public sealed class Equipment : MasterEntity
{
    [Field("Work center", Order = 1, List = true, Ref = "work-centers")] public Guid? WorkCenterId { get; set; }
    [Field("Serial number", Order = 2), MaxLength(64)] public string? SerialNo { get; set; }
    [Field("Maintain every (days)", Order = 3, List = true)] public int EveryDays { get; set; }
    [Field("Last maintained", Order = 4, List = true, ReadOnly = true)] public DateOnly? LastMaintainedOn { get; set; }
    [Field("Next due", Order = 5, List = true, ReadOnly = true)] public DateOnly? NextDue { get; set; }
}

public enum MaintenanceKind { Preventive, Repair }

/// <summary>Care or a repair of equipment. Spare parts leave stock when it is posted; the hours down are kept for the reports.</summary>
[ErpType("maintenance-orders", "Maintenance orders", Prefix = "MNT", Icon = "Handyman")]
public sealed class MaintenanceOrder : Document
{
    [Field("Equipment", Order = 1, List = true, Required = true, Ref = "equipment")] public Guid EquipmentId { get; set; }
    [Field("Kind", Order = 2, List = true)] public MaintenanceKind Kind { get; set; }
    [Field("Problem or task", Order = 3, Required = true, Multiline = true)] public string Task { get; set; } = "";
    [Field("Work done", Order = 4, Multiline = true)] public string? WorkDone { get; set; }
    [Field("Hours down", Order = 5, List = true)] public decimal DowntimeHours { get; set; }
    [Field("Parts from", Order = 6, Ref = "warehouses")] public Guid? WarehouseId { get; set; }
    [Field("Parts cost", Order = 100, List = true, ReadOnly = true)] public decimal PartsCost { get; set; }
    public List<MaintenancePart> Lines { get; set; } = [];
}

public sealed class MaintenancePart : DocumentLine
{
    [Field("Part", Order = 1, Required = true, Ref = "items")] public Guid ItemId { get; set; }
    [Field("Qty", Order = 2, Required = true)] public decimal Qty { get; set; } = 1;
}

/// <summary>A failure to meet a requirement, its cause and what prevents it from happening again. Posting closes it.</summary>
[ErpType("non-conformances", "Non-conformances", Prefix = "NCR", Icon = "ReportProblem")]
public sealed class NonConformance : Document
{
    [Field("Item", Order = 1, List = true, Ref = "items")] public Guid? ItemId { get; set; }
    [Field("Inspection", Order = 2, List = true, Ref = "inspections")] public Guid? InspectionId { get; set; }
    [Field("Qty affected", Order = 3)] public decimal Qty { get; set; }
    [Field("What happened", Order = 4, Required = true, Multiline = true)] public string Description { get; set; } = "";
    [Field("Cause", Order = 5, Multiline = true)] public string? Cause { get; set; }
    [Field("Correction", Order = 6, Multiline = true)] public string? Correction { get; set; }
    [Field("Prevention", Order = 7, Multiline = true)] public string? Prevention { get; set; }
    [Field("Responsible", Order = 8, List = true), MaxLength(128)] public string? Responsible { get; set; }
    [Field("Due", Order = 9, List = true)] public DateOnly? Due { get; set; }
}
