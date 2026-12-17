using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace BagusErp.Tests;

/// <summary>Signatures through a link, by someone who is not a user.</summary>
public class SignatureTests(HostFixture host) : IClassFixture<HostFixture>
{
    [Fact]
    public async Task A_signer_signs_the_document_they_saw_and_nothing_else()
    {
        var api = host.CreateClient();
        api.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await host.TokenAsync());
        var accounts = (await api.GetFromJsonAsync<JsonObject>("/api/v1/accounts?take=2"))!["items"]!.AsArray();
        async Task<Guid> Journal(string text) => (Guid)(await (await api.PostAsJsonAsync("/api/v1/journals", new { description = text, lines = new object[] { new { accountId = accounts[0]!["id"]!.ToString(), debit = 100 }, new { accountId = accounts[1]!["id"]!.ToString(), credit = 100 } } })).Content.ReadFromJsonAsync<JsonObject>())!["id"]!;
        async Task<string> Ask(Guid id) => (await (await api.PostAsync($"/api/v1/signatures?type=journals&id={id}&signer=Budi%20Santoso", null)).Content.ReadFromJsonAsync<JsonObject>())!["link"]!.ToString();

        var journal = await Journal("Sewa kantor");
        static string Local(string link) => link.StartsWith("http", StringComparison.Ordinal) ? new Uri(link).PathAndQuery : link;
        var path = Local(await Ask(journal));
        var signer = host.CreateClient(new() { AllowAutoRedirect = false });
        var page = await signer.GetStringAsync(path);
        Assert.Contains("Budi Santoso", page);
        Assert.Contains("Sewa kantor", page);
        Assert.Equal(HttpStatusCode.BadRequest, (await signer.PostAsync(path, new FormUrlEncodedContent(new Dictionary<string, string> { ["name"] = "Budi", ["decision"] = "sign" }))).StatusCode);
        var signed = await signer.PostAsync(path, new FormUrlEncodedContent(new Dictionary<string, string> { ["name"] = "Budi Santoso", ["image"] = "data:image/png;base64,iVBORw0KGgo=", ["decision"] = "sign" }));
        Assert.Equal(HttpStatusCode.Redirect, signed.StatusCode);
        Assert.Contains("Signed", await signer.GetStringAsync(path));

        // The document changes after the request: the link refuses to sign it.
        var other = await Journal("Listrik");
        var second = Local(await Ask(other));
        var d = (await api.GetFromJsonAsync<JsonObject>($"/api/v1/journals/{other}"))!;
        d["description"] = "Listrik dan air";
        foreach (var k in new[] { "id", "docNo", "status", "total", "isAuto", "sourceNo", "createdAt", "createdBy", "updatedAt", "updatedBy" }) d.Remove(k);
        Assert.True((await api.PutAsJsonAsync($"/api/v1/journals/{other}", d)).IsSuccessStatusCode);
        Assert.Contains("changed", await signer.GetStringAsync(second));
        await signer.PostAsync(second, new FormUrlEncodedContent(new Dictionary<string, string> { ["name"] = "Budi", ["image"] = "data:image/png;base64,iVBORw0KGgo=", ["decision"] = "sign" }));
        Assert.DoesNotContain("Signed", await signer.GetStringAsync(second));
        Assert.Equal(HttpStatusCode.NotFound, (await signer.GetAsync("/api/v1/sign/" + new string('0', 48))).StatusCode);
    }
}
