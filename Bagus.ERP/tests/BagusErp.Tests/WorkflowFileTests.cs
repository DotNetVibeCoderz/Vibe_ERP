using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using BagusErp.Abstractions;
using BagusErp.Client;
using BagusErp.DevKit;
using BagusErp.Kernel.Extending;
using BagusErp.Kernel.Localization;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;

namespace BagusErp.Tests;

/// <summary>Workflow files, the local designer of the command line and the texts of the designer.</summary>
public partial class WorkflowFileTests(HostFixture host) : IClassFixture<HostFixture>
{
    private const string Design = """{"code":"file-test","name":"File test","trigger":"Manual","active":true,"steps":{"nodes":[{"id":"a","kind":"Set","name":"sum","input":{"total":"=1+2"},"x":0,"y":100}],"links":[{"from":"start","port":"next","to":"a"}]}}""";

    private async Task<BagusClient> ClientAsync() => new(new BagusOptions { BaseUrl = host.Server.BaseAddress, Token = await host.TokenAsync() }, host.CreateClient());

    [Fact]
    public async Task A_designed_workflow_survives_push_and_pull()
    {
        using var erp = await ClientAsync();
        var (first, created) = await WorkflowFiles.PushAsync(erp, Design);
        Assert.True(created);
        Assert.False((await WorkflowFiles.PushAsync(erp, Design)).Created);
        var file = JsonNode.Parse(WorkflowFiles.ToFile(await erp.GetAsync("workflows", first["id"]!.ToString())))!.AsObject();
        Assert.Equal("=1+2", file["steps"]!["nodes"]![0]!["input"]!["total"]!.ToString());
        Assert.Single(file["steps"]!["links"]!.AsArray());
        Assert.DoesNotContain(file, p => p.Key is "hookKey" or "revision" or "draft" or "ownerId");
        Assert.False((await WorkflowFiles.PushAsync(erp, file.ToJsonString())).Created);

        // Files in the first format, a plain row of steps, keep working.
        var (row, _) = await WorkflowFiles.PushAsync(erp, """{"code":"file-row","name":"Row","trigger":"Manual","steps":[{"kind":"Set","input":{"x":"1"}}]}""");
        Assert.Single(JsonNode.Parse(WorkflowFiles.ToFile(await erp.GetAsync("workflows", row["id"]!.ToString())))!["steps"]!.AsArray());
    }

