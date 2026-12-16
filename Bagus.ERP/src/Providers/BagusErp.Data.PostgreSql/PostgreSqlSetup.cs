using BagusErp.Composition;
using BagusErp.Kernel.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace BagusErp.Data.PostgreSql;

public static class PostgreSqlSetup
{
    public static void Configure(DbContextOptionsBuilder options, string connectionString) =>
        options.UseNpgsql(connectionString, o => o.MigrationsAssembly(typeof(PostgreSqlSetup).Assembly.FullName).UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery));
}

/// <summary>Used by "dotnet ef migrations add".</summary>
public sealed class DesignTimeFactory : IDesignTimeDbContextFactory<ErpDbContext>
{
    public ErpDbContext CreateDbContext(string[] args) => ErpModules.DesignTimeContext(o => PostgreSqlSetup.Configure(o, "Host=localhost;Database=design"));
}
