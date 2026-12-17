using System.ComponentModel.DataAnnotations;
using BagusErp.Abstractions;

namespace BagusErp.Finance.Domain;

[ErpType("vehicles", "Vehicles", Icon = "DirectionsCar")]
public sealed class Vehicle : MasterEntity
{
    [Field("Plate", Order = 1, List = true, Required = true), MaxLength(16)] public string Plate { get; set; } = "";
    [Field("Model", Order = 2, List = true), MaxLength(128)] public string? Model { get; set; }
    [Field("Driver", Order = 3, List = true), MaxLength(128)] public string? Driver { get; set; }
    [Field("Odometer (km)", Order = 4, List = true, ReadOnly = true)] public decimal Odometer { get; set; }
    [Field("Tax due (STNK)", Order = 5, List = true)] public DateOnly? TaxDue { get; set; }
    [Field("Cost center", Order = 6, Ref = "cost-centers")] public Guid? CostCenterId { get; set; }
}

public enum VehicleLogKind { Fuel, Service, Toll, Other }

/// <summary>A cost of a vehicle with the odometer at that moment. Posting books the cost from the cash account.</summary>
[ErpType("vehicle-costs", "Vehicle costs", Prefix = "VL", Icon = "LocalGasStation")]
public sealed class VehicleLog : Document
{
    [Field("Vehicle", Order = 1, List = true, Required = true, Ref = "vehicles")] public Guid VehicleId { get; set; }
    [Field("Kind", Order = 2, List = true)] public VehicleLogKind Kind { get; set; }
    [Field("Odometer (km)", Order = 3, List = true)] public decimal Odometer { get; set; }
    [Field("Litres", Order = 4)] public decimal Litres { get; set; }
    [Field("Amount", Order = 5, List = true, Required = true)] public decimal Amount { get; set; }
    [Field("Paid from", Order = 6, Required = true, Ref = "accounts")] public Guid CashAccountId { get; set; }
    [Field("Expense account", Order = 7, Ref = "accounts")] public Guid? ExpenseAccountId { get; set; }
}
