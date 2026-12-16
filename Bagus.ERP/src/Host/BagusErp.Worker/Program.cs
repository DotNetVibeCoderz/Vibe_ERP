using BagusErp.Hosting;
using BagusErp.Kernel;

// Background work on its own, so web nodes can run with Workers:Enabled=false.
var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddBagusErp(builder.Configuration, builder.Environment);
builder.Services.AddErpWorkers();
builder.Build().Run();
