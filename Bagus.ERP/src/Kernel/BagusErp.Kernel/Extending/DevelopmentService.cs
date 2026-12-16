using System.Reflection;
using BagusErp.Abstractions;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Metadata;
using BagusErp.Kernel.Platform;
using BagusErp.Kernel.Reporting;
using BagusErp.Kernel.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;

namespace BagusErp.Kernel.Extending;

public sealed record SiteModule(string Id, string Name, string Version, bool Plugin);
public sealed record SiteHealth(int Pending, int DeadLetters, double OldestPendingSeconds, int FailedWorkflows);
public sealed record SiteInfo(string Product, string Version, string Company, string Environment, string Database, bool Cache, DateTime Now, int Users, int RecordTypes, SiteModule[] Modules, SiteHealth Health);
public sealed record ExtensionItem(string Kind, string Key, string Title, string? Detail = null, string? Href = null);
public sealed record EventRow(Guid Id, string Type, string Payload, DateTime OccurredAt, OutboxStatus Status, int Attempts, string? Error, int Depth);

/// <summary>What a developer needs to see of a running site. Used by the developer page and the editor extensions.</summary>
public sealed class DevelopmentService(ErpDbContext db, ErpContext ctx, ModuleCatalog modules, TypeRegistry types, UiRegistry ui, FunctionService functions, IEnumerable<IReportProvider> reports, IEnumerable<IDashboardProvider> dashboards, DynamicEntityService dynamic, ErpCache cache, IServiceProvider services)
{
    public const string Read = "platform.development.read", Update = "platform.development.update";
    public static string ProductVersion { get; } = typeof(DevelopmentService).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "";

    private IQueryable<OutboxMessage> Outbox => db.Set<OutboxMessage>().AsNoTracking().Where(m => m.CompanyId == ctx.CompanyId);

    public async Task<SiteInfo> SiteAsync(CancellationToken ct = default)
    {
        ctx.Require(Read);
        var pending = await Outbox.Where(m => m.Status == OutboxStatus.Pending).OrderBy(m => m.OccurredAt).Select(m => m.OccurredAt).ToListAsync(ct);
        var since = DateTime.UtcNow.AddDays(-1);
        var health = new SiteHealth(pending.Count, await Outbox.CountAsync(m => m.Status == OutboxStatus.DeadLetter, ct), pending.Count == 0 ? 0 : Math.Round((DateTime.UtcNow - pending[0]).TotalSeconds),
            await db.Set<WorkflowRun>().CountAsync(r => r.CompanyId == ctx.CompanyId && r.Status == WorkflowRunStatus.Failed && r.At > since, ct));
        return new("Bagus ERP", ProductVersion, await db.Set<Company>().Where(c => c.Id == ctx.CompanyId).Select(c => c.Name).FirstOrDefaultAsync(ct) ?? "",
            services.GetService<IHostEnvironment>()?.EnvironmentName ?? "", db.Database.ProviderName?.Split('.')[^1] ?? "", cache.Enabled, DateTime.UtcNow, await db.Set<User>().CountAsync(u => u.Active, ct), types.All.Count(),
            [.. modules.Modules.Select(m => new SiteModule(m.Manifest.Id, m.Manifest.Name, m.Manifest.Version, modules.IsPlugin(m)))], health);
    }

    /// <summary>Everything that can be extended or called, limited to what the caller may use.</summary>
    public async Task<List<ExtensionItem>> ExtensionsAsync(CancellationToken ct = default)
    {
        ctx.Require(Read);
        var all = new List<ExtensionItem>();
        all.AddRange(functions.Available.Select(f => new ExtensionItem("function", f.Key, f.Title, f.Description)));
        if (ctx.Can("platform.workflows.read")) all.AddRange((await db.Set<WorkflowDefinition>().AsNoTracking().OrderBy(w => w.Name).ToListAsync(ct)).Select(w => new ExtensionItem("workflow", w.Id.ToString(), w.Name, w.Trigger == WorkflowTrigger.Event ? w.EventPattern : w.Trigger.ToString(), "/workflows/" + w.Id)));
        all.AddRange(reports.Where(r => ctx.Can(r.Permission)).Select(r => new ExtensionItem("report", r.Key, r.Title, null, "/reports/" + r.Key)));
        all.AddRange(dashboards.Where(d => ctx.Can(d.Permission)).Select(d => new ExtensionItem("dashboard", d.Key, d.Title, null, "/dashboards/" + d.Key)));
        all.AddRange(ui.Menu.Where(m => m.Permission is null || ctx.Can(m.Permission)).Select(m => new ExtensionItem("page", m.Href, m.Title, m.Module, m.Href)));
        all.AddRange(ui.Parts(ctx).Select(p => new ExtensionItem("webpart", p.Key, p.Title, p.Description)));
        all.AddRange(ui.Slots.Where(s => s.Permission is null || ctx.Can(s.Permission)).Select(s => new ExtensionItem("slot", s.Slot, s.Title, s.Component.FullName)));
        all.AddRange((await dynamic.DefinitionsAsync(ct)).Where(d => ctx.Can($"custom.{d.Key}.read")).Select(d => new ExtensionItem("custom-entity", d.Key, d.Title, null, "/custom/" + d.Key)));
        all.AddRange((await db.Set<CustomField>().AsNoTracking().ToListAsync(ct)).Select(f => (f.TypeKey, Field: System.Text.Json.JsonSerializer.Deserialize<DynamicField>(f.Definition, RecordBinder.Json)!)).Select(f => new ExtensionItem("custom-field", f.TypeKey + "." + f.Field.Name, f.Field.Label, f.Field.Kind.ToString())));
        return all;
    }

    /// <summary>Event names this installation publishes itself. Plugins may publish more.</summary>
    public IEnumerable<string> EventNames() => types.All.Where(t => ctx.Can(t.Permission("read"))).SelectMany(t =>
        (t.IsDocument ? new[] { "submitted", "approved", "rejected", "posted", "cancelled" } : ["created", "updated", "deactivated"]).Select(v => $"{t.Key}.{v}"));

    public async Task<List<EventRow>> EventsAsync(OutboxStatus? status, string? type, int take = 50, CancellationToken ct = default)
    {
        ctx.Require(Read);
        var q = Outbox;
        if (status is { } s) q = q.Where(m => m.Status == s);
        if (!string.IsNullOrWhiteSpace(type)) { var t = type.TrimEnd('*'); q = q.Where(m => m.Type.StartsWith(t)); }
        return await q.OrderByDescending(m => m.Id).Take(Math.Clamp(take, 1, 200)).Select(m => new EventRow(m.Id, m.Type, m.Payload, m.OccurredAt, m.Status, m.Attempts, m.Error, m.Depth)).ToListAsync(ct);
    }

    /// <summary>Delivers a failed event again. Handlers that already ran for it run again and must be idempotent.</summary>
    public async Task RetryAsync(Guid id, CancellationToken ct = default)
    {
        ctx.Require(Update);
        if (await db.Set<OutboxMessage>().Where(m => m.Id == id && m.CompanyId == ctx.CompanyId && m.Status == OutboxStatus.DeadLetter)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.Status, OutboxStatus.Pending).SetProperty(m => m.Attempts, 0).SetProperty(m => m.AvailableAt, DateTime.UtcNow), ct) == 0)
            throw new NotFoundException("There is no failed event with this id.");
    }
}
