using System.Buffers;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using BagusErp.Abstractions;
using BagusErp.Iot;
using BagusErp.Kernel;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Localization;
using BagusErp.Kernel.Messaging;
using BagusErp.Kernel.Metadata;
using BagusErp.Kernel.Platform;
using BagusErp.Kernel.Reporting;
using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using Grpc.Net.Client;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using MQTTnet;
using MQTTnet.Server;
using WebProgram = BagusErp.Web.Components.App;

namespace BagusErp.Tests;

/// <summary>The real host over HTTP, with SQLite and one administrator.</summary>
public class HostFixture : WebApplicationFactory<WebProgram>, IAsyncLifetime
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "bagus_host_" + Guid.NewGuid().ToString("N")[..10]);
    public const string Password = "Host12345!";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        Directory.CreateDirectory(_root);
        builder.UseEnvironment("Development");
        foreach (var (k, v) in new Dictionary<string, string>
        {
            ["ConnectionStrings:Default"] = $"Data Source={_root}/erp.db", ["Demo:Enabled"] = "false", ["Setup:AdminPassword"] = Password, ["Storage:Path"] = _root + "/files",
            ["DataProtection:Path"] = _root + "/keys", ["RateLimit:LoginPerMinute"] = "40", ["Plugins:Path"] = _root + "/none"
        }.Concat(Extra)) builder.UseSetting(k, v);
    }

    protected virtual Dictionary<string, string> Extra => [];

    public ValueTask InitializeAsync() { _ = Server; return ValueTask.CompletedTask; }

    public async Task<string> TokenAsync()
    {
        var r = await CreateClient().PostAsJsonAsync("/api/token", new { grantType = "password", userName = "admin", password = Password });
        r.EnsureSuccessStatusCode();
        return (await r.Content.ReadFromJsonAsync<JsonObject>())!["accessToken"]!.ToString();
    }

    public async Task<HttpClient> ApiAsync()
    {
        var c = CreateClient();
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await TokenAsync());
        return c;
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(_root, true); } catch (IOException) { }
    }
}

