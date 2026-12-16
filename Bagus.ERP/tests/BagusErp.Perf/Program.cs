using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json.Nodes;
using BagusErp.Client;

// Order > delivery > invoice > journal over HTTP, with several users at once, then common reads.
// Usage: dotnet run -c Release --project tests/BagusErp.Perf -- <url> [users] [orders per user]     (against a demo database)
var url = new Uri(args.ElementAtOrDefault(0) ?? "http://localhost:5080");
var users = int.Parse(args.ElementAtOrDefault(1) ?? "8");
var each = int.Parse(args.ElementAtOrDefault(2) ?? "25");
using var erp = new BagusClient(new() { BaseUrl = url, UserName = "admin", Password = "Demo12345!" }, new HttpClient(new SocketsHttpHandler { MaxConnectionsPerServer = 64 }));
var times = new ConcurrentDictionary<string, ConcurrentBag<double>>();

async Task<T> Time<T>(string name, Func<Task<T>> work)
{
    var start = Stopwatch.GetTimestamp();
    var r = await work();
    times.GetOrAdd(name, _ => []).Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
    return r;
}

var customer = (await erp.CreateAsync("partners", new { code = "PERF-" + Guid.NewGuid().ToString("N")[..8], name = "Perf", isCustomer = true }))["id"]!.ToString();
var vendor = (await erp.ListAsync("partners", new() { Take = 1, Filters = new Dictionary<string, string> { ["isVendor"] = "true" } })).Items[0]["id"]!.ToString();
var warehouse = (await erp.ListAsync("warehouses", new() { Take = 1 })).Items[0]["id"]!.ToString();
var item = (await erp.CreateAsync("items", new { code = "PERF-" + Guid.NewGuid().ToString("N")[..8], name = "Perf", salesPrice = 1000, purchasePrice = 600, taxCode = "PPN" }))["id"]!.ToString();

async Task<JsonObject> Post(string type, JsonObject d, bool time = true)
{
    var id = d["id"]!.ToString();
    d = await erp.ActAsync(type, id, "submit");
    if (d["status"]!.ToString() == "Submitted") d = await erp.ActAsync(type, id, "approve");
    return d["status"]!.ToString() == "Posted" ? d : time ? await Time($"post {type}", () => erp.ActAsync(type, id, "post")) : await erp.ActAsync(type, id, "post");
}

await Post("goods-receipts", await erp.CreateAsync("goods-receipts", new { partnerId = vendor, warehouseId = warehouse, lines = new[] { new { itemId = item, qty = (users * each + 1) * 2, unitPrice = 600 } } }), false);
async Task Flow()
{
    var order = await Time("create order", () => erp.CreateAsync("sales-orders", new { partnerId = customer, warehouseId = warehouse, lines = new[] { new { itemId = item, qty = 2 } } }));
    await Post("sales-orders", order);
    var delivery = await Time("convert to delivery", () => erp.ConvertAsync("sales-orders", order["id"]!.ToString(), "deliveries"));
    await Post("deliveries", delivery);
    await Post("sales-invoices", await erp.ConvertAsync("deliveries", delivery["id"]!.ToString(), "sales-invoices"));
}

await Flow();
times.Clear();
var clock = Stopwatch.StartNew();
await Task.WhenAll(Enumerable.Range(0, users).Select(async _ => { for (var i = 0; i < each; i++) await Flow(); }));
var seconds = clock.Elapsed.TotalSeconds;
var today = DateOnly.FromDateTime(DateTime.UtcNow);
var latest = (await erp.ListAsync("sales-orders", new() { Take = 1 })).Items[0]["id"]!.ToString();
for (var i = 0; i < 30; i++)
{
    await Time("list 50 orders", () => erp.ListAsync("sales-orders"));
    await Time("read one order", () => erp.GetAsync("sales-orders", latest));
    await Time("balance sheet", () => erp.ReportAsync("balance-sheet", new(today.Year, 1, 1), today));
    await Time("executive dashboard", () => erp.DashboardAsync("executive", new(today.Year, 1, 1), today));
}
Console.WriteLine($"{users} users x {each} full flows in {seconds:N1} s = {users * each / seconds:N1} flows/s ({users * each * 3 / seconds:N0} posted documents/s)\n");
Console.WriteLine($"{"step",-24}{"count",7}{"p50 ms",10}{"p95 ms",10}{"max ms",10}");
foreach (var (name, t) in times)
{
    var s = t.Order().ToArray();
    Console.WriteLine($"{name,-24}{s.Length,7}{s[s.Length / 2],10:N1}{s[(int)(s.Length * .95)],10:N1}{s[^1],10:N1}");
}
