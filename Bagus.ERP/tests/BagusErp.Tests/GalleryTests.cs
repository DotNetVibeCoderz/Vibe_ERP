using System.IO.Compression;
using System.Text.Json.Nodes;
using BagusErp.Client;
using BagusErp.Gallery;

namespace BagusErp.Tests;

public class GalleryTests(HostFixture host) : IClassFixture<HostFixture>
{
    [Fact]
    public void Every_sample_has_files_and_texts_in_both_languages()
    {
        Assert.True(Catalog.All.Count >= 20);
        Assert.Equal(Catalog.All.Count, Catalog.All.Select(s => s.Id).Distinct().Count());
        foreach (var s in Catalog.All)
        {
            Assert.True(s.TitleText.ContainsKey("en") && s.TitleText.ContainsKey("id") && s.SummaryText.ContainsKey("id"), s.Id);
            Assert.NotEmpty(s.Files);
            Assert.All(s.Files, f => Assert.False(string.IsNullOrWhiteSpace(f.Value), s.Id + " " + f.Key));
            Assert.DoesNotContain(s.Files.Values, v => v.Contains("Demo12345!") && !s.Id.StartsWith("job", StringComparison.Ordinal) && !s.Id.StartsWith("web", StringComparison.Ordinal));
        }
        Assert.Contains(Catalog.All.Single(s => s.Id == "web-python").Files.Keys, k => k.EndsWith(".py"));
        Assert.Contains("LoyaltyHandler", Catalog.All.Single(s => s.Id == "loyalty").Files["samples/BagusErp.Plugin.Loyalty/LoyaltyModule.cs"]);
        using var zip = new ZipArchive(new MemoryStream(Catalog.Zip(Catalog.All.Single(s => s.Id == "plugin"))));
        Assert.Contains(zip.Entries, e => e.FullName.EndsWith(".csproj"));
        Assert.Single(Catalog.Search("loyal", null));
        Assert.All(Catalog.Search(null, "Workflows"), s => Assert.Equal("JSON", s.Language));
    }

    [Fact]
    public async Task Every_call_to_try_works_on_a_site()
    {
        using var erp = new BagusClient(new BagusOptions { BaseUrl = host.Server.BaseAddress, Token = await host.TokenAsync() }, host.CreateClient());
        foreach (var s in Catalog.All.Where(s => s.Try is not null))
        {
            var result = await Catalog.TryAsync(s, erp);
            Assert.NotNull(result);
            // A ready-made workflow has no problems.
            if (s.Try!.WorkflowBody) Assert.Empty(result!.AsArray());
        }
    }
}

public sealed class GallerySite : Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<BagusErp.Gallery.Web.TrySites>
{
    protected override void ConfigureWebHost(Microsoft.AspNetCore.Hosting.IWebHostBuilder builder) => builder.UseSetting("environment", "Production").UseSetting("Gallery:TrySites:0", "https://demo.example");
}

public class GalleryWebTests(GallerySite site) : IClassFixture<GallerySite>
{
    [Fact]
    public async Task Pages_and_downloads_work_in_both_languages()
    {
        using var http = site.CreateClient();
        var home = await http.GetStringAsync("/");
        Assert.Contains("Loyalty points", home);
        Assert.Contains("Web app in Python", home);
        var detail = await http.GetStringAsync("/s/loyalty");
        Assert.Contains("LoyaltyHandler", detail);
        var zip = await http.GetAsync("/download/plugin.zip");
        Assert.Equal("application/zip", zip.Content.Headers.ContentType!.MediaType);
        Assert.Equal(System.Net.HttpStatusCode.NotFound, (await http.GetAsync("/download/nothing.zip")).StatusCode);
        var redirect = site.CreateClient(new() { AllowAutoRedirect = false });
        var lang = await redirect.GetAsync("/language/id?back=//evil.example");
        Assert.Equal("/", lang.Headers.Location!.OriginalString);
        http.DefaultRequestHeaders.Add("Cookie", ".AspNetCore.Culture=c%3Did-ID%7Cuic%3Did-ID");
        Assert.Contains("Poin loyalitas", await http.GetStringAsync("/"));
    }

    [Fact]
    public void Only_the_sites_of_the_operator_can_be_tried()
    {
        var sites = site.Services.GetRequiredService<BagusErp.Gallery.Web.TrySites>();
        Assert.True(sites.Permits("https://demo.example/"));
        Assert.False(sites.Permits("http://169.254.169.254"));
        Assert.False(sites.Permits("http://localhost:5080"));
    }
}