public class HostTests(HostFixture host) : IClassFixture<HostFixture>
{
    private static readonly CancellationToken Timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60)).Token;

    private static async Task<JsonObject> Read(HttpResponseMessage r, HttpStatusCode expected = HttpStatusCode.OK)
    {
        var text = await r.Content.ReadAsStringAsync();
        Assert.True(r.StatusCode == expected, $"{r.StatusCode}: {text}");
        return JsonNode.Parse(text)!.AsObject();
    }

    [Fact]
    public async Task Api_needs_a_valid_token()
    {
        var c = host.CreateClient(new() { AllowAutoRedirect = false });
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.GetAsync("/api/v1/partners")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.PostAsJsonAsync("/api/token", new { grantType = "password", userName = "admin", password = "wrong-password" })).StatusCode);
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "forged");
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.GetAsync("/api/v1/partners")).StatusCode);
    }

    [Fact]
    public async Task Master_data_round_trip_over_http()
    {
        var c = await host.ApiAsync();
        var response = await c.PostAsJsonAsync("/api/v1/partners", new { code = "H-1", name = "Toko Http", isCustomer = true });
        var location = response.Headers.Location;
        var created = await Read(response, HttpStatusCode.Created);
        var id = created["id"]!.ToString();
        var updated = await Read(await c.PutAsJsonAsync($"/api/v1/partners/{id}", new { name = "Toko Http Baru", version = (int)created["version"]! }));
        Assert.Equal("Toko Http Baru", JsonNode.Parse(await c.GetStringAsync(location))!["name"]!.ToString());
        Assert.Equal("Toko Http Baru", updated["name"]!.ToString());
        var stale = await Read(await c.PutAsJsonAsync($"/api/v1/partners/{id}", new { name = "X", version = (int)created["version"]! }), HttpStatusCode.Conflict);
        Assert.NotNull(stale["title"]);
        await Read(await c.PostAsJsonAsync("/api/v1/partners", new { code = "H-2", name = "X", unknownField = 1 }), HttpStatusCode.UnprocessableEntity);
        var csv = await c.GetStringAsync("/api/v1/partners/export?format=csv");
        Assert.Contains("Toko Http Baru", csv);
        using var form = new MultipartFormDataContent { { new StringContent("code,name,isCustomer\nH-9,Dari Berkas,true\n"), "file", "partners.csv" } };
        Assert.Equal(1, (int)(await Read(await c.PostAsync("/api/v1/partners/import", form)))["created"]!);
    }

    [Fact]
    public async Task Idempotency_key_creates_once()
    {
        var c = await host.ApiAsync();
        async Task<HttpResponseMessage> Send(string name)
        {
            var m = new HttpRequestMessage(HttpMethod.Post, "/api/v1/partners") { Content = JsonContent.Create(new { code = "IDEM-1", name }) };
            m.Headers.Add("Idempotency-Key", "same-key");
            return await c.SendAsync(m);
        }
        var first = await Read(await Send("A"), HttpStatusCode.Created);
        var again = await Send("A");
        Assert.Equal(first["id"]!.ToString(), JsonNode.Parse(await again.Content.ReadAsStringAsync())!["id"]!.ToString());
        Assert.False((await Send("B")).IsSuccessStatusCode);
    }

    [Fact]
    public async Task Cookie_calls_from_another_site_are_refused()
    {
        var c = host.CreateClient(new() { AllowAutoRedirect = false });
        var page = await c.GetStringAsync("/login");
        var token = System.Text.RegularExpressions.Regex.Match(page, "name=\"__RequestVerificationToken\" value=\"([^\"]+)\"").Groups[1].Value;
        var login = await c.PostAsync("/account/login", new FormUrlEncodedContent(new Dictionary<string, string> { ["userName"] = "admin", ["password"] = HostFixture.Password, ["__RequestVerificationToken"] = token }));
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
        Assert.DoesNotContain("error", login.Headers.Location!.ToString());
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/api/v1/meta/me")).StatusCode);
        async Task<HttpStatusCode> Post(string site)
        {
            var m = new HttpRequestMessage(HttpMethod.Post, "/api/v1/partners") { Content = JsonContent.Create(new { code = "CSRF-" + site, name = "x" }) };
            m.Headers.Add("Sec-Fetch-Site", site);
            return (await c.SendAsync(m)).StatusCode;
        }
        Assert.Equal(HttpStatusCode.Forbidden, await Post("cross-site"));
        Assert.Equal(HttpStatusCode.Created, await Post("same-origin"));
        var noToken = await host.CreateClient(new() { AllowAutoRedirect = false }).PostAsync("/account/login", new FormUrlEncodedContent(new Dictionary<string, string> { ["userName"] = "admin", ["password"] = HostFixture.Password }));
        Assert.Equal("/login", noToken.Headers.Location!.ToString());
        Assert.DoesNotContain(noToken.Headers, h => h.Key == "Set-Cookie" && h.Value.Any(v => v.StartsWith("bagus.auth")));
        var away = await c.PostAsync("/account/login", new FormUrlEncodedContent(new Dictionary<string, string> { ["userName"] = "admin", ["password"] = HostFixture.Password, ["returnUrl"] = "//evil.example", ["__RequestVerificationToken"] = token }));
        Assert.DoesNotContain("evil", away.Headers.Location?.ToString() ?? "");
    }

    [Fact]
    public async Task Grpc_uses_the_same_rules()
    {
        using var channel = GrpcChannel.ForAddress(host.Server.BaseAddress, new() { HttpHandler = host.Server.CreateHandler() });
        var client = new Web.Grpc.Erp.ErpClient(channel);
        var denied = await Assert.ThrowsAsync<RpcException>(async () => await client.GetAsync(new() { Type = "partners", Id = Guid.NewGuid().ToString() }));
        Assert.Equal(StatusCode.Unauthenticated, denied.StatusCode);
        var auth = new Metadata { { "Authorization", "Bearer " + await host.TokenAsync() } };
        var data = new Struct { Fields = { ["code"] = Value.ForString("G-1"), ["name"] = Value.ForString("Lewat gRPC") } };
        var saved = await client.SaveAsync(new() { Type = "partners", Data = data }, auth);
        var read = await client.GetAsync(new() { Type = "partners", Id = saved.Fields["id"].StringValue }, auth);
        Assert.Equal("Lewat gRPC", read.Fields["name"].StringValue);
        using var list = client.List(new() { Type = "partners", Search = "gRPC", Limit = 5 }, auth);
        Assert.True(await list.ResponseStream.MoveNext(Timeout));
        var missing = await Assert.ThrowsAsync<RpcException>(async () => await client.GetAsync(new() { Type = "partners", Id = Guid.NewGuid().ToString() }, auth));
        Assert.Equal(StatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task SignalR_pushes_document_changes()
    {
        var token = await host.TokenAsync();
        await using var hub = new HubConnectionBuilder().WithUrl(new Uri(host.Server.BaseAddress, "hubs/live"), o =>
        {
            o.HttpMessageHandlerFactory = _ => host.Server.CreateHandler();
            o.Transports = Microsoft.AspNetCore.Http.Connections.HttpTransportType.LongPolling;
            o.AccessTokenProvider = () => Task.FromResult<string?>(token);
        }).Build();
        var got = new TaskCompletionSource<string>();
        hub.On<JsonElement>("event", e => { if (e.ToString().Contains("journals.submitted")) got.TrySetResult(e.ToString()); });
        await hub.StartAsync(Timeout);
        var c = await host.ApiAsync();
        var accounts = JsonNode.Parse(await c.GetStringAsync("/api/v1/accounts?take=200"))!["items"]!.AsArray().Where(a => (bool?)a!["isCash"] == true).Take(2).Select(a => a!["id"]!.ToString()).ToArray();
        var journal = await Read(await c.PostAsJsonAsync("/api/v1/journals", new { date = ErpFixture.Today.ToString("yyyy-MM-dd"), description = "SignalR", lines = new object[] { new { accountId = accounts[0], debit = 10 }, new { accountId = accounts[1], credit = 10 } } }), HttpStatusCode.Created);
        await Read(await c.PostAsJsonAsync($"/api/v1/journals/{journal["id"]}/submit", new { }));
        Assert.Contains(journal["docNo"]!.ToString(), await got.Task.WaitAsync(TimeSpan.FromSeconds(30)));
    }

    [Fact]
    public async Task Pages_docs_and_health_respond()
    {
        var c = host.CreateClient();
        foreach (var url in new[] { "/health/live", "/health/ready", "/login", "/openapi/v1.json", "/api-docs", "/app.css", "/app.js", "/favicon.png" })
            Assert.Equal(HttpStatusCode.OK, (await c.GetAsync(url)).StatusCode);
        Assert.Contains("Dibuat oleh Gravicode Studios dipimpin oleh Kang Fadhil", await c.GetStringAsync("/login"));
        Assert.Contains("nosniff", (await c.GetAsync("/login")).Headers.GetValues("X-Content-Type-Options"));
    }
}

public class TranslationTests(DemoFixture erp) : IClassFixture<DemoFixture>
{
    [Fact]
    public async Task Every_label_has_an_Indonesian_text()
    {
        var known = erp.Services.GetRequiredService<TranslationStore>().All("id");
        var types = erp.Services.GetRequiredService<TypeRegistry>();
        var used = new HashSet<string>();
        foreach (var t in types.All)
        {
            used.Add(t.Meta.Title);
            foreach (var f in t.Fields.Concat(t.LineFields)) { used.Add(f.Meta.Label); used.UnionWith(f.Choices ?? []); }
        }
        foreach (var m in erp.Services.GetRequiredService<ModuleCatalog>().Modules) used.Add(m.Manifest.Name);
        used.UnionWith(erp.Services.GetRequiredService<UiRegistry>().Menu.Select(m => m.Title));
        DateOnly from = ErpFixture.Today.AddMonths(-11), to = ErpFixture.Today;
        void Table(TableModel t) { used.Add(t.Title); used.UnionWith(t.Columns.Select(c => c.Label).Where(l => l.Any(char.IsLetter) && !l.Any(char.IsDigit))); }
        foreach (var (key, _) in await erp.Run<DashboardService, List<(string, string)>>(s => s.ListAsync()))
        {
            if (Guid.TryParse(key, out _)) continue; // named by users
            var d = await erp.Run<DashboardService, DashboardModel>(s => s.BuildAsync(key, from, to));
            used.Add(d.Title);
            used.UnionWith(d.Kpis.Select(k => k.Label));
            foreach (var c in d.Charts) { used.Add(c.Title); used.UnionWith(c.Series.Select(s => s.Name)); }
            foreach (var t in d.Tables) Table(t);
        }
        foreach (var key in await erp.As(erp.Admin, sp => Task.FromResult(sp.GetServices<IReportProvider>().Select(r => r.Key).ToArray())))
            Table(await erp.Run<Kernel.Api.ReportRunner, TableModel>(s => s.RunAsync(key, from, to)));
        Assert.True(used.All(u => u.Length == 0 || known.ContainsKey(u)), string.Join("|", used.Where(u => !known.ContainsKey(u)).Order()));
    }

    [Fact]
    public void Placeholders_match_the_English_text()
    {
        static string Slots(string s) => string.Join(",", System.Text.RegularExpressions.Regex.Matches(s, @"\{\d+[^}]*\}").Select(m => m.Value).Order());
        Assert.Empty(erp.Services.GetRequiredService<TranslationStore>().All("id").Where(x => Slots(x.Key) != Slots(x.Value)).Select(x => x.Key));
    }
}

public sealed class MqttFixture : ErpFixture
{
    public const int Port = 18831;
    protected override Dictionary<string, string?> Settings => new() { ["Iot:Mqtt:Host"] = "127.0.0.1", ["Iot:Mqtt:Port"] = Port.ToString() };
}

public class MqttTests(MqttFixture erp) : IClassFixture<MqttFixture>
{
    [Fact]
    public async Task Broker_to_alarm_ticket()
    {
        using var broker = new MqttServerFactory().CreateMqttServer(new MqttServerOptionsBuilder().WithDefaultEndpoint().WithDefaultEndpointPort(MqttFixture.Port).Build());
        await broker.StartAsync();
        var device = await erp.MasterAsync("devices", new { code = "MQ-1", name = "Kulkas", key = "0123456789abcdef", alarmRule = "temperature > 8" });
        var gateway = erp.Services.GetServices<Microsoft.Extensions.Hosting.IHostedService>().OfType<MqttGateway>().Single();
        await gateway.StartAsync(default);
        using var sensor = new MqttClientFactory().CreateMqttClient();
        await sensor.ConnectAsync(new MqttClientOptionsBuilder().WithTcpServer("127.0.0.1", MqttFixture.Port).Build());
        Task Send(string json) => sensor.PublishAsync(new MqttApplicationMessageBuilder().WithTopic("bagus/telemetry/MQ-1").WithPayload(json).WithQualityOfServiceLevel(MQTTnet.Protocol.MqttQualityOfServiceLevel.AtLeastOnce).Build());
        Task<int> Count() => erp.Run<IotQueries, int>(async q => (await q.ReadingsAsync(device)).Count);
        for (var i = 0; i < 50 && await Count() == 0; i++) { await Send("""{"key":"0123456789abcdef","temperature":4}"""); await Task.Delay(200); }
        Assert.True(await Count() > 0);
        await Send("""{"key":"wrong-key-wrong-key","temperature":99}""");
        await Send("not json");
        await Send("""{"key":"0123456789abcdef","temperature":12}""");
        await Send("""{"key":"0123456789abcdef","temperature":13}""");
        Task<string[]> Tickets() => erp.As(erp.Admin, async sp => (await sp.GetRequiredService<ErpDbContext>().Set<Crm.Domain.Ticket>().AsNoTracking().ToListAsync()).Select(t => t.Name).ToArray());
        for (var i = 0; i < 50 && (await Tickets()).Length == 0; i++) await Task.Delay(200);
        await Task.Delay(500);
        Assert.Single(await Tickets());
        Assert.DoesNotContain(await erp.Run<IotQueries, List<ReadingView>>(q => q.ReadingsAsync(device)), r => r.Data.ContainsKey("key") || r.Data["temperature"]!.ToString() == "99");
        await gateway.StopAsync(default);
        await broker.StopAsync();
    }
}

/// <summary>Loads the sample plugin from a folder, exactly as an installation would.</summary>
public sealed class PluginFixture : ErpFixture
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "bagus_plugins_" + Guid.NewGuid().ToString("N")[..8]);
    private static readonly Lock Copying = new();
    public static string Folder
    {
        get
        {
            using var _ = Copying.EnterScope(); // several fixtures ask at once
            const string name = "BagusErp.Plugin.Loyalty";
            var target = Path.Combine(Root, name);
            if (Directory.Exists(target)) return Root;
            var here = new DirectoryInfo(AppContext.BaseDirectory); // tests/BagusErp.Tests/bin/{configuration}/net10.0
            var output = Path.Combine(here.Parent!.Parent!.Parent!.Parent!.Parent!.FullName, "samples", name, "bin", here.Parent.Name, here.Name);
            Directory.CreateDirectory(target);
            foreach (var f in Directory.GetFiles(output, name + ".*")) File.Copy(f, Path.Combine(target, Path.GetFileName(f)));
            return Root;
        }
    }
    protected override Dictionary<string, string?> Settings => new() { ["Plugins:Path"] = Folder, ["Plugins:Trusted:0"] = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(Path.Combine(Folder, "BagusErp.Plugin.Loyalty", "BagusErp.Plugin.Loyalty.dll")))) };
}

