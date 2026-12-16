using BagusErp.Composition;
using BagusErp.Kernel.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace BagusErp.Data.SqlServer;

public static class SqlServerSetup
{
    public static void Configure(DbContextOptionsBuilder options, string connectionString) =>
        options.UseSqlServer(connectionString, o => o.MigrationsAssembly(typeof(SqlServerSetup).Assembly.FullName).UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery));
}

/// <summary>Used by "dotnet ef migrations add".</summary>
public sealed class DesignTimeFactory : IDesignTimeDbContextFactory<ErpDbContext>
{
    public ErpDbContext CreateDbContext(string[] args) => ErpModules.DesignTimeContext(o => SqlServerSetup.Configure(o, "Server=localhost;Database=design"));
}
