using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;
using BagusErp.Abstractions;
using BagusErp.Kernel.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.Configuration;

namespace BagusErp.Kernel.Plugins;

/// <summary>
/// Loads plugins from {Plugins:Path}/{name}/{name}.dll at startup. The load context isolates dependencies, not security: a plugin
/// has full trust, so outside development its SHA-256 must be listed in Plugins:Trusted.
/// </summary>
public static class PluginLoader
{
    public static IReadOnlyList<IErpModule> Load(IConfiguration config, bool requireTrust)
    {
        var root = Path.GetFullPath(config["Plugins:Path"] ?? "plugins");
        var result = new List<IErpModule>();
        // While debugging, a plugin is loaded straight from its build output, so the debugger finds its symbols and a build is enough.
        var dev = config["Plugins:Dev"] is { Length: > 0 } d && !requireTrust ? Path.GetFullPath(d) : null;
        if (dev is not null)
        {
            if (!File.Exists(dev)) throw new InvalidOperationException($"Plugins:Dev points to {dev}, which does not exist. Build the plugin first.");
            result.AddRange(Modules(new PluginContext(dev).LoadFromAssemblyPath(dev)));
        }
        if (!Directory.Exists(root)) return result;
        PluginStore.ApplyStaged(root);
        var trusted = config.GetSection("Plugins:Trusted").Get<string[]>() ?? [];
        foreach (var dir in Directory.GetDirectories(root).Where(d => Path.GetFileName(d)[0] != '.'))
        {
            var file = Path.Combine(dir, Path.GetFileName(dir) + ".dll");
            if (!File.Exists(file) || dev is not null && Path.GetFileName(file).Equals(Path.GetFileName(dev), StringComparison.OrdinalIgnoreCase)) continue;
            var hash = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(file)));
            if (requireTrust && !trusted.Contains(hash, StringComparer.OrdinalIgnoreCase))
                throw new InvalidOperationException($"Plugin '{Path.GetFileName(dir)}' is not trusted. Review it, then add {hash} to Plugins:Trusted.");
            result.AddRange(Modules(new PluginContext(file).LoadFromAssemblyPath(file)));
        }
        return result;
    }

    private static IEnumerable<IErpModule> Modules(Assembly assembly) => assembly.GetExportedTypes().Where(t => typeof(IErpModule).IsAssignableFrom(t) && !t.IsAbstract).Select(t => (IErpModule)Activator.CreateInstance(t)!);

    private sealed class PluginContext(string path) : AssemblyLoadContext(Path.GetFileNameWithoutExtension(path))
    {
        private readonly AssemblyDependencyResolver _resolver = new(path);

        protected override Assembly? Load(AssemblyName name)
        {
            // Shared assemblies must come from the host, otherwise IErpModule would be a different type.
            try { return Default.LoadFromAssemblyName(name); }
            catch (FileNotFoundException) { return _resolver.ResolveAssemblyToPath(name) is { } p ? LoadFromAssemblyPath(p) : null; }
        }
    }

    /// <summary>Creates tables of plugin entities, which are not part of the host's migrations. Existing tables are never altered.</summary>
    public static async Task CreateTablesAsync(ErpDbContext db, CancellationToken ct = default)
    {
        var snapshot = db.GetService<IMigrationsAssembly>().ModelSnapshot?.Model;
        var known = (snapshot?.GetEntityTypes().Select(t => t.GetTableName()) ?? []).ToHashSet();
        var operations = db.GetService<IMigrationsModelDiffer>().GetDifferences(null, db.GetService<IDesignTimeModel>().Model.GetRelationalModel());
        var missing = new List<MigrationOperation>();
        foreach (var table in operations.OfType<CreateTableOperation>().Where(o => !known.Contains(o.Name)))
        {
            if (await ExistsAsync(db, table.Name, ct)) continue;
            missing.Add(table);
            missing.AddRange(operations.OfType<CreateIndexOperation>().Where(i => i.Table == table.Name));
        }
        if (missing.Count == 0) return;
        foreach (var c in db.GetService<IMigrationsSqlGenerator>().Generate(missing, db.GetService<IDesignTimeModel>().Model)) await db.Database.ExecuteSqlRawAsync(c.CommandText, ct);
    }

    private static async Task<bool> ExistsAsync(ErpDbContext db, string table, CancellationToken ct)
    {
        var q = db.GetService<Microsoft.EntityFrameworkCore.Storage.ISqlGenerationHelper>().DelimitIdentifier(table);
        // Plain ADO.NET: a missing table is expected here and should not be logged as an error.
        await db.Database.OpenConnectionAsync(ct);
        try
        {
            await using var command = db.Database.GetDbConnection().CreateCommand();
            command.CommandText = $"SELECT COUNT(*) FROM {q}";
            await command.ExecuteScalarAsync(ct);
            return true;
        }
        catch (System.Data.Common.DbException) { return false; }
        finally { await db.Database.CloseConnectionAsync(); }
    }
}
