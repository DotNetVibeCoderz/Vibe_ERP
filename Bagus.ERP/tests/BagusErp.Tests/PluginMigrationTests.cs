using BagusErp.Kernel.Data;
using BagusErp.Kernel.Plugins;
using BagusErp.Kernel.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;

namespace BagusErp.Tests;

public sealed class PluginMigrationFixture : ErpFixture
{
    public sealed class FillRules : IPluginMigration
    {
        public string Id => "loyalty-0001-standard-rule";
        public async Task UpAsync(PluginMigrationContext c, CancellationToken ct)
        {
            foreach (var tenant in await c.Db.Set<BagusErp.Kernel.Platform.Tenant>().Select(t => t.Id).ToListAsync(ct))
                c.Db.Add(new BagusErp.Kernel.Platform.Parameter { TenantId = tenant, Key = "loyalty.migrated", Value = c.Provider });
        }
    }
    protected override Dictionary<string, string?> Settings => new() { ["Plugins:Path"] = PluginFixture.Folder, ["Plugins:Trusted:0"] = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(Path.Combine(PluginFixture.Folder, "BagusErp.Plugin.Loyalty", "BagusErp.Plugin.Loyalty.dll")))) };
    protected override void Configure(IServiceCollection services) => services.AddPluginMigration<FillRules>();
}

/// <summary>Updating a plugin: new columns appear and its steps run once.</summary>
public class PluginMigrationTests(PluginMigrationFixture erp) : IClassFixture<PluginMigrationFixture>
{
    [Fact]
    public async Task A_plugin_step_runs_once()
    {
        var value = await erp.As(erp.Admin, sp => sp.GetRequiredService<ErpDbContext>().Set<BagusErp.Kernel.Platform.Parameter>().Where(p => p.Key == "loyalty.migrated").Select(p => p.Value).SingleAsync());
        Assert.Equal(PluginMigrations.Provider(erp.Services.GetRequiredService<ErpScopeFactory>().CreateSystem().ServiceProvider.GetRequiredService<ErpDbContext>()), value);
        Assert.Equal(0, await PluginMigrations.RunAsync(erp.Services.GetRequiredService<ErpScopeFactory>(), NullLogger.Instance));
    }

    [Fact]
    public async Task A_column_added_in_a_new_version_of_a_plugin_is_created()
    {
        await using var scope = erp.Services.GetRequiredService<ErpScopeFactory>().CreateSystem();
        var db = scope.ServiceProvider.GetRequiredService<ErpDbContext>();
        var entity = db.Model.GetEntityTypes().Single(t => t.ClrType.Name == "LoyaltyRule");
        var sql = db.GetService<Microsoft.EntityFrameworkCore.Storage.ISqlGenerationHelper>();
        string table = entity.GetTableName()!, column = entity.FindProperty("PointsPerTenThousand")!.GetColumnName();
        // The table as an older version of the plugin made it.
        var drop = "ALTER TABLE " + sql.DelimitIdentifier(table) + " DROP COLUMN " + sql.DelimitIdentifier(column);
        await db.Database.ExecuteSqlRawAsync(drop);
        await PluginLoader.CreateTablesAsync(db);
        await erp.MasterAsync("loyalty-rules", new { code = "NEW", name = "Baru", pointsPerTenThousand = 3 });
        Assert.Equal(3m, (await erp.GetAsync("loyalty-rules", (await erp.Run<BagusErp.Kernel.Documents.EntityService, BagusErp.Kernel.Documents.LookupItem>(async s => (await s.LookupAsync("loyalty-rules", "NEW")).Single())).Id))["pointsPerTenThousand"]!.GetValue<decimal>());
    }
}

public sealed class CatalogFixture : ErpFixture
{
    public static readonly string Root = Path.Combine(Path.GetTempPath(), "bagus_catalog_" + Guid.NewGuid().ToString("N")[..8]);
    public static string Zip => Path.Combine(Root, "loyalty.zip");
    public static string Dll => Path.Combine(PluginFixture.Folder, "BagusErp.Plugin.Loyalty", "BagusErp.Plugin.Loyalty.dll");
    public static string Catalog
    {
        get
        {
            var file = Path.Combine(Root, "plugins.json");
            if (File.Exists(file)) return file;
            Directory.CreateDirectory(Path.Combine(Root, "installed"));
            System.IO.Compression.ZipFile.CreateFromDirectory(Path.Combine(PluginFixture.Folder, "BagusErp.Plugin.Loyalty"), Zip);
            static string Hash(string f) => Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(f)));
            File.WriteAllText(file, System.Text.Json.JsonSerializer.Serialize(new[] { new CatalogEntry("BagusErp.Plugin.Loyalty", "1.0.0", "Points for customers", "Gravicode Studios", "MIT", Zip, Hash(Zip), Hash(Dll)) }, System.Text.Json.JsonSerializerOptions.Web));
            return file;
        }
    }
    protected override Dictionary<string, string?> Settings => new() { ["Plugins:Path"] = Path.Combine(Path.GetDirectoryName(Catalog)!, "installed"), ["Plugins:Catalog"] = Catalog, ["Plugins:AllowUpload"] = "true", ["Plugins:Trusted:0"] = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(Dll))) };
}

/// <summary>Installing from the catalogue.</summary>
public class PluginCatalogTests(CatalogFixture erp) : IClassFixture<CatalogFixture>
{
    [Fact]
    public async Task A_catalogue_plugin_is_staged_only_when_its_download_matches()
    {
        var item = Assert.Single(await erp.Run<PluginCatalog, List<CatalogItem>>(c => c.ListAsync()));
        Assert.Equal((CatalogState.Available, true), (item.State, item.Trusted));

        var original = await File.ReadAllBytesAsync(CatalogFixture.Zip);
        await File.WriteAllBytesAsync(CatalogFixture.Zip, [.. original, 0]);
        await Assert.ThrowsAsync<BagusErp.Abstractions.BusinessRuleException>(() => erp.Run<PluginCatalog, PluginInfo>(c => c.InstallAsync("BagusErp.Plugin.Loyalty")));
        await File.WriteAllBytesAsync(CatalogFixture.Zip, original);

        var staged = await erp.Run<PluginCatalog, PluginInfo>(c => c.InstallAsync("BagusErp.Plugin.Loyalty"));
        Assert.True(staged.Staged);
        Assert.Equal(CatalogState.Staged, Assert.Single(await erp.Run<PluginCatalog, List<CatalogItem>>(c => c.ListAsync())).State);
        await Assert.ThrowsAsync<BagusErp.Abstractions.NotFoundException>(() => erp.Run<PluginCatalog, PluginInfo>(c => c.InstallAsync("Nothing")));
    }
}
