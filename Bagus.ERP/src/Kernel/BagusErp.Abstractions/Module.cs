using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace BagusErp.Abstractions;

public sealed record ModuleManifest(string Id, string Name, string Version, params string[] DependsOn)
{
    public string Icon { get; init; } = "Extension";
    public int Order { get; init; } = 100;
}

/// <summary>Entry point of a module or plugin. Entities marked with <see cref="ErpTypeAttribute"/> are found automatically.</summary>
public interface IErpModule
{
    ModuleManifest Manifest { get; }
    void ConfigureServices(IServiceCollection services, IConfiguration config) { }
    void ConfigureModel(ModelBuilder model) { }
    void MapEndpoints(IEndpointRouteBuilder routes) { }
    void ContributeUi(IUiRegistry ui) { }
}

/// <summary>Seeds reference data (always) and sample data (demo mode only) for a tenant.</summary>
public interface IDataSeeder
{
    int Order { get; }
    Task SeedReferenceAsync(CancellationToken ct) => Task.CompletedTask;
    Task SeedDemoAsync(CancellationToken ct) => Task.CompletedTask;
}

public sealed record MenuItem(string Module, string Title, string Href, string Icon, string? Permission = null, int Order = 100);

/// <summary>
/// A component rendered in a fixed place. Slots and their parameters: "dashboard" (Key, From, To), "list.top" (Type), "record.top" and
/// "record.side" (Type, Id), "home" (none). Parameters the component does not declare are left out.
/// </summary>
public sealed record SlotItem(string Slot, string Title, Type Component, string? Permission = null, int Order = 100);

/// <summary>A component that people can place on their own dashboards. It may declare the parameters From and To (DateOnly).</summary>
public sealed record WebPart(string Key, string Title, Type Component, string? Permission = null, string Description = "");

public interface IUiRegistry
{
    void AddMenu(MenuItem item);
    void AddSlot(SlotItem item);
    void AddWebPart(WebPart part);
}
