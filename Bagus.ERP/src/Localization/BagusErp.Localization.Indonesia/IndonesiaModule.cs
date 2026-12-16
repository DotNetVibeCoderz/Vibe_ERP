using BagusErp.Abstractions;
using BagusErp.Hr.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;

namespace BagusErp.Localization.Indonesia;

public sealed class IndonesiaModule : IErpModule
{
    public ModuleManifest Manifest { get; } = new("indonesia", "Indonesian localization", "0.1.0", "finance", "hr", "sales") { Icon = "Flag", Order = 80 };

    public void ConfigureServices(IServiceCollection s, IConfiguration config) =>
        s.AddScoped<IPayrollCalculator, PayrollCalculator>().AddScoped<EFakturService>().AddScoped<IDataSeeder, IndonesiaSeeder>();

    public void MapEndpoints(IEndpointRouteBuilder r) => r.MapGet("/indonesia/efaktur", async (EFakturService s, DateOnly from, DateOnly to, CancellationToken ct) =>
    {
        var f = await s.ExportAsync(from, to, ct);
        return Results.File(f.Data, f.ContentType, f.FileName);
    }).WithTags("Indonesia").WithSummary("Coretax e-Faktur XML for a period");

    public void ContributeUi(IUiRegistry ui) => ui.AddMenu(new("indonesia", "e-Faktur (Coretax)", "/indonesia/efaktur", "Description", "indonesia.efaktur.export"));
}
