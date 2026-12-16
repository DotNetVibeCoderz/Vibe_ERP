using BagusErp.Composition;
using BagusErp.Kernel.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace BagusErp.Data.Sqlite;

public static class SqliteSetup
{
    public static void Configure(DbContextOptionsBuilder options, string connectionString) =>
        options.UseSqlite(connectionString, o => o.MigrationsAssembly(typeof(SqliteSetup).Assembly.FullName).UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery));
}

/// <summary>Used by "dotnet ef migrations add".</summary>
public sealed class DesignTimeFactory : IDesignTimeDbContextFactory<ErpDbContext>
{
    public ErpDbContext CreateDbContext(string[] args) => ErpModules.DesignTimeContext(o => SqliteSetup.Configure(o, "Data Source=design.db"));
}
