using BagusErp.Abstractions;
using BagusErp.Kernel;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Plugins;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace BagusErp.Composition;

public static class ErpModules
{
    public static IReadOnlyList<IErpModule> BuiltIn =>
    [
        new CoreModule(), new Finance.FinanceModule(), new Inventory.InventoryModule(), new Sales.SalesModule(), new Purchasing.PurchasingModule(), new Manufacturing.ManufacturingModule(),
        new Hr.HrModule(), new Crm.CrmModule(), new Localization.Indonesia.IndonesiaModule(), new Ai.AiModule(), new Iot.IotModule(), new Visual3D.Visual3DModule()
    ];

    /// <summary>Built-in modules minus those in Modules:Disabled, plus plugins, sorted so dependencies come first.</summary>
    public static ModuleCatalog Discover(IConfiguration config, bool requireTrustedPlugins)
    {
        var disabled = config.GetSection("Modules:Disabled").Get<string[]>() ?? [];
        var plugins = PluginLoader.Load(config, requireTrustedPlugins);
        return new ModuleCatalog(Sort([.. BuiltIn.Where(m => !disabled.Contains(m.Manifest.Id)), .. plugins]), plugins.Select(p => p.Manifest.Id).ToHashSet());
    }

    public static IReadOnlyList<IErpModule> Sort(IReadOnlyList<IErpModule> modules)
    {
        var byId = modules.ToDictionary(m => m.Manifest.Id);
        var result = new List<IErpModule>();
        var visiting = new HashSet<string>();
        void Visit(IErpModule m)
        {
            if (result.Contains(m)) return;
            if (!visiting.Add(m.Manifest.Id)) throw new InvalidOperationException($"Module '{m.Manifest.Id}' depends on itself.");
            foreach (var d in m.Manifest.DependsOn) Visit(byId.TryGetValue(d, out var x) ? x : throw new InvalidOperationException($"Module '{m.Manifest.Id}' needs module '{d}', which is not installed."));
            result.Add(m);
        }
        foreach (var m in modules) Visit(m);
        return result;
    }

    /// <summary>Context for "dotnet ef", with built-in modules only.</summary>
    public static ErpDbContext DesignTimeContext(Action<DbContextOptionsBuilder> database)
    {
        var config = new ConfigurationBuilder().Build();
        var services = new ServiceCollection().AddSingleton<IConfiguration>(config).AddLogging();
        services.AddErpKernel(config, new ModuleCatalog(BuiltIn), database);
        return services.BuildServiceProvider().CreateScope().ServiceProvider.GetRequiredService<ErpDbContext>();
    }
}
