using BagusErp.Client;

// Create an API client under Administration > Users and roles, and give its role only the permissions this job needs.
string Setting(string name) => Environment.GetEnvironmentVariable(name) ?? throw new InvalidOperationException($"Set {name}.");
using var erp = new BagusClient(new BagusOptions { BaseUrl = new Uri(Setting("BAGUS_URL")), ClientId = Setting("BAGUS_CLIENT_ID"), ClientSecret = Setting("BAGUS_CLIENT_SECRET") });

var today = DateOnly.FromDateTime(DateTime.Today);
decimal total = 0;
await foreach (var invoice in erp.AllAsync("sales-invoices", new() { From = today.AddDays(-30), To = today, Filters = new Dictionary<string, string> { ["status"] = "Posted" } }))
{
    total += (decimal)invoice["total"]!;
    Console.WriteLine($"{invoice["docNo"]}  {invoice["date"]}  {invoice["total"],18:N2}");
}
Console.WriteLine($"Total: {total:N2}");
