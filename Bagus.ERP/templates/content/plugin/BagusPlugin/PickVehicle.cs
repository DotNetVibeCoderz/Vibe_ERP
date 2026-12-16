using System.ComponentModel.DataAnnotations;
using BagusErp.Abstractions;
using BagusErp.Kernel.Data;
using Microsoft.EntityFrameworkCore;

namespace BagusPlugin;

public sealed record Load([property: Range(0.1, 100_000)] decimal WeightKg);
public sealed record Choice(string? PlateNumber, decimal FreeKg);

/// <summary>Available as POST /api/v1/functions/bagusplugin-pick-vehicle, in workflows and, because it only reads, to the assistant.</summary>
public sealed class PickVehicle(ErpDbContext db) : ErpFunction<Load, Choice>
{
    public override string Key => "bagusplugin-pick-vehicle";
    public override string Title => "Pick a vehicle";
    public override string Description => "The smallest active vehicle that can carry a weight in kilograms.";
    public override string Permission => "bagusplugin.bagusplugin-vehicles.read";
    public override bool ReadOnly => true;

    protected override async Task<Choice> RunAsync(Load load, CancellationToken ct)
    {
        var fits = await db.Set<Vehicle>().AsNoTracking().Where(v => v.Active && v.CapacityKg >= load.WeightKg).OrderBy(v => v.CapacityKg).ThenBy(v => v.Code).FirstOrDefaultAsync(ct);
        return fits is null ? new(null, 0) : new(fits.PlateNumber, fits.CapacityKg - load.WeightKg);
    }
}
