using System.Text.Json;
using System.Text.Json.Nodes;
using BagusErp.Abstractions;
using BagusErp.Caching;
using BagusErp.Composition;
using BagusErp.Data.MySql;
using BagusErp.Data.PostgreSql;
using BagusErp.Data.Sqlite;
using BagusErp.Data.SqlServer;
using BagusErp.Email.Smtp;
using BagusErp.Finance.Domain;
using BagusErp.Kernel;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Documents;
using BagusErp.Kernel.Metadata;
using BagusErp.Kernel.Platform;
using BagusErp.Kernel.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace BagusErp.Tests;

/// <summary>
/// A migrated database with reference data and a few masters. SQLite by default. Set BAGUS_TEST_DB to "PostgreSql", "SqlServer" or "MySql" (MariaDB too) and
/// BAGUS_TEST_CONNECTION to a connection string containing {db} to run the same tests elsewhere.
/// </summary>
public class ErpFixture : IAsyncLifetime
{
    public static readonly DateOnly Today = ErpClock.DefaultToday;
    private readonly string _name = "bagus_test_" + Guid.NewGuid().ToString("N")[..12];
    public ServiceProvider Services { get; private set; } = null!;
    public ErpContext Admin { get; private set; } = null!;
    public Guid Customer, Vendor, Warehouse, Item, FifoItem, Service;
    public static bool IsSqlite => (Environment.GetEnvironmentVariable("BAGUS_TEST_DB") ?? "Sqlite") == "Sqlite";

    protected virtual Dictionary<string, string?> Settings => [];
    protected virtual void Configure(IServiceCollection services) { }

    public static void UseDatabase(DbContextOptionsBuilder o, string name)
    {
        var template = Environment.GetEnvironmentVariable("BAGUS_TEST_CONNECTION") ?? "";
        switch (Environment.GetEnvironmentVariable("BAGUS_TEST_DB"))
        {
            case "PostgreSql": PostgreSqlSetup.Configure(o, template.Replace("{db}", name)); break;
            case "SqlServer": SqlServerSetup.Configure(o, template.Replace("{db}", name)); break;
            case "MySql": MySqlSetup.Configure(o, template.Replace("{db}", name), Environment.GetEnvironmentVariable("BAGUS_TEST_SERVER_VERSION")); break;
            default: SqliteSetup.Configure(o, $"Data Source={Path.Combine(Path.GetTempPath(), name)}.db"); break;
        }
    }

