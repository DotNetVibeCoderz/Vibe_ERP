using System.Text.Json;
using BagusErp.Abstractions;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Documents;
using BagusErp.Kernel.Metadata;
using BagusErp.Kernel.Platform;
using BagusErp.Kernel.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace BagusErp.Plugin.Loyalty;

/// <summary>Master data: list, form, REST, permissions, import and export come from the attributes.</summary>
[ErpType("loyalty-rules", "Point rules", Icon = "Stars")]
public sealed class LoyaltyRule : MasterEntity
{
    [Field("Points per Rp10,000", Order = 1, List = true)] public decimal PointsPerTenThousand { get; set; } = 1;
}

/// <summary>One row per posted invoice. The unique index makes the event handler idempotent.</summary>
public sealed class LoyaltyEntry : TenantEntity
{
    public Guid PartnerId { get; set; }
    public Guid InvoiceId { get; set; }
    public decimal Points { get; set; }
}

/// <summary>Gives points when a sales invoice is posted and takes them back when it is cancelled.</summary>
public sealed class LoyaltyHandler(ErpDbContext db, EntityService records) : IEventHandler
{
    public bool Handles(string eventType) => eventType is "sales-invoices.posted" or "sales-invoices.cancelled";

    public async Task HandleAsync(ErpEvent e, CancellationToken ct)
    {
        var doc = JsonSerializer.Deserialize<DocumentEvent>(e.Payload, RecordBinder.Json)!;
        var entry = await db.Set<LoyaltyEntry>().FirstOrDefaultAsync(x => x.InvoiceId == doc.Id, ct);
        if (e.Type == "sales-invoices.cancelled") { if (entry is null) return; entry.Points = 0; }
        else
        {
            var rule = await db.Set<LoyaltyRule>().AsNoTracking().Where(r => r.Active).OrderBy(r => r.Code).FirstOrDefaultAsync(ct);
            if (entry is not null || rule is null) return;
            // The module boundary is the public record, not the Sales module's classes.
            var invoice = await records.GetAsync("sales-invoices", doc.Id, ct);
            db.Add(new LoyaltyEntry { PartnerId = Guid.Parse(invoice["partnerId"]!.ToString()), InvoiceId = doc.Id, Points = Math.Floor(doc.Amount / 10_000) * rule.PointsPerTenThousand });
        }
        await db.SaveChangesAsync(ct);
    }
}

public sealed class LoyaltyModule : IErpModule
{
    public ModuleManifest Manifest { get; } = new("loyalty", "Loyalty", "1.0.0", "sales") { Icon = "Stars", Order = 110 };

    public void ConfigureServices(IServiceCollection services, IConfiguration config) => services.AddScoped<IEventHandler, LoyaltyHandler>();

    public void ConfigureModel(ModelBuilder model) => model.Entity<LoyaltyEntry>(b => { b.ToTable("loyalty_entries"); b.HasIndex(x => new { x.TenantId, x.InvoiceId }).IsUnique(); b.Property(x => x.Points).HasPrecision(18, 2); });

    public void MapEndpoints(IEndpointRouteBuilder routes) => routes.MapGet("/loyalty/{partnerId:guid}", async (ErpDbContext db, ErpContext ctx, Guid partnerId, CancellationToken ct) =>
    {
        ctx.Require("loyalty.loyalty-rules.read");
        return Results.Ok(new { Points = await PointsAsync(db, partnerId, ct) });
    }).WithTags("Loyalty");

    public void ContributeUi(IUiRegistry ui) => ui.AddSlot(new("record.side", "Loyalty points", typeof(LoyaltyCard), "loyalty.loyalty-rules.read"));

    internal static Task<decimal> PointsAsync(ErpDbContext db, Guid partner, CancellationToken ct = default) => db.Set<LoyaltyEntry>().Where(x => x.PartnerId == partner).SumAsync(x => x.Points, ct);
}
