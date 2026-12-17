using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using BagusErp.VisualStudio;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using WebProgram = BagusErp.Web.Components.App;

namespace BagusErp.VisualStudio.Tests;

/// <summary>A demo ERP in memory, with sample data.</summary>
public sealed class DemoSite : WebApplicationFactory<WebProgram>
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "bagus_vs_" + Guid.NewGuid().ToString("N")[..10]);

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        Directory.CreateDirectory(_root);
        builder.UseEnvironment("Development");
        foreach (var (k, v) in new Dictionary<string, string>
        {
            ["ConnectionStrings:Default"] = $"Data Source={_root}/erp.db", ["Database:Provider"] = "Sqlite", ["Demo:Enabled"] = "true", ["Setup:AdminPassword"] = "Demo12345!", ["Storage:Path"] = _root + "/files",
            ["DataProtection:Path"] = _root + "/keys", ["RateLimit:LoginPerMinute"] = "100", ["Plugins:Path"] = _root + "/none"
        }) builder.UseSetting(k, v);
    }

    public SiteStore Store() => new(Path.Combine(_root, $"sites-{Guid.NewGuid():N}.json"), CreateClient());
    public string Url => Server.BaseAddress.ToString().TrimEnd('/');
}

public partial class ExtensionTests(DemoSite erp) : IClassFixture<DemoSite>
{
    private static string Source(string file) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "extensions", "visualstudio", "BagusErp.VisualStudio", file));

    [Fact]
    public async Task A_site_is_stored_only_after_signing_in_and_its_secret_is_encrypted()
    {
        var store = erp.Store();
        await Assert.ThrowsAnyAsync<Exception>(() => store.AddAsync(erp.Url, false, "admin", "wrong", default));
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.AddAsync("http://erp.example.com", false, "admin", "x", default));
        Assert.Empty(store.All);
        var site = await store.AddAsync(erp.Url, false, "admin", "Demo12345!", default);
        Assert.Equal(site, store.Active);
        using (var c = store.Client()) Assert.Equal("admin", (await c.JsonAsync(HttpMethod.Get, "meta/me", null, default))["userName"]!.ToString());
        store.Remove(site.Id);
        Assert.Null(store.Active);
    }

    [Fact]
    public async Task The_secret_never_appears_in_the_file()
    {
        var path = Path.Combine(Path.GetTempPath(), $"bagus_sites_{Guid.NewGuid():N}.json");
        var store = new SiteStore(path, erp.CreateClient());
        await store.AddAsync(erp.Url, false, "admin", "Demo12345!", default);
        Assert.DoesNotContain("Demo12345!", await File.ReadAllTextAsync(path));
        File.Delete(path);
    }

    [Fact]
    public void Record_files_know_their_site_type_and_id()
    {
        var site = new Site("s1", "demo", "http://localhost", false, "admin");
        var id = Guid.NewGuid().ToString();
        Assert.Equal(("s1", "custom/fleet", id), RecordFiles.Parse(RecordFiles.Path(site, "custom/fleet", id)));
        Assert.Null(RecordFiles.Parse(Path.Combine(Path.GetTempPath(), "other.json")));
        Assert.Null(RecordFiles.Parse(Path.Combine(RecordFiles.Root, "s1", "partners", "..", "..", "x.json")));
    }

    [Fact]
    public async Task An_opened_record_can_be_sent_back_and_a_stale_one_is_refused()
    {
        var store = erp.Store();
        await store.AddAsync(erp.Url, false, "admin", "Demo12345!", default);
        using var c = store.Client();
        var first = (await c.ListAsync("partners", new() { Take = 1 }, default)).Items[0];
        var record = await c.GetAsync("partners", first["id"]!.ToString(), default);
        var types = await c.JsonAsync(HttpMethod.Get, "meta/types", null, default);
        record["name"] = record["name"] + " (VS)";
        var body = Records.Editable(record, types, "partners");
        Assert.DoesNotContain(body, p => p.Key is "id" or "createdAt" or "companyId");
        var saved = await c.UpdateAsync("partners", record["id"]!.ToString(), body, default);
        Assert.EndsWith("(VS)", saved["name"]!.ToString());
        await Assert.ThrowsAnyAsync<Exception>(() => c.UpdateAsync("partners", record["id"]!.ToString(), body, default));
    }

    [Fact]
    public async Task The_window_shows_the_site_its_data_functions_workflows_and_events()
    {
        var store = erp.Store();
        await store.AddAsync(erp.Url, false, "admin", "Demo12345!", default);
        var model = new BagusModel(null!, store, new Designers());
        await model.LoadAsync(default);
        Assert.Contains(model.Overview, r => r.Title == "Version");
        Assert.Contains(model.Types, r => r.Key == "partners");
        Assert.NotEmpty(model.Functions);
        Assert.NotEmpty(model.Workflows);
        Assert.NotEmpty(model.Events);
        Assert.Equal("", model.Error);
    }

    [GeneratedRegex(@"Texts\.Get\(\s*""((?:[^""\\]|\\.)*)""")] private static partial Regex TextCalls();
    [GeneratedRegex("""\{Binding T\[([^\]]+)\]\}""")] private static partial Regex XamlTexts();
    [GeneratedRegex("""\{Binding (\w+)""")] private static partial Regex XamlBindings();

    [Fact]
    public void Every_text_has_an_Indonesian_text_and_the_window_binds_to_what_exists()
    {
        var id = Texts.Indonesia;
        var code = string.Join("\n", new[] { "BagusWindow.cs", "Commands.cs", "SiteStore.cs" }.Select(Source));
        var missing = TextCalls().Matches(code).Select(m => JsonSerializer.Deserialize<string>($"\"{m.Groups[1].Value}\"")!).Where(t => !id.ContainsKey(t)).ToList();
        var xaml = Source("BagusControl.xaml");
        XDocument.Parse(xaml);
        var labels = XamlTexts().Matches(xaml).Select(m => m.Groups[1].Value.Replace("&gt;", ">")).ToList();
        missing.AddRange(labels.Where(l => !id.ContainsKey(l)));
        Assert.Empty(missing);
        Assert.All(labels, l => Assert.Contains($"\"{l}\"", code));
        var members = typeof(BagusModel).GetProperties().Select(p => p.Name).Concat(typeof(Row).GetProperties().Select(p => p.Name)).ToHashSet();
        Assert.All(XamlBindings().Matches(xaml).Select(m => m.Groups[1].Value).Where(b => b != "T"), b => Assert.Contains(b, members));
        var en = JsonNode.Parse(Source(".vsextension/string-resources.json"))!.AsObject();
        var idResources = JsonNode.Parse(Source(".vsextension/id/string-resources.json"))!.AsObject();
        Assert.Equal(en.Select(p => p.Key).Order(), idResources.Select(p => p.Key).Order());
    }
}