public class PluginTests(PluginFixture erp) : IClassFixture<PluginFixture>
{
    [Fact]
    public async Task Plugin_adds_a_type_and_reacts_to_invoices()
    {
        await erp.MasterAsync("loyalty-rules", new { code = "STD", name = "Standar", pointsPerTenThousand = 2 });
        var invoice = await erp.GetAsync("sales-invoices", await erp.PostAsync("sales-invoices", await erp.DraftAsync("sales-invoices", new { partnerId = erp.Customer, date = ErpFixture.Today, lines = new[] { new { itemId = erp.Service, qty = 1, unitPrice = 100_000 } } })));
        for (var i = 0; i < 2; i++) while (await erp.Services.GetRequiredService<OutboxDispatcher>().DispatchAsync(default) > 0) { }
        var total = Math.Floor(decimal.Parse(invoice["total"]!.ToString(), System.Globalization.CultureInfo.InvariantCulture) / 10_000) * 2;
        var assembly = erp.Services.GetRequiredService<ModuleCatalog>().Modules.Single(m => m.Manifest.Id == "loyalty").GetType().Assembly;
        var method = assembly.GetType("BagusErp.Plugin.Loyalty.LoyaltyModule")!.GetMethod("PointsAsync", BindingFlags.NonPublic | BindingFlags.Static)!;
        Assert.Equal(total, await erp.As(erp.Admin, sp => (Task<decimal>)method.Invoke(null, [sp.GetRequiredService<ErpDbContext>(), erp.Customer, CancellationToken.None])!));
        Assert.Equal("Aturan poin", erp.Services.GetRequiredService<TranslationStore>().All("id")["Point rules"]);
    }

    [Fact]
    public void Untrusted_plugin_is_refused()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Plugins:Path"] = PluginFixture.Folder }).Build();
        Assert.Contains("not trusted", Assert.Throws<InvalidOperationException>(() => Composition.ErpModules.Discover(config, true)).Message);
    }
}
