using BagusErp.Abstractions;
using BagusErp.Kernel;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace BagusPlugin;

/// <summary>Tells the ERP what this plugin adds. Record types are found by their attributes and need no line here.</summary>
public sealed class PluginModule : IErpModule
{
    public ModuleManifest Manifest { get; } = new("bagusplugin", "BagusPlugin", "1.2.0") { Icon = "LocalShipping", Order = 200 };

    public void ConfigureServices(IServiceCollection services, IConfiguration config) => services
        .AddRecordRule<Vehicle, VehicleRule>()
        .AddFunction<PickVehicle>()
        .AddScoped<IEventHandler, DeliveryHandler>();

    public void ContributeUi(IUiRegistry ui)
    {
        ui.AddMenu(new("bagusplugin", "Fleet", "/bagusplugin/fleet", "LocalShipping", "bagusplugin.bagusplugin-vehicles.read"));
        ui.AddWebPart(new("bagusplugin-capacity", "Fleet capacity", typeof(CapacityPart), "bagusplugin.bagusplugin-vehicles.read", "Total capacity of the active vehicles"));
    }
}
