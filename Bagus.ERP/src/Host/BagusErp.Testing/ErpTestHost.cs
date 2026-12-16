using System.Text.Json;
using System.Text.Json.Nodes;
using BagusErp.Abstractions;
using BagusErp.Composition;
using BagusErp.Data.Sqlite;
using BagusErp.Kernel;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Documents;
using BagusErp.Kernel.Extending;
using BagusErp.Kernel.Messaging;
using BagusErp.Kernel.Metadata;
using BagusErp.Kernel.Platform;
using BagusErp.Kernel.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace BagusErp.Testing;

/// <summary>
/// The whole ERP in memory of the test, with your plugin, reference data and a SQLite file that is deleted afterwards. Nothing listens on
/// a port and no background worker runs: call <see cref="DeliverEventsAsync"/> to deliver events, webhooks and workflows.
/// </summary>
public sealed class ErpTestHost : IAsyncDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "bagus_erp_" + Guid.NewGuid().ToString("N")[..12]);

    private ErpTestHost() { }

    public ServiceProvider Services { get; private set; } = null!;
    /// <summary>A user with every permission in the first company.</summary>
    public ErpContext Admin { get; private set; } = null!;

    public static async Task<ErpTestHost> StartAsync(IReadOnlyList<IErpModule> plugins, IReadOnlyDictionary<string, string?>? settings = null, Action<IServiceCollection>? configure = null)
    {
        var host = new ErpTestHost();
        try { await host.BuildAsync(plugins, settings, configure); }
        catch { await host.DisposeAsync(); throw; }
        return host;
    }

    private async Task BuildAsync(IReadOnlyList<IErpModule> plugins, IReadOnlyDictionary<string, string?>? settings, Action<IServiceCollection>? configure)
    {
        Directory.CreateDirectory(_folder);
        var values = new Dictionary<string, string?> { ["Setup:AdminPassword"] = "Test12345!", ["Storage:Path"] = Path.Combine(_folder, "files"), ["Plugins:Path"] = Path.Combine(_folder, "none") };
        foreach (var (k, v) in settings ?? new Dictionary<string, string?>()) values[k] = v;
        var config = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        var modules = new ModuleCatalog(ErpModules.Sort([.. ErpModules.BuiltIn, .. plugins]), plugins.Select(p => p.Manifest.Id).ToHashSet());
        var services = new ServiceCollection().AddSingleton<IConfiguration>(config).AddLogging(b => b.SetMinimumLevel(LogLevel.Warning));
        services.AddErpKernel(config, modules, o => SqliteSetup.Configure(o, $"Data Source={Path.Combine(_folder, "erp.db")}")).AddSingleton<Bootstrapper>();
        configure?.Invoke(services);
        Services = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        await Services.GetRequiredService<Bootstrapper>().RunAsync();
        await using var scope = Services.GetRequiredService<ErpScopeFactory>().CreateSystem();
        var user = await scope.ServiceProvider.GetRequiredService<ErpDbContext>().Set<User>().IgnoreQueryFilters().FirstAsync();
        Admin = new ErpContext { TenantId = user.TenantId, CompanyId = user.DefaultCompanyId, UserId = user.Id, UserName = user.UserName, DisplayName = user.DisplayName, Permissions = ["*"], RoleIds = user.RoleIds, ApprovalLimit = null };
    }

    /// <summary>Someone with only these permissions, to test that others are refused.</summary>
    public ErpContext User(string name, params string[] permissions) => new() { TenantId = Admin.TenantId, CompanyId = Admin.CompanyId, UserId = SequentialId.Next(), UserName = name, DisplayName = name, Permissions = permissions, ApprovalLimit = 0 };

    /// <summary>Runs one operation in its own scope, as a request would.</summary>
    public async Task<T> AsAsync<T>(ErpContext who, Func<IServiceProvider, Task<T>> work)
    {
        await using var scope = Services.GetRequiredService<ErpScopeFactory>().Create(who);
        return await work(scope.ServiceProvider);
    }

    public Task<T> RunAsync<TService, T>(Func<TService, Task<T>> work) where TService : notnull => AsAsync(Admin, sp => work(sp.GetRequiredService<TService>()));

    private static JsonObject Json(object o) => JsonSerializer.SerializeToNode(o, RecordBinder.Json)!.AsObject();

    /// <summary>Creates master data, or a draft when <paramref name="type"/> is a document type. Returns its id.</summary>
    public async Task<Guid> CreateAsync(string type, object data, ErpContext? who = null) => (Guid)(await AsAsync(who ?? Admin, sp =>
        sp.GetRequiredService<TypeRegistry>().Get(type).IsDocument ? sp.GetRequiredService<DocumentService>().CreateAsync(type, Json(data)) : sp.GetRequiredService<EntityService>().SaveAsync(type, null, Json(data))))["id"]!;

    public Task<JsonObject> GetAsync(string type, Guid id) => RunAsync<EntityService, JsonObject>(s => s.GetAsync(type, id));
    public Task<JsonObject> ActAsync(string type, Guid id, DocumentAction action, string? reason = null) => RunAsync<DocumentService, JsonObject>(s => s.TransitionAsync(type, id, action, reason));
    public async Task<JsonNode?> CallAsync(string function, object input, ErpContext? who = null) => FunctionService.ToJson(await AsAsync(who ?? Admin, sp => sp.GetRequiredService<FunctionService>().InvokeAsync(function, Json(input))));

    /// <summary>Delivers everything in the outbox: event handlers, workflows and the events they cause.</summary>
    public async Task DeliverEventsAsync() { while (await Services.GetRequiredService<OutboxDispatcher>().DispatchAsync() > 0) { } }

    public async ValueTask DisposeAsync()
    {
        if (Services is not null) await Services.DisposeAsync();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, true); } catch (IOException) { /* a file that is still open is left to the temporary folder */ }
    }
}
