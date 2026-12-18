using System.Data;
using System.Data.Common;
using BagusErp.Composition;
using BagusErp.Kernel.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace BagusErp.Data.MySql;

/// <summary>
/// MySQL 8.0+ and MariaDB 10.11+ through the MIT-licensed EF Core 10 provider of Microting (the continuation of Pomelo). The same
/// migrations serve both: their SQL is written for the server found at run time.
/// </summary>
public static class MySqlSetup
{
    /// <param name="serverVersion">Such as "8.4.0-mysql" or "11.4.0-mariadb"; empty asks the server once, when the first context is made.</param>
    public static void Configure(DbContextOptionsBuilder options, string connectionString, string? serverVersion = null)
    {
        var version = serverVersion is { Length: > 0 } v ? ServerVersion.Parse(v) : Detect(connectionString);
        options.UseMySql(connectionString, version, o => o.MigrationsAssembly(typeof(MySqlSetup).Assembly.FullName).UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery).EnablePrimitiveCollectionsSupport())
            .ReplaceService<IModelCustomizer, MySqlModelCustomizer>()
            .AddInterceptors(ReadCommitted.Instance);
    }

    private static readonly Dictionary<string, ServerVersion> Detected = [];

    private static ServerVersion Detect(string connectionString)
    {
        lock (Detected)
        {
            if (Detected.TryGetValue(connectionString, out var known)) return known;
            return Detected[connectionString] = ServerVersion.AutoDetect(connectionString);
        }
    }
}

/// <summary>
/// InnoDB starts transactions in REPEATABLE READ: after a row is locked, plain reads still see the snapshot of the first read, so two
/// postings could both see the stock before the other took it. PostgreSQL and SQL Server read committed data; this makes MySQL and
/// MariaDB do the same for every transaction that does not ask for another level.
/// </summary>
public sealed class ReadCommitted : DbTransactionInterceptor
{
    public static readonly ReadCommitted Instance = new();

    public override InterceptionResult<DbTransaction> TransactionStarting(DbConnection connection, TransactionStartingEventData eventData, InterceptionResult<DbTransaction> result) =>
        eventData.IsolationLevel == IsolationLevel.Unspecified ? InterceptionResult<DbTransaction>.SuppressWithResult(connection.BeginTransaction(IsolationLevel.ReadCommitted)) : result;

    public override async ValueTask<InterceptionResult<DbTransaction>> TransactionStartingAsync(DbConnection connection, TransactionStartingEventData eventData, InterceptionResult<DbTransaction> result, CancellationToken ct = default) =>
        eventData.IsolationLevel == IsolationLevel.Unspecified ? InterceptionResult<DbTransaction>.SuppressWithResult(await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct)) : result;
}

/// <summary>Tables in utf8mb4, so names and notes in any script fit, emoji included.</summary>
public sealed class MySqlModelCustomizer(ModelCustomizerDependencies dependencies) : RelationalModelCustomizer(dependencies)
{
    public override void Customize(ModelBuilder modelBuilder, DbContext context)
    {
        base.Customize(modelBuilder, context);
        modelBuilder.HasCharSet("utf8mb4");
    }
}

/// <summary>Used by "dotnet ef migrations add".</summary>
public sealed class DesignTimeFactory : IDesignTimeDbContextFactory<ErpDbContext>
{
    public ErpDbContext CreateDbContext(string[] args) => ErpModules.DesignTimeContext(o => MySqlSetup.Configure(o, "Server=localhost;Database=design", "8.4.0-mysql"));
}