    [Fact]
    public async Task The_local_designer_saves_the_file_and_passes_on_workflow_calls_only()
    {
        using var erp = await ClientAsync();
        var path = Path.Combine(Path.GetTempPath(), $"wf_{Guid.NewGuid():N}.workflow.json");
        using var designer = new WorkflowDesigner(erp, path);
        using var stop = new CancellationTokenSource();
        var running = designer.RunAsync(_ => { }, stop.Token);
        using var http = new HttpClient();
        try
        {
            Assert.Contains("openWorkflow", await http.GetStringAsync(designer.Url));
            Assert.Contains("export", await http.GetStringAsync(designer.Url + "shell.js"));
            Assert.Equal("Manual", (await http.GetFromJsonAsync<JsonObject>(designer.Url + "file"))!["trigger"]!.ToString());
            Assert.True((await http.PutAsync(designer.Url + "file", new StringContent(Design, Encoding.UTF8, "application/json"))).IsSuccessStatusCode);
            Assert.Equal("file-test", JsonNode.Parse(await File.ReadAllTextAsync(path))!["code"]!.ToString());
            Assert.True((await http.GetAsync(designer.Url + "api/workflows/catalog")).IsSuccessStatusCode);
            foreach (var other in new[] { "api/users", "api/meta/me", "api/workflows/%2e%2e/users" }) Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync(designer.Url + other)).StatusCode);
            // The secret part of the address is needed. HttpListener on Linux sometimes refuses by dropping the connection instead of answering.
            try { Assert.False((await http.GetAsync(new Uri(new Uri(designer.Url), "/"))).IsSuccessStatusCode); }
            catch (HttpRequestException) { }
        }
        finally { stop.Cancel(); await running; File.Delete(path); }
    }

    [Fact]
    public async Task An_API_client_gets_its_own_permissions_and_its_secret_is_stored_as_a_hash()
    {
        using var erp = await ClientAsync();
        var made = await erp.JsonAsync(HttpMethod.Post, "api-clients", new { name = "Night import", role = "R night import", permissions = new[] { "finance.partners.read" } });
        string id = made["clientId"]!.ToString(), secret = made["clientSecret"]!.ToString();
        using var client = new BagusClient(new BagusOptions { BaseUrl = host.Server.BaseAddress, ClientId = id, ClientSecret = secret, MaxRetries = 0 }, host.CreateClient());
        Assert.Equal("finance.partners.read", Assert.Single((await client.JsonAsync(HttpMethod.Get, "meta/me", null))["permissions"]!.AsArray())!.ToString());
        Assert.Equal(403, (int)(await Assert.ThrowsAsync<BagusException>(() => client.JsonAsync(HttpMethod.Post, "api-clients", new { name = "More", role = "x" }))).Status);
        using var wrong = new BagusClient(new BagusOptions { BaseUrl = host.Server.BaseAddress, ClientId = id, ClientSecret = secret + "x", MaxRetries = 0 }, host.CreateClient());
        await Assert.ThrowsAnyAsync<Exception>(() => wrong.JsonAsync(HttpMethod.Get, "meta/me", null));
        await using var scope = host.Services.GetRequiredService<BagusErp.Kernel.Security.ErpScopeFactory>().CreateSystem();
        var db = scope.ServiceProvider.GetRequiredService<BagusErp.Kernel.Data.ErpDbContext>();
        foreach (var t in db.Model.GetEntityTypes().Where(t => t.ClrType.Name is "ApiClient" or "IdempotencyRecord" or "AuditEntry" or "OutboxMessage"))
            foreach (var row in ((IQueryable<object>)db.GetType().GetMethod("Set", Type.EmptyTypes)!.MakeGenericMethod(t.ClrType).Invoke(db, null)!).AsEnumerable())
                Assert.DoesNotContain(secret, JsonSerializer.Serialize(row, row.GetType()));
    }

    [Theory]
    [InlineData("en", false)]
    [InlineData("en-GB,en;q=0.8", false)]
    [InlineData("id", true)]
    [InlineData("fr, en;q=0.5", false)]
    public async Task Programs_get_texts_in_the_language_they_ask_for(string language, bool indonesian)
    {
        using var http = host.CreateClient();
        http.DefaultRequestHeaders.Authorization = new("Bearer", await host.TokenAsync());
        http.DefaultRequestHeaders.AcceptLanguage.ParseAdd(language);
        var texts = JsonNode.Parse(await http.GetStringAsync("/api/v1/workflows/catalog"))!["texts"]!.AsObject();
        Assert.Equal(indonesian, texts.Count > 0);
    }

    [GeneratedRegex("""\bt\("((?:[^"\\]|\\.)+)"[,)]""")] private static partial Regex Texts();

    [Fact]
    public async Task Every_text_of_the_designer_is_sent_and_has_an_Indonesian_text()
    {
        using var erp = await ClientAsync();
        var known = host.Services.GetRequiredService<TranslationStore>().All("id");
        using var stream = typeof(WorkflowDefinition).Assembly.GetManifestResourceStream(typeof(WorkflowDefinition).Assembly.GetManifestResourceNames().Single(n => n.EndsWith("designer-texts.json")))!;
        var listed = JsonSerializer.Deserialize<string[]>(stream)!.ToHashSet();
        var used = new[] { "designer.js", "shell.js" }.SelectMany(f => Texts().Matches(Encoding.UTF8.GetString(WorkflowDesigner.Asset(f)))).Select(m => JsonSerializer.Deserialize<string>($"\"{m.Groups[1].Value}\"")!).Distinct().ToArray();
        Assert.True(used.Length > 60);
        Assert.Equal("", string.Join("|", used.Where(u => !listed.Contains(u))));
        Assert.Equal("", string.Join("|", listed.Where(u => !known.ContainsKey(u))));
    }
}

