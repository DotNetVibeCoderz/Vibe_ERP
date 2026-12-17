using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using BagusErp.Abstractions;
using BagusErp.Crm;
using BagusErp.Kernel.Platform;

namespace BagusErp.Tests;

public sealed class MarketingFixture : ErpFixture
{
    public ConcurrentQueue<EmailMessage> Sent { get; } = [];
    private sealed class Fake(MarketingFixture f) : IEmailSender { public Task SendAsync(EmailMessage m, CancellationToken ct) { f.Sent.Enqueue(m); return Task.CompletedTask; } }
    protected override Dictionary<string, string?> Settings => new() { ["Workflows:AllowPrivateNetwork"] = "true" };
    protected override void Configure(IServiceCollection services) => services.AddSingleton<IEmailSender>(new Fake(this));
}

/// <summary>E-mail campaigns, leaving the newsletter, and WhatsApp.</summary>
public class MarketingTests(MarketingFixture erp) : IClassFixture<MarketingFixture>
{
    [Fact]
    public async Task A_campaign_reaches_only_those_who_accept_it_and_each_can_leave()
    {
        var yes = await erp.MasterAsync("partners", new { code = "MK-1", name = "Toko Sinar", isCustomer = true, email = "sinar@contoh.id", city = "Bandung", newsletter = true });
        await erp.MasterAsync("partners", new { code = "MK-2", name = "Toko Bulan", isCustomer = true, email = "bulan@contoh.id", city = "Bandung", newsletter = false });
        await erp.MasterAsync("partners", new { code = "MK-3", name = "Toko Surya", isCustomer = true, email = "surya@contoh.id", city = "Medan", newsletter = true });
        var c = await erp.PostAsync("campaigns", await erp.DraftAsync("campaigns", new { subject = "Promo Desember", body = "Diskon 10%", city = "Bandung" }));
        var mail = Assert.Single(erp.Sent);
        Assert.Equal(["sinar@contoh.id"], mail.To);
        var token = Uri.UnescapeDataString(mail.Text[(mail.Text.LastIndexOf("/unsubscribe/", StringComparison.Ordinal) + 13)..].Trim());
        var pages = erp.Services.GetRequiredService<MarketingPages>();
        await pages.UnsubscribeAsync(token, default);
        Assert.False((await erp.GetAsync("partners", yes))["newsletter"]!.GetValue<bool>());
        Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.NotFound>(await pages.UnsubscribeAsync(token + "x", default));
        Assert.Equal(1, (await erp.GetAsync("campaigns", c))["sent"]!.GetValue<int>());
    }

    [Fact]
    public async Task WhatsApp_goes_to_the_partner_number_through_the_connection()
    {
        using var web = new WebService { Answer = _ => (200, """{"messages":[{"id":"wamid.1"}]}""") };
        await erp.MasterAsync("connections", new { code = "whatsapp", name = "WhatsApp", baseUrl = web.Url + "v21.0/", auth = "Bearer", secret = "wa-token" });
        await erp.Run<ParameterService>(p => p.SetAsync("crm.whatsapp-phone-id", "123456"));
        var partner = await erp.MasterAsync("partners", new { code = "WA-1", name = "Bu Rina", phone = "0812-3456-7890" });
        var sent = await erp.As(erp.Admin, async sp => (WhatsAppSent)(await ((IErpFunction)sp.GetServices<IErpFunction>().OfType<WhatsAppFunction>().Single()).InvokeAsync(new WhatsAppMessage(partner, "Pesanan Anda sudah dikirim"), default))!);
        Assert.Equal(("6281234567890", "wamid.1"), (sent.To, sent.MessageId));
        var call = Assert.Single(web.Calls);
        Assert.Equal(("POST", "/v21.0/123456/messages", "Bearer wa-token"), (call.Method, call.Path, call.Authorization));
        Assert.Contains("\"to\":\"6281234567890\"", call.Body);
        Assert.Throws<BagusErp.Abstractions.ValidationException>(() => WhatsAppFunction.Number("12"));
    }
}

/// <summary>Answering a survey over the public link.</summary>
public class SurveyTests(HostFixture host) : IClassFixture<HostFixture>
{
    [Fact]
    public async Task Anyone_with_the_link_answers_and_wrong_answers_are_refused()
    {
        var api = host.CreateClient();
        api.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await host.TokenAsync());
        Assert.False((await api.PostAsJsonAsync("/api/v1/surveys", new { code = "SV-0", name = "Kosong" })).IsSuccessStatusCode);
        var made = (await (await api.PostAsJsonAsync("/api/v1/surveys", new { code = "SV-1", name = "Kepuasan pelanggan", lines = new object[] { new { question = "Nilai layanan kami", kind = "Rating" }, new { question = "Dari mana Anda tahu kami?", kind = "Choice", options = "Teman, Iklan" }, new { question = "Saran", kind = "Text" } } })).Content.ReadFromJsonAsync<JsonObject>())!;
        var link = made["link"]!.ToString();
        var path = link.StartsWith("http", StringComparison.Ordinal) ? new Uri(link).PathAndQuery : link;
        var guest = host.CreateClient();
        Assert.Contains("Nilai layanan kami", await guest.GetStringAsync(path));
        Assert.Equal(HttpStatusCode.BadRequest, (await guest.PostAsync(path, new FormUrlEncodedContent(new Dictionary<string, string> { ["q1"] = "9" }))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await guest.PostAsync(path, new FormUrlEncodedContent(new Dictionary<string, string> { ["q1"] = "5", ["q2"] = "Teman", ["q3"] = "<b>bagus</b>" }))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await guest.GetAsync(path[..^2] + "zz")).StatusCode);
        var answers = (await api.GetFromJsonAsync<JsonObject>("/api/v1/survey-responses"))!["items"]!.AsArray();
        var one = (await api.GetFromJsonAsync<JsonObject>($"/api/v1/survey-responses/{Assert.Single(answers)!["id"]}"))!;
        Assert.Contains("Teman", one["answers"]!.ToString());
    }
}
