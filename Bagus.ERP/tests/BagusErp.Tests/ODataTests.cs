using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using BagusErp.Kernel.Api;

namespace BagusErp.Tests;

/// <summary>The OData feed that BI tools read, signed in with Basic and an API client.</summary>
public class ODataTests(HostFixture host) : IClassFixture<HostFixture>
{
    [Fact]
    public async Task A_BI_tool_reads_what_its_client_may_read_and_nothing_else()
    {
        var admin = host.CreateClient();
        admin.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await host.TokenAsync());
        foreach (var (code, name, limit) in new[] { ("OD-1", "Toko O'Brien", 100m), ("OD-2", "Toko Dua", 2_000m), ("OD-3", "Toko Tiga", 5_000m) })
            Assert.True((await admin.PostAsJsonAsync("/api/v1/partners", new { code, name, isCustomer = true, creditLimit = limit })).IsSuccessStatusCode);
        var made = (await (await admin.PostAsJsonAsync("/api/v1/api-clients", new { name = "Power BI", role = "R power bi", permissions = new[] { "platform.partners.read" } })).Content.ReadFromJsonAsync<JsonObject>())!;
        var bi = host.CreateClient();
        bi.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{made["clientId"]}:{made["clientSecret"]}")));

        var root = (await bi.GetFromJsonAsync<JsonObject>("/api/v1/odata"))!;
        Assert.Equal(["partners"], root["value"]!.AsArray().Select(s => s!["name"]!.ToString()));
        var metadata = XDocument.Parse(await bi.GetStringAsync("/api/v1/odata/$metadata"));
        XNamespace edm = "http://docs.oasis-open.org/odata/ns/edm";
        Assert.Contains(metadata.Descendants(edm + "Property"), p => (string?)p.Attribute("Name") == "creditLimit" && (string?)p.Attribute("Type") == "Edm.Decimal");

        var rows = (await bi.GetFromJsonAsync<JsonObject>("/api/v1/odata/partners?$filter=startswith(code,'OD-') and creditLimit ge 1000&$select=code,creditLimit&$orderby=creditLimit desc&$count=true"))!;
        Assert.Equal(2, rows["@odata.count"]!.GetValue<int>());
        Assert.Equal(["OD-3", "OD-2"], rows["value"]!.AsArray().Select(r => r!["code"]!.ToString()));
        Assert.Null(rows["value"]![0]!["name"]);
        var quoted = (await bi.GetFromJsonAsync<JsonObject>("/api/v1/odata/partners?$filter=name eq 'Toko O''Brien'"))!;
        Assert.Equal("OD-1", Assert.Single(quoted["value"]!.AsArray())!["code"]!.ToString());
        var paged = (await bi.GetFromJsonAsync<JsonObject>("/api/v1/odata/partners?$filter=contains(code,'OD-')&$orderby=code&$top=2&$skip=1"))!;
        Assert.Equal(["OD-2", "OD-3"], paged["value"]!.AsArray().Select(r => r!["code"]!.ToString()));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await bi.GetAsync("/api/v1/odata/partners?$filter=code eq 'a' or code eq 'b'")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await bi.GetAsync("/api/v1/odata/journals")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await bi.GetAsync("/api/v1/partners")).StatusCode); // Basic is for the feed only
        var wrong = host.CreateClient();
        wrong.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{made["clientId"]}:nope")));
        var refused = await wrong.GetAsync("/api/v1/odata/partners");
        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
        Assert.Contains("Basic", refused.Headers.WwwAuthenticate.ToString());
    }

    [Fact]
    public void Filters_become_list_conditions()
    {
        var types = new BagusErp.Abstractions.TypeRegistry([(typeof(BagusErp.Kernel.Platform.Partner).Assembly, "platform")]);
        var t = types.Get("partners");
        Assert.Equal(new Dictionary<string, string> { ["creditLimit"] = ">=5 && <10", ["code"] = "=A" }, OData.Filters("creditLimit ge 5 and (code eq 'A') and creditLimit lt 10", t));
        Assert.Throws<BagusErp.Abstractions.ValidationException>(() => OData.Filters("nothing eq 1", t));
    }
}