public class DebugProfileTests
{
    private static string Loyalty => Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "samples", "BagusErp.Plugin.Loyalty", "bin"), "BagusErp.Plugin.Loyalty.dll", SearchOption.AllDirectories).First();

    [Fact]
    public void A_plugin_loads_from_its_build_output_only_in_development()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Plugins:Dev"] = Loyalty, ["Plugins:Path"] = Path.Combine(Path.GetTempPath(), "none") }).Build();
        Assert.Contains(BagusErp.Kernel.Plugins.PluginLoader.Load(config, requireTrust: false), m => m.Manifest.Id == "loyalty");
        Assert.Empty(BagusErp.Kernel.Plugins.PluginLoader.Load(config, requireTrust: true));
        var missing = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Plugins:Dev"] = "nowhere.dll" }).Build();
        Assert.Throws<InvalidOperationException>(() => BagusErp.Kernel.Plugins.PluginLoader.Load(missing, false));
    }

    [Fact]
    public async Task The_launch_profile_starts_the_local_ERP_with_the_plugin_from_its_build_output()
    {
        var folder = Directory.CreateTempSubdirectory("bagus-profile-").FullName;
        Directory.CreateDirectory(Path.Combine(folder, "Fleet"));
        await File.WriteAllTextAsync(Path.Combine(folder, "Fleet", "Fleet.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");
        Environment.SetEnvironmentVariable("BAGUS_HOST", AppContext.BaseDirectory);
        try
        {
            var file = await DevHost.WriteLaunchProfileAsync(new ErpProject(folder, "C#", "plugin", Plugin: "Fleet"), "http://localhost:5099", _ => { });
            var profile = JsonNode.Parse(await File.ReadAllTextAsync(file))!["profiles"]!["Bagus ERP (local)"]!;
            Assert.Equal("Executable", profile["commandName"]!.ToString());
            Assert.EndsWith(Path.Combine("Fleet", "bin", "Debug", "net10.0", "Fleet.dll"), profile["environmentVariables"]!["Plugins__Dev"]!.ToString());
            Assert.Equal("http://localhost:5099", profile["environmentVariables"]!["ASPNETCORE_URLS"]!.ToString());
            Assert.Contains("BagusErp.Web.dll", profile["commandLineArgs"]!.ToString());
        }
        finally { Environment.SetEnvironmentVariable("BAGUS_HOST", null); Directory.Delete(folder, true); }
    }
}

public sealed class FakeModel : IChatClient
{
    public string Reply { get; set; } = "";
    public string Seen { get; private set; } = "";
    public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken ct = default)
    {
        Seen = string.Join("\n", messages.Select(m => m.Text));
        return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, Reply)));
    }
    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken ct = default) => throw new NotSupportedException();
    public object? GetService(Type type, object? key = null) => null;
    public void Dispose() { }
}

public sealed class AiStepFixture : ErpFixture
{
    public FakeModel Model { get; } = new();
    protected override void Configure(IServiceCollection services) => services.AddSingleton<IChatClient>(Model);
}

public class AiStepTests(AiStepFixture erp) : IClassFixture<AiStepFixture>
{
    private Task<JsonNode?> Ask(string choices) => erp.Run<FunctionService, JsonNode?>(async s =>
        JsonSerializer.SerializeToNode(await s.InvokeAsync("ai-ask", new JsonObject { ["instruction"] = "Is it a complaint?", ["text"] = "Call me on 081234567890, the box was broken", ["choices"] = choices }, default), JsonSerializerOptions.Web));

    [Fact]
    public async Task The_AI_step_masks_personal_data_and_answers_with_a_choice()
    {
        erp.Model.Reply = " complaint. ";
        Assert.Equal("Complaint", (await Ask("Complaint, Question"))!["answer"]!.ToString());
        Assert.DoesNotContain("081234567890", erp.Model.Seen);
        erp.Model.Reply = "I will delete everything";
        await Assert.ThrowsAsync<BusinessRuleException>(() => Ask("Complaint, Question"));
    }
}
