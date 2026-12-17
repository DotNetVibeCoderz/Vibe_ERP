using BagusErp.Abstractions;

namespace BagusErp.Manufacturing.Domain;

[ErpType("work-centers", "Work centers", Icon = "PrecisionManufacturing")]
public sealed class WorkCenter : MasterEntity
{
    [Field("Cost per hour", Order = 1, List = true)] public decimal HourlyRate { get; set; }
    [Field("Capacity (hours per day)", Order = 2, List = true)] public decimal HoursPerDay { get; set; } = 8;
}

[ErpType("routings", "Routings", Icon = "Route")]
public sealed class Routing : MasterEntity
{
    public List<RoutingStep> Lines { get; set; } = [];
}

public sealed class RoutingStep : DocumentLine
{
    [Field("Operation", Order = 1, Required = true)] public string Operation { get; set; } = "";
    [Field("Work center", Order = 2, Required = true, Ref = "work-centers")] public Guid WorkCenterId { get; set; }
    [Field("Setup hours", Order = 3)] public decimal SetupHours { get; set; }
    [Field("Hours per unit", Order = 4)] public decimal HoursPerUnit { get; set; }
}

[ErpType("boms", "Bills of materials", Icon = "Schema")]
public sealed class Bom : MasterEntity
{
    [Field("Finished item", Order = 1, List = true, Required = true, Ref = "items")] public Guid ItemId { get; set; }
    [Field("Output quantity", Order = 2, List = true)] public decimal OutputQty { get; set; } = 1;
    [Field("Routing", Order = 3, Ref = "routings")] public Guid? RoutingId { get; set; }
    [Field("Inspection required", Order = 4)] public bool RequireInspection { get; set; }
    /// <summary>Raised by each engineering change.</summary>
    [Field("Revision", Order = 5, List = true, ReadOnly = true)] public int Revision { get; set; }
    public List<BomLine> Lines { get; set; } = [];
}

public sealed class BomLine : DocumentLine
{
    [Field("Material", Order = 1, Required = true, Ref = "items")] public Guid ItemId { get; set; }
    [Field("Qty", Order = 2, Required = true)] public decimal Qty { get; set; } = 1;
    [Field("Scrap %", Order = 3)] public decimal ScrapPct { get; set; }
    /// <summary>Comes out of production instead of going in, such as sawdust or offcuts.</summary>
    [Field("By-product", Order = 4)] public bool ByProduct { get; set; }
    /// <summary>The part of the cost of production a by-product takes.</summary>
    [Field("Cost share %", Order = 5)] public decimal CostSharePct { get; set; }
}

/// <summary>Approved means released to the shop floor; posting completes it.</summary>
[ErpType("work-orders", "Work orders", Prefix = "WO", Icon = "Factory")]
public sealed class WorkOrder : Document
{
    [Field("Bill of materials", Order = 1, List = true, Required = true, Ref = "boms")] public Guid BomId { get; set; }
    [Field("Item", Order = 2, List = true, ReadOnly = true, Ref = "items")] public Guid ItemId { get; set; }
    [Field("Qty", Order = 3, List = true, Required = true)] public decimal Qty { get; set; } = 1;
    [Field("Warehouse", Order = 4, Required = true, Ref = "warehouses")] public Guid WarehouseId { get; set; }
    /// <summary>The day the customer or the next order needs it. The schedule puts the most urgent orders first.</summary>
    [Field("Needed by", Order = 4, List = true)] public DateOnly? NeededBy { get; set; }
    [Field("Planned start", Order = 5, List = true)] public DateOnly? PlannedStart { get; set; }
    [Field("Planned end", Order = 6, List = true)] public DateOnly? PlannedEnd { get; set; }
    [Field("Reference", Order = 7)] public string? Reference { get; set; }
    [Field("Serial numbers of the output", Order = 8)] public string? Serials { get; set; }
    /// <summary>Takes finished items apart into their materials, at the cost of the items.</summary>
    [Field("Disassemble", Order = 9, List = true)] public bool Disassemble { get; set; }
    /// <summary>Made by another company. Its fee becomes a bill of that company when the work order is posted.</summary>
    [Field("Subcontractor", Order = 10, List = true, Ref = "partners")] public Guid? SubcontractorId { get; set; }
    [Field("Fee per unit", Order = 11)] public decimal SubcontractFee { get; set; }
    /// <summary>Where the subcontractor takes the materials from, such as a warehouse at their site. Empty means the warehouse of the order.</summary>
    [Field("Materials at", Order = 12, Ref = "warehouses")] public Guid? MaterialsWarehouseId { get; set; }
    [Field("Material cost", Order = 100, ReadOnly = true)] public decimal MaterialCost { get; set; }
    [Field("Conversion cost", Order = 101, ReadOnly = true)] public decimal ConversionCost { get; set; }
    [Field("Unit cost", Order = 102, ReadOnly = true)] public decimal UnitCost { get; set; }
    public List<WorkOrderLine> Lines { get; set; } = [];
}

public sealed class WorkOrderLine : DocumentLine
{
    [Field("Material", Order = 1, Required = true, Ref = "items")] public Guid ItemId { get; set; }
    [Field("Qty", Order = 2, Required = true)] public decimal Qty { get; set; }
    [Field("Batch", Order = 3)] public string? BatchNo { get; set; }
    [Field("Serial numbers", Order = 4)] public string? Serials { get; set; }
    [Field("By-product", Order = 5, ReadOnly = true)] public bool ByProduct { get; set; }
    [Field("Cost share %", Order = 6, ReadOnly = true)] public decimal CostSharePct { get; set; }
}

public enum InspectionResult { Pass, Fail }

[ErpType("inspections", "Quality inspections", Prefix = "QC", Icon = "Verified")]
public sealed class Inspection : Document
{
    [Field("Work order", Order = 1, List = true, Required = true, Ref = "work-orders")] public Guid WorkOrderId { get; set; }
    [Field("Sample size", Order = 2, List = true)] public int SampleSize { get; set; } = 1;
    [Field("Defects", Order = 3, List = true)] public int Defects { get; set; }
    [Field("Defects allowed", Order = 4)] public int Allowed { get; set; }
    [Field("Result", Order = 5, List = true, ReadOnly = true)] public InspectionResult Result { get; set; }
}
