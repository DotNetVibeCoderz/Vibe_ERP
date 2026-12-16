using BagusErp.Abstractions;
using BagusErp.Kernel;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Documents;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace BagusPlugin;

/// <summary>The attributes give this record a table, list, form, REST API, permissions, import and export.</summary>
[ErpType("bagusplugin-vehicles", "Vehicles", Icon = "LocalShipping")]
public sealed class Vehicle : MasterEntity
{
    [Field("Plate number", Order = 1, List = true, Required = true)] public string PlateNumber { get; set; } = "";
    [Field("Capacity (kg)", Order = 2, List = true)] public decimal CapacityKg { get; set; } = 1000;
}

/// <summary>Runs on every save, from any channel.</summary>
public sealed class VehicleRule : IRecordRule
{
    public Task CheckAsync(AuditableEntity record, CancellationToken ct) =>
        ((Vehicle)record).CapacityKg > 0 ? Task.CompletedTask : throw new ValidationException("Capacity must be greater than zero.");
}

/// <summary>Reacts to posted deliveries. Events may arrive twice, so make changes idempotent.</summary>
public sealed class DeliveryHandler(ILogger<DeliveryHandler> log) : IEventHandler
{
    public bool Handles(string eventType) => eventType == "deliveries.posted";
    public Task HandleAsync(ErpEvent e, CancellationToken ct) { log.LogInformation("Delivery posted: {Payload}", e.Payload); return Task.CompletedTask; }
}

public sealed class PluginModule : IErpModule
{
    public ModuleManifest Manifest { get; } = new("bagusplugin", "BagusPlugin", "1.0.0") { Icon = "LocalShipping", Order = 200 };

    public void ConfigureServices(IServiceCollection services, IConfiguration config) =>
        services.AddRecordRule<Vehicle, VehicleRule>().AddScoped<IEventHandler, DeliveryHandler>();

    public void MapEndpoints(IEndpointRouteBuilder routes) => routes.MapGet("/bagusplugin/capacity", async (ErpDbContext db, ErpContext ctx, CancellationToken ct) =>
    {
        ctx.Require("bagusplugin.bagusplugin-vehicles.read");
        return Results.Ok(new { TotalKg = (await db.Set<Vehicle>().Where(v => v.Active).Select(v => v.CapacityKg).ToListAsync(ct)).Sum() });
    }).WithTags("BagusPlugin");
}
