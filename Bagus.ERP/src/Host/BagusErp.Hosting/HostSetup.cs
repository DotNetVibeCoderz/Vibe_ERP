using BagusErp.Abstractions;
using BagusErp.Caching;
using BagusErp.Composition;
using BagusErp.Data.MySql;
using BagusErp.Data.PostgreSql;
using BagusErp.Data.Sqlite;
using BagusErp.Data.SqlServer;
using BagusErp.Email.Smtp;
using BagusErp.Kernel;
using BagusErp.Kernel.Data;
using BagusErp.Storage.AzureBlob;
using BagusErp.Storage.Gcs;
using BagusErp.Storage.S3;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace BagusErp.Hosting;

/// <summary>Registration shared by the web host, the worker and the command line.</summary>
public static class HostSetup
{
    public static ModuleCatalog AddBagusErp(this IServiceCollection services, IConfiguration config, IHostEnvironment env)
    {
        // Runs as a Windows service or a systemd unit when started as one; nothing changes otherwise.
        services.AddWindowsService(o => o.ServiceName = "BagusERP").AddSystemd();
        var modules = ErpModules.Discover(config, requireTrustedPlugins: !env.IsDevelopment());
        services.AddErpCaching(config).AddErpKernel(config, modules, Database(config, env));
        switch (config["Storage:Provider"]?.ToLowerInvariant())
        {
            case null or "" or "file": break;
            case "s3": services.AddS3Storage(config); break;
            case "azure": services.AddAzureBlobStorage(config); break;
            case "gcs" or "google": services.AddGcsStorage(config); break;
            case var other: throw new InvalidOperationException($"Unknown Storage:Provider '{other}'. Use File, S3, Azure or Gcs.");
        }
        if (config["Email:Host"] is { Length: > 0 }) services.AddSmtpEmail(config);
        services.AddSingleton<Bootstrapper>();
        return modules;
    }

    public static Action<DbContextOptionsBuilder> Database(IConfiguration config, IHostEnvironment env)
    {
        var provider = config["Database:Provider"] ?? "Sqlite";
        var connection = config.GetConnectionString("Default");
        if (provider.Equals("Sqlite", StringComparison.OrdinalIgnoreCase))
        {
            if (env.IsProduction() && !config.GetValue("Demo:Enabled", false)) throw new InvalidOperationException("SQLite is for development and demos only. Set Database:Provider to PostgreSql, SqlServer or MySql in production.");
            var file = connection ?? $"Data Source={Path.Combine(env.ContentRootPath, "App_Data", "bagus.db")}";
            Directory.CreateDirectory(Path.Combine(env.ContentRootPath, "App_Data"));
            return o => SqliteSetup.Configure(o, file);
        }
        if (string.IsNullOrWhiteSpace(connection)) throw new InvalidOperationException("Set ConnectionStrings:Default.");
        return provider.ToLowerInvariant() switch
        {
            "postgresql" => o => PostgreSqlSetup.Configure(o, connection),
            "sqlserver" => o => SqlServerSetup.Configure(o, connection),
            // MariaDB uses the same provider; Database:ServerVersion ("8.4.0-mysql", "11.4.0-mariadb") skips asking the server.
            "mysql" or "mariadb" => o => MySqlSetup.Configure(o, connection, config["Database:ServerVersion"]),
            _ => throw new InvalidOperationException($"Unknown Database:Provider '{provider}'. Use PostgreSql, SqlServer, MySql, MariaDb or Sqlite.")
        };
    }
}
