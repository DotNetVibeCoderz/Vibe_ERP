// Bagus ERP under Aspire, for development: PostgreSQL and Redis in containers, the web host and the worker, one dashboard for their
// logs, traces and metrics. Needs Docker or Podman. Run: dotnet run --project src/Host/BagusErp.AppHost
var builder = DistributedApplication.CreateBuilder(args);

var postgres = builder.AddPostgres("postgres").WithDataVolume("bagus-erp-postgres");
var database = postgres.AddDatabase("bagus");
var redis = builder.AddRedis("redis");

var root = Path.GetFullPath(Path.Combine(builder.AppHostDirectory, ".."));
IResourceBuilder<Aspire.Hosting.Dotnet.DotnetProjectResource> Erp(string name, string project) => builder.AddDotnetProject(name, Path.Combine(root, project, project + ".csproj"))
    .WithReference(database, "Default").WaitFor(database)
    .WithReference(redis).WaitFor(redis)
    .WithEnvironment("Database__Provider", "PostgreSql")
    .WithEnvironment("Cache__Provider", "Fusion")
    .WithEnvironment("Cache__Redis", redis.Resource.ConnectionStringExpression)
    .WithEnvironment("Demo__Enabled", builder.Configuration["Demo"] ?? "true");

var web = Erp("web", "BagusErp.Web").WithExternalHttpEndpoints();
// The worker delivers events and runs schedules; it starts after the web host has migrated the database.
Erp("worker", "BagusErp.Worker").WaitFor(web);

builder.Build().Run();
