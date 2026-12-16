using BagusErp.Client;

var builder = Host.CreateApplicationBuilder(args);
string Setting(string name) => builder.Configuration[name] ?? throw new InvalidOperationException($"Set {name}.");
builder.Services.AddSingleton(new BagusClient(new BagusOptions { BaseUrl = new Uri(Setting("BAGUS_URL")), ClientId = Setting("BAGUS_CLIENT_ID"), ClientSecret = Setting("BAGUS_CLIENT_SECRET") }));
builder.Services.AddHostedService<StockWatch>();
builder.Build().Run();

/// <summary>Writes a log line when an item reaches its reorder point. Replace the line with an email or a message.</summary>
internal sealed class StockWatch(BagusClient erp, ILogger<StockWatch> log) : BackgroundService
{
    private readonly HashSet<string> _known = [];

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(5));
        do
        {
            try
            {
                var report = await erp.ReportAsync("reorder", ct: ct);
                var low = report["rows"]!.AsArray().Select(r => $"{r![0]} {r[1]}").ToHashSet();
                foreach (var item in low.Except(_known)) log.LogWarning("Reorder {Item}", item);
                _known.Clear();
                _known.UnionWith(low);
            }
            catch (Exception e) when (e is BagusException or HttpRequestException) { log.LogError(e, "The ERP could not be read; trying again later"); }
        }
        while (await timer.WaitForNextTickAsync(ct));
    }
}
