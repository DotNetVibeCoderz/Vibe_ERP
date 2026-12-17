using System.ComponentModel.DataAnnotations;
using BagusErp.Abstractions;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace BagusErp.Kernel.Plugins;

/// <summary>
/// A step a plugin needs once, when it is installed or updated: moving data, filling a new column, renaming. Steps run at start, after
/// the tables are brought up to the model, in the order of their ids, each in its own transaction, and never twice.
/// Register with <c>services.AddPluginMigration&lt;T&gt;()</c>.
/// </summary>
public interface IPluginMigration
{
    /// <summary>Unique and ordered, such as "loyalty-0002-fill-tiers". Never change it once released.</summary>
    string Id { get; }
    Task UpAsync(PluginMigrationContext context, CancellationToken ct);
}

/// <param name="Provider">Sqlite, PostgreSql or SqlServer, for steps that need different SQL.</param>
/// <param name="Services">A system scope: the database context and the services of the modules.</param>
public sealed record PluginMigrationContext(string Provider, ErpDbContext Db, IServiceProvider Services);

/// <summary>A plugin step that has run.</summary>
public sealed class PluginMigrationRecord : Entity
{
    [MaxLength(200)] public string MigrationId { get; set; } = "";
    public DateTime AppliedAt { get; set; }
}

public static class PluginMigrations
{
    public static IServiceCollection AddPluginMigration<T>(this IServiceCollection services) where T : class, IPluginMigration => services.AddTransient<IPluginMigration, T>();

    public static string Provider(ErpDbContext db) => db.Database.ProviderName switch
    {
        { } p when p.Contains("Sqlite") => "Sqlite",
        { } p when p.Contains("Npgsql") => "PostgreSql",
        { } p when p.Contains("SqlServer") => "SqlServer",
        var p => p ?? ""
    };

    /// <summary>Runs the steps that have not run yet. A failing step stops the start, so a half-updated plugin never serves requests.</summary>
    public static async Task<int> RunAsync(ErpScopeFactory scopes, ILogger log, CancellationToken ct = default)
    {
        await using var scope = scopes.CreateSystem();
        var steps = scope.ServiceProvider.GetServices<IPluginMigration>().OrderBy(m => m.Id, StringComparer.Ordinal).ToList();
        if (steps.Count == 0) return 0;
        var dupe = steps.GroupBy(m => m.Id).FirstOrDefault(g => g.Count() > 1);
        if (dupe is not null) throw new InvalidOperationException($"Two plugin migrations have the id '{dupe.Key}'.");
        var db = scope.ServiceProvider.GetRequiredService<ErpDbContext>();
        var done = (await db.Set<PluginMigrationRecord>().Select(r => r.MigrationId).ToListAsync(ct)).ToHashSet();
        var ran = 0;
        foreach (var step in steps.Where(s => !done.Contains(s.Id)))
        {
            await using var stepScope = scopes.CreateSystem();
            var stepDb = stepScope.ServiceProvider.GetRequiredService<ErpDbContext>();
            await using var tx = await stepDb.Database.BeginTransactionAsync(ct);
            try
            {
                await step.UpAsync(new PluginMigrationContext(Provider(stepDb), stepDb, stepScope.ServiceProvider), ct);
                stepDb.Add(new PluginMigrationRecord { MigrationId = step.Id, AppliedAt = DateTime.UtcNow });
                await stepDb.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
                log.LogInformation("Plugin migration {Id} applied", step.Id);
                ran++;
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                throw new InvalidOperationException($"Plugin migration '{step.Id}' failed; nothing of it was kept. {e.Message}", e);
            }
        }
        return ran;
    }
}
