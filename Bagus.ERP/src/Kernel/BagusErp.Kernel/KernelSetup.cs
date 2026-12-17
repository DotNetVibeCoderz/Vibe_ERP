using System.Reflection;
using BagusErp.Abstractions;
using BagusErp.Kernel.Api;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Documents;
using BagusErp.Kernel.Email;
using BagusErp.Kernel.Extending;
using BagusErp.Kernel.Localization;
using BagusErp.Kernel.Messaging;
using BagusErp.Kernel.Metadata;
using BagusErp.Kernel.Platform;
using BagusErp.Kernel.Reporting;
using BagusErp.Kernel.Security;
using BagusErp.Kernel.Storage;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Localization;

namespace BagusErp.Kernel;

public sealed class UiRegistry : IUiRegistry
{
    private readonly List<MenuItem> _menu = [];
    private readonly List<SlotItem> _slots = [];
    public IReadOnlyList<MenuItem> Menu => _menu;
    public void AddMenu(MenuItem item) => _menu.Add(item);
    public void AddSlot(SlotItem item) => _slots.Add(item);
    private readonly List<WebPart> _parts = [];
    public void AddWebPart(WebPart part) => _parts.Add(_parts.Any(p => p.Key == part.Key) ? throw new InvalidOperationException($"Web part '{part.Key}' is registered twice.") : part);
    public IEnumerable<WebPart> Parts(ErpContext ctx) => _parts.Where(p => p.Permission is null || ctx.Can(p.Permission)).OrderBy(p => p.Title);
    public IReadOnlyList<SlotItem> Slots => _slots;
    public IEnumerable<SlotItem> Slot(string name, ErpContext ctx) => _slots.Where(s => s.Slot == name && (s.Permission is null || ctx.Can(s.Permission))).OrderBy(s => s.Order);
}

public static class KernelSetup
{
    /// <summary>Registers the kernel and modules. Call <paramref name="database"/> to choose the provider.</summary>
    public static IServiceCollection AddErpKernel(this IServiceCollection services, IConfiguration config, ModuleCatalog modules, Action<DbContextOptionsBuilder> database)
    {
        var sources = new List<(Assembly, string)> { (typeof(KernelSetup).Assembly, "platform") };
        sources.AddRange(modules.Modules.Select(m => (m.GetType().Assembly, m.Manifest.Id)));
        services.AddSingleton(modules).AddSingleton(new TypeRegistry(sources));
        services.AddDbContext<ErpDbContext>(o =>
        {
            database(o);
            o.ReplaceService<IModelCacheKeyFactory, ErpModelCacheKeyFactory>();
            // Plugin tables are not in the migrations; PluginLoader.CreateTablesAsync creates them.
            o.ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning));
        });
        services.AddDataProtection();
        services.AddSingleton<ErpCache>();
        services.AddMemoryCache().AddHttpClient("webhooks", c => c.Timeout = TimeSpan.FromSeconds(10));
        services.AddScoped<ErpContext>().AddSingleton<ErpScopeFactory>().AddSingleton<AuthService>().AddSingleton<PasskeyService>().AddSingleton<MfaProtector>().AddScoped<UserService>().AddScoped<MfaService>().AddScoped<AuditService>();
        services.AddScoped<RecordBinder>().AddScoped<EntityService>().AddScoped<DocumentService>().AddScoped<NumberingService>().AddScoped<ParameterService>();
        services.AddScoped<CollaborationService>().AddScoped<DataTransferService>().AddScoped<DynamicEntityService>();
        services.AddScoped<ReportEngine>().AddScoped<DashboardService>().AddScoped<ReportRunner>().AddScoped<Exporter>().AddScoped<PrintService>().AddScoped<ViewService>().AddScoped<SignatureService>().AddSingleton<SignaturePages>().AddScoped<KnowledgeService>();
        services.AddSingleton<LiveFeed>().AddSingleton<OutboxDispatcher>().AddSingleton<ReportScheduler>();
        services.AddScoped<IEventHandler, NotificationEmail>().AddScoped<IEventHandler, ReportEmail>();
        services.AddScoped<FunctionService>().AddScoped<WorkflowService>().AddScoped<DevelopmentService>().AddScoped<Plugins.PluginStore>().AddScoped<Plugins.PluginCatalog>();
        services.AddScoped<IEventHandler, WorkflowTriggers>().AddScoped<IEventHandler, WorkflowRunner>().AddRecordRule<WorkflowDefinition, WorkflowRule>();
        services.AddScoped<WorkflowEngine>().AddScoped<WorkflowChecker>().AddScoped<WorkflowTaskService>().AddSingleton<SecretProtector>().AddSingleton<ConnectionClient>().AddRecordRule<Connection, ConnectionRule>();
        services.AddRecordRule<PaymentTerm, PaymentTermRule>().AddRecordRule<PrintTemplate, PrintTemplateRule>().AddRecordRule<RecurringDocument, RecurringRule>().AddSingleton<IScheduledJob, RecurringJob>();
        services.AddRecordRule<Company, CompanyRule>().AddRecordRule<ReportSchedule, ReportScheduleRule>();
        if (config["Antivirus:Host"] is { Length: > 0 }) services.AddSingleton<IFileScanner, ClamAvScanner>();
        services.AddSingleton<TranslationStore>().AddScoped<Localizer>().AddScoped<IStringLocalizer>(sp => sp.GetRequiredService<Localizer>());
        services.TryAddSingleton<IFileStorage, FileSystemStorage>();
        var ui = new UiRegistry();
        foreach (var m in modules.Modules) { m.ConfigureServices(services, config); m.ContributeUi(ui); }
        services.AddSingleton(ui).AddSingleton<IUiRegistry>(ui);
        return services;
    }

    /// <summary>Background work: outbox, webhooks, audit sealing. Runs in the web host or in a separate worker.</summary>
    public static IServiceCollection AddErpWorkers(this IServiceCollection services) =>
        services.AddHostedService(sp => sp.GetRequiredService<OutboxDispatcher>()).AddHostedService(sp => sp.GetRequiredService<ReportScheduler>()).AddHostedService<HousekeepingService>();

    public static IServiceCollection AddDocumentHandler<TDocument, THandler>(this IServiceCollection services) where TDocument : Document where THandler : DocumentHandler<TDocument> =>
        services.AddKeyedScoped<IDocumentHandler, THandler>(typeof(TDocument));

    /// <summary>Makes a function available over REST, in workflows and, when it is read-only, to the assistant.</summary>
    public static IServiceCollection AddFunction<TFunction>(this IServiceCollection services) where TFunction : class, IErpFunction => services.AddScoped<IErpFunction, TFunction>();

    public static IServiceCollection AddRecordRule<TRecord, TRule>(this IServiceCollection services) where TRecord : AuditableEntity where TRule : class, IRecordRule =>
        services.AddKeyedScoped<IRecordRule, TRule>(typeof(TRecord));

    /// <summary>Registers a conversion that copies a trade document's open quantities.</summary>
    public static IServiceCollection AddConversion<TFrom, TTo>(this IServiceCollection services, string from, string to, string label, Func<TradeLine, decimal> openQty, Action<TFrom, TTo>? adjust = null)
        where TFrom : TradeDocument where TTo : TradeDocument, new() =>
        services.AddSingleton(new DocumentConversion(from, to, label, (_, doc, _) =>
        {
            var target = TradeSupport.Follow<TTo>((TradeDocument)doc, openQty);
            adjust?.Invoke((TFrom)doc, target);
            return Task.FromResult<Document>(target);
        }));
}
