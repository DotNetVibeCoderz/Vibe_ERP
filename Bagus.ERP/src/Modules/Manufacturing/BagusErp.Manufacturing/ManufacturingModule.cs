using BagusErp.Abstractions;
using BagusErp.Kernel;
using BagusErp.Kernel.Reporting;
using BagusErp.Manufacturing.Application;
using BagusErp.Manufacturing.Domain;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;

namespace BagusErp.Manufacturing;

public sealed class ManufacturingModule : IErpModule
{
    public ModuleManifest Manifest { get; } = new("manufacturing", "Manufacturing", "1.2.0", "finance", "inventory", "sales", "purchasing") { Icon = "Factory", Order = 50 };

    public void ConfigureServices(IServiceCollection s, IConfiguration config)
    {
        s.AddDocumentHandler<WorkOrder, WorkOrderHandler>().AddDocumentHandler<Inspection, InspectionHandler>().AddRecordRule<Bom, BomRule>().AddScoped<MrpService>().AddScoped<ScheduleService>();
        s.AddRecordRule<Equipment, EquipmentRule>().AddDocumentHandler<MaintenanceOrder, MaintenanceHandler>().AddDocumentHandler<NonConformance, NonConformanceHandler>().AddDocumentHandler<EngineeringChange, EngineeringChangeHandler>().AddScoped<ShopFloorService>().AddSingleton<Kernel.Email.IScheduledJob, MaintenanceJob>();
        s.AddReport<MrpService>("work-center-load", "Work center load", "manufacturing.reports.read", (r, f, t, c) => r.CapacityAsync(f, t, c));
        s.AddDashboard<MrpService>("manufacturing", "Manufacturing", "manufacturing.reports.read", 50, (r, f, t, c) => r.DashboardAsync(f, t, c));
    }

    public void MapEndpoints(IEndpointRouteBuilder r)
    {
        r.MapGet("/production-schedule", (ScheduleService s, CancellationToken ct) => s.PlanAsync(ct)).WithTags("MRP").WithSummary("Open work orders over the real capacity of the work centers");
        r.MapPost("/production-schedule/apply", async (ScheduleService s, CancellationToken ct) => new { Changed = await s.ApplyAsync(ct) }).WithTags("MRP").WithSummary("Write the planned dates to the work orders");
        var g = r.MapGroup("/mrp").WithTags("MRP");
        g.MapGet("/plan", (MrpService s, CancellationToken ct) => s.PlanAsync(ct)).WithSummary("Net requirements across all BOM levels");
        g.MapPost("/apply", async (MrpService s, Guid warehouseId, CancellationToken ct) => { var (w, p) = await s.ApplyAsync(warehouseId, ct); return new { WorkOrders = w, PurchaseLines = p }; }).WithSummary("Create draft work orders and a purchase requisition");
    }

    public void ContributeUi(IUiRegistry ui)
    {
        ui.AddMenu(new("manufacturing", "Material planning (MRP)", "/mrp", "Calculate", "manufacturing.mrp.run", 5));
        ui.AddMenu(new("manufacturing", "Shop floor", "/shop-floor", "Engineering", "manufacturing.job-cards.read", 7));
        ui.AddMenu(new("manufacturing", "Production schedule", "/production-schedule", "CalendarViewWeek", ScheduleService.Read, 6));
    }
}