    public async ValueTask InitializeAsync()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>(Settings) { ["Setup:AdminPassword"] = "Test12345!", ["Storage:Path"] = Path.Combine(Path.GetTempPath(), _name) }).Build();
        var services = new ServiceCollection().AddSingleton<IConfiguration>(config).AddLogging(b => b.SetMinimumLevel(LogLevel.Warning));
        services.AddErpCaching(config).AddErpKernel(config, ErpModules.Discover(config, true), o => UseDatabase(o, _name)).AddSingleton<Bootstrapper>();
        if (config["Email:Host"] is not null) services.AddSmtpEmail(config);
        Configure(services);
        Services = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        await Services.GetRequiredService<Bootstrapper>().RunAsync();
        await using (var scope = Services.GetRequiredService<ErpScopeFactory>().CreateSystem())
        {
            var db = scope.ServiceProvider.GetRequiredService<ErpDbContext>();
            var user = await db.Set<User>().IgnoreQueryFilters().FirstAsync();
            Admin = new ErpContext { TenantId = user.TenantId, CompanyId = user.DefaultCompanyId, UserId = user.Id, UserName = "admin", DisplayName = "Administrator", Permissions = ["*"], RoleIds = user.RoleIds, ApprovalLimit = null };
        }
        if (Settings.ContainsKey("Demo:Enabled")) return;
        Customer = await MasterAsync("partners", new { code = "C1", name = "Pelanggan Satu", isCustomer = true });
        Vendor = await MasterAsync("partners", new { code = "V1", name = "Pemasok Satu", isCustomer = false, isVendor = true });
        Warehouse = await MasterAsync("warehouses", new { code = "W1", name = "Gudang" });
        Item = await MasterAsync("items", new { code = "AVG", name = "Barang rata-rata", salesPrice = 100_000, purchasePrice = 60_000, taxCode = "PPN" });
        FifoItem = await MasterAsync("items", new { code = "FIFO", name = "Barang FIFO", salesPrice = 100_000, purchasePrice = 60_000, taxCode = "PPN", costing = "Fifo" });
        Service = await MasterAsync("items", new { code = "SRV", name = "Jasa", type = "Service", salesPrice = 500_000, taxCode = "PPN" });
    }

    public virtual async ValueTask DisposeAsync()
    {
        await using (var scope = Services.GetRequiredService<ErpScopeFactory>().CreateSystem())
        {
            var db = scope.ServiceProvider.GetRequiredService<ErpDbContext>();
            if (IsSqlite) Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            await db.Database.EnsureDeletedAsync();
        }
        await Services.DisposeAsync();
        GC.SuppressFinalize(this);
    }

    /// <summary>Runs one operation in its own scope, as a request would.</summary>
    public async Task<T> As<T>(ErpContext who, Func<IServiceProvider, Task<T>> work)
    {
        await using var scope = Services.GetRequiredService<ErpScopeFactory>().Create(who);
        return await work(scope.ServiceProvider);
    }

    public Task<T> Run<TService, T>(Func<TService, Task<T>> work) where TService : notnull => As(Admin, sp => work(sp.GetRequiredService<TService>()));
    public Task Run<TService>(Func<TService, Task> work) where TService : notnull => As(Admin, async sp => { await work(sp.GetRequiredService<TService>()); return true; });

    public ErpContext User(string name, decimal? limit, Guid[] roles, params string[] permissions) =>
        new() { TenantId = Admin.TenantId, CompanyId = Admin.CompanyId, UserId = Guid.CreateVersion7(), UserName = name, DisplayName = name, Permissions = permissions, RoleIds = roles, ApprovalLimit = limit };

    public static JsonObject Json(object o) => JsonSerializer.SerializeToNode(o, RecordBinder.Json)!.AsObject();
    public async Task<Guid> MasterAsync(string key, object data) => (Guid)(await Run<EntityService, JsonObject>(s => s.SaveAsync(key, null, Json(data))))["id"]!;
    public async Task<Guid> DraftAsync(string key, object data) => (Guid)(await Run<DocumentService, JsonObject>(s => s.CreateAsync(key, Json(data))))["id"]!;
    public Task<JsonObject> ActAsync(string key, Guid id, DocumentAction action, string? reason = null) => Run<DocumentService, JsonObject>(s => s.TransitionAsync(key, id, action, reason));
    public Task<JsonObject> GetAsync(string key, Guid id) => Run<EntityService, JsonObject>(s => s.GetAsync(key, id));

    public async Task<Guid> PostAsync(string key, Guid id)
    {
        var r = await ActAsync(key, id, DocumentAction.Submit);
        if ((string)r["status"]! == "Submitted")
        {
            // Approve as the system: the creator may not approve.
            var system = new ErpContext();
            system.CopyFrom(Admin);
            system.IsSystem = true;
            await As(system, sp => sp.GetRequiredService<DocumentService>().TransitionAsync(key, id, DocumentAction.Approve));
        }
        await ActAsync(key, id, DocumentAction.Post);
        return id;
    }

    public async Task<Guid> ConvertAsync(string from, Guid id, string to) => (Guid)(await Run<DocumentService, JsonObject>(s => s.ConvertAsync(from, id, to)))["id"]!;

    public Task<Guid> BuyAsync(Guid item, decimal qty, decimal price) => Task.Run(async () =>
    {
        var po = await PostAsync("purchase-orders", await DraftAsync("purchase-orders", new { partnerId = Vendor, warehouseId = Warehouse, date = Today, lines = new[] { new { itemId = item, qty, unitPrice = price } } }));
        return await PostAsync("goods-receipts", await ConvertAsync("purchase-orders", po, "goods-receipts"));
    });

    /// <summary>Net balance (debit - credit) of the account with a posting key.</summary>
    public Task<decimal> BalanceAsync(string key) => As(Admin, async sp =>
    {
        var db = sp.GetRequiredService<ErpDbContext>();
        var id = await db.Set<Account>().Where(a => a.SystemKey == key).Select(a => a.Id).FirstAsync();
        return await db.Set<JournalEntry>().Where(j => j.PostedAt != null).SelectMany(j => j.Lines).Where(l => l.AccountId == id).SumAsync(l => l.Debit - l.Credit);
    });

    public Task<decimal> OutOfBalanceAsync() => As(Admin, async sp => (await sp.GetRequiredService<ErpDbContext>().Set<JournalEntry>().AsNoTracking().Where(j => j.PostedAt != null).ToListAsync()).Sum(j => Math.Abs(j.Lines.Sum(l => l.Debit - l.Credit))));
    public Task<(decimal Qty, decimal Value)> StockAsync(Guid item) => As(Admin, async sp => await sp.GetRequiredService<ErpDbContext>().Set<Inventory.Domain.StockBalance>().Where(b => b.ItemId == item).Select(b => new { b.Qty, b.Value }).FirstOrDefaultAsync() is { } b ? (b.Qty, b.Value) : (0m, 0m));
}
