using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using BagusErp.Abstractions;
using BagusErp.Finance.Application;
using BagusErp.Finance.Application.Gateways;
using BagusErp.Finance.Contracts;
using BagusErp.Finance.Domain;
using BagusErp.Kernel.Data;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace BagusErp.Tests;

/// <summary>Answers like the five payment services and remembers what it was sent.</summary>
public sealed class FakePaymentServices : HttpMessageHandler
{
    public ConcurrentQueue<(HttpRequestMessage Request, string Body)> Calls { get; } = [];
    public int IpaymuStatus { get; set; } = 1;
    public string? IpaymuReference { get; set; }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
        Calls.Enqueue((request, body));
        var path = request.RequestUri!.AbsolutePath;
        var json = path switch
        {
            "/snap/v1/transactions" => """{"token":"snap-1","redirect_url":"https://app.sandbox.midtrans.com/snap/v4/redirection/snap-1"}""",
            "/v2/invoices" => """{"id":"inv-1","invoice_url":"https://checkout-staging.xendit.co/web/inv-1","status":"PENDING"}""",
            "/checkout/v1/payment" => """{"message":["SUCCESS"],"response":{"payment":{"url":"https://sandbox.doku.com/checkout/link/doku-1"}}}""",
            "/api/merchant/createInvoice" => """{"merchantCode":"DS1","reference":"DS1-REF","paymentUrl":"https://sandbox.duitku.com/topup/v2/x","statusCode":"00","statusMessage":"SUCCESS"}""",
            "/api/v2/payment" => """{"Status":200,"Success":true,"Data":{"SessionID":"sid-1","Url":"https://sandbox.ipaymu.com/payment/sid-1"}}""",
            "/api/v2/transaction" => $$$"""{"Status":200,"Data":{"TransactionId":4242,"Status":{{{IpaymuStatus}}},"Amount":500000,"ReferenceId":"{{{IpaymuReference}}}"}}""",
            _ => null
        };
        return json is null ? new HttpResponseMessage(HttpStatusCode.NotFound) : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    }

    public (HttpRequestMessage Request, string Body) Last(string path) => Calls.Last(c => c.Request.RequestUri!.AbsolutePath == path);
}

public sealed class GatewayFixture : ErpFixture
{
    public FakePaymentServices Services2 { get; } = new();
    protected override Dictionary<string, string?> Settings => new()
    {
        ["App:BaseUrl"] = "https://erp.contoh.example",
        ["Payments:Midtrans:ServerKey"] = "SB-Mid-server-uji",
        ["Payments:Xendit:SecretKey"] = "xnd_development_uji", ["Payments:Xendit:CallbackToken"] = "token-panggilan-xendit-uji",
        ["Payments:Doku:ClientId"] = "BRN-0001-0001", ["Payments:Doku:SecretKey"] = "SK-doku-uji",
        ["Payments:Duitku:MerchantCode"] = "DS0001", ["Payments:Duitku:ApiKey"] = "kunci-duitku-uji",
        ["Payments:Ipaymu:Va"] = "0000001234567890", ["Payments:Ipaymu:ApiKey"] = "SANDBOX-ipaymu-uji"
    };
    protected override void Configure(IServiceCollection services) => services.AddHttpClient(GatewayBase.Client).ConfigurePrimaryHttpMessageHandler(() => Services2);
}

/// <summary>Midtrans, Xendit, DOKU, Duitku and iPaymu, against a fake of each service.</summary>
public class GatewayTests(GatewayFixture erp) : IClassFixture<GatewayFixture>
{
    private FakePaymentServices Fake => erp.Services2;

    /// <summary>A posted payment request of Rp500.000 for a new invoice, through the given service. Returns its link and token.</summary>
    private async Task<(Guid Id, string Link, string Token)> RequestAsync(string gateway)
    {
        var bank = await erp.As(erp.Admin, sp => sp.GetRequiredService<ErpDbContext>().Set<Account>().Where(a => a.Code == "1120").Select(a => a.Id).FirstAsync());
        var invoice = await erp.PostAsync("sales-invoices", await erp.DraftAsync("sales-invoices", new { partnerId = erp.Customer, lines = new[] { new { description = "Jasa", qty = 1, unitPrice = 500_000, taxCode = (string?)null } } }));
        var item = await erp.Run<ISubledger, Guid?>(s => s.FindAsync("sales-invoices", invoice));
        var request = await erp.PostAsync("payment-requests", await erp.DraftAsync("payment-requests", new { openItemId = item, accountId = bank, amount = 500_000, gateway }));
        var token = await erp.As(erp.Admin, sp => sp.GetRequiredService<ErpDbContext>().Set<PaymentRequest>().Where(r => r.Id == request).Select(r => r.Token!).FirstAsync());
        return (request, (await erp.GetAsync("payment-requests", request))["link"]!.ToString(), token);
    }

    private static DefaultHttpContext Http(string body, string contentType = "application/json", string path = "/api/v1/pay/callback/x")
    {
        var http = new DefaultHttpContext();
        http.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(body));
        http.Request.ContentType = contentType;
        http.Request.Path = path;
        return http;
    }

    private async Task<(int Status, string? Receipt)> CallbackAsync(string gateway, DefaultHttpContext http)
    {
        var result = await erp.Services.GetRequiredService<PaymentLinks>().CallbackAsync(gateway, http.Request, default);
        var status = (result as IStatusCodeHttpResult)?.StatusCode ?? 0;
        var receipt = (result as IValueHttpResult)?.Value is { } v ? v.GetType().GetProperty("receipt")!.GetValue(v) as string : null;
        return (status, receipt);
    }

    private async Task<bool> PaidAsync(Guid request) => (await erp.GetAsync("payment-requests", request))["paymentNo"] is { } r && r.ToString().Length > 0;

    [Fact]
    public async Task Midtrans_link_and_a_signed_settlement()
    {
        var (id, link, token) = await RequestAsync("midtrans");
        Assert.Equal("https://app.sandbox.midtrans.com/snap/v4/redirection/snap-1", link);
        var (sent, body) = Fake.Last("/snap/v1/transactions");
        Assert.Equal(("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes("SB-Mid-server-uji:"))), (sent.Headers.Authorization!.Scheme, sent.Headers.Authorization.Parameter));
        Assert.Equal((token, 500000L), (JsonNode.Parse(body)!["transaction_details"]!["order_id"]!.ToString(), JsonNode.Parse(body)!["transaction_details"]!["gross_amount"]!.GetValue<long>()));

        string Note(string state, string? signature = null) => new JsonObject
        {
            ["order_id"] = token, ["status_code"] = state == "settlement" ? "200" : "201", ["gross_amount"] = "500000.00", ["transaction_status"] = state, ["transaction_id"] = "mt-1",
            ["signature_key"] = signature ?? MidtransGateway.Signature(token, state == "settlement" ? "200" : "201", "500000.00", "SB-Mid-server-uji")
        }.ToJsonString();
        Assert.Equal(401, (await CallbackAsync("midtrans", Http(Note("settlement", new string('a', 128))))).Status);
        Assert.Equal((200, null), await CallbackAsync("midtrans", Http(Note("pending"))));
        Assert.False(await PaidAsync(id));
        var (status, receipt) = await CallbackAsync("midtrans", Http(Note("settlement")));
        Assert.Equal(200, status);
        Assert.Equal(receipt, (await CallbackAsync("midtrans", Http(Note("settlement")))).Receipt); // repeated: the same receipt
        Assert.True(await PaidAsync(id));
    }

    [Fact]
    public async Task Xendit_link_and_a_callback_with_its_token()
    {
        var (id, link, token) = await RequestAsync("xendit");
        Assert.Equal("https://checkout-staging.xendit.co/web/inv-1", link);
        var (_, body) = Fake.Last("/v2/invoices");
        Assert.Equal(token, JsonNode.Parse(body)!["external_id"]!.ToString());
        var paid = new JsonObject { ["id"] = "inv-1", ["external_id"] = token, ["status"] = "PAID", ["amount"] = 500000, ["paid_amount"] = 500000 }.ToJsonString();
        var wrong = Http(paid); wrong.Request.Headers["x-callback-token"] = "bukan-token-yang-benar-sama-sekali";
        Assert.Equal(401, (await CallbackAsync("xendit", wrong)).Status);
        var right = Http(paid); right.Request.Headers["x-callback-token"] = "token-panggilan-xendit-uji";
        Assert.Equal(200, (await CallbackAsync("xendit", right)).Status);
        Assert.True(await PaidAsync(id));
    }

    [Fact]
    public async Task Doku_link_signed_and_a_signed_notification()
    {
        var (id, link, token) = await RequestAsync("doku");
        Assert.Equal("https://sandbox.doku.com/checkout/link/doku-1", link);
        var (sent, body) = Fake.Last("/checkout/v1/payment");
        string H(string name) => sent.Headers.GetValues(name).Single();
        Assert.Equal(DokuGateway.Signature("BRN-0001-0001", H("Request-Id"), H("Request-Timestamp"), "/checkout/v1/payment", body, "SK-doku-uji"), H("Signature"));
        Assert.Equal(token[..30], JsonNode.Parse(body)!["order"]!["invoice_number"]!.ToString());

        const string path = "/api/v1/pay/callback/doku";
        var note = new JsonObject { ["order"] = new JsonObject { ["invoice_number"] = token[..30], ["amount"] = 500000 }, ["transaction"] = new JsonObject { ["status"] = "SUCCESS" } }.ToJsonString();
        DefaultHttpContext Signed(string text, string secret)
        {
            var http = Http(text, path: path);
            (http.Request.Headers["Client-Id"], http.Request.Headers["Request-Id"], http.Request.Headers["Request-Timestamp"]) = ("BRN-0001-0001", "req-9", "2026-12-18T01:00:00Z");
            http.Request.Headers["Signature"] = DokuGateway.Signature("BRN-0001-0001", "req-9", "2026-12-18T01:00:00Z", path, text, secret);
            return http;
        }
        Assert.Equal(401, (await CallbackAsync("doku", Signed(note, "kunci-lain"))).Status);
        var tampered = Signed(note, "SK-doku-uji"); tampered.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(note.Replace("500000", "5000000")));
        Assert.Equal(401, (await CallbackAsync("doku", tampered)).Status);
        Assert.Equal(200, (await CallbackAsync("doku", Signed(note, "SK-doku-uji"))).Status);
        Assert.True(await PaidAsync(id));
    }

    [Fact]
    public async Task Duitku_link_and_a_signed_form_callback()
    {
        var (id, link, token) = await RequestAsync("duitku");
        Assert.Equal("https://sandbox.duitku.com/topup/v2/x", link);
        var (sent, body) = Fake.Last("/api/merchant/createInvoice");
        var stamp = sent.Headers.GetValues("x-duitku-timestamp").Single();
        Assert.Equal(DuitkuGateway.HeaderSignature("DS0001", stamp, body, "kunci-duitku-uji"), sent.Headers.GetValues("x-duitku-signature").Single());
        Assert.Equal("2", sent.Headers.GetValues("x-duitku-signature-version").Single());
        Assert.Equal("https://erp.contoh.example/api/v1/pay/callback/duitku", JsonNode.Parse(body)!["callbackUrl"]!.ToString());
        string Form(string result, string signature) => $"merchantCode=DS0001&amount=500000&merchantOrderId={token}&paymentCode=SP&resultCode={result}&reference=DS1-REF&publisherOrderId=PUB-1&signature={signature}";
        string Sign(string result) => DuitkuGateway.CallbackSignature("DS0001", "500000", token, "DS1-REF", "SP", result, "PUB-1", "kunci-duitku-uji");
        const string form = "application/x-www-form-urlencoded";
        Assert.Equal(401, (await CallbackAsync("duitku", Http(Form("00", new string('0', 64)), form))).Status);
        Assert.Equal(401, (await CallbackAsync("duitku", Http(Form("00", Sign("01")), form))).Status); // a failed payment's signature cannot mark it paid
        Assert.Equal((200, null), await CallbackAsync("duitku", Http(Form("01", Sign("01")), form)));
        Assert.Equal(200, (await CallbackAsync("duitku", Http(Form("00", Sign("00")), form))).Status);
        Assert.True(await PaidAsync(id));
    }

    [Fact]
    public async Task Ipaymu_link_and_a_notification_checked_with_ipaymu()
    {
        var (id, link, token) = await RequestAsync("ipaymu");
        Assert.Equal("https://sandbox.ipaymu.com/payment/sid-1", link);
        var (sent, body) = Fake.Last("/api/v2/payment");
        Assert.Equal(IpaymuGateway.Signature("0000001234567890", body, "SANDBOX-ipaymu-uji"), sent.Headers.GetValues("signature").Single());
        Assert.Equal(token, JsonNode.Parse(body)!["referenceId"]!.ToString());
        const string form = "application/x-www-form-urlencoded";
        // The notification claims a payment, but iPaymu answers that it is still pending: nothing is booked.
        (Fake.IpaymuReference, Fake.IpaymuStatus) = (token, 0);
        Assert.Equal((200, null), await CallbackAsync("ipaymu", Http($"trx_id=4242&status=berhasil&status_code=1&reference_id={token}", form)));
        Assert.False(await PaidAsync(id));
        Fake.IpaymuStatus = 1;
        Assert.Equal(200, (await CallbackAsync("ipaymu", Http($"trx_id=4242&status=berhasil&status_code=1&reference_id={token}", form))).Status);
        Assert.True(await PaidAsync(id));
        Assert.Equal(401, (await CallbackAsync("ipaymu", Http("trx_id=abc", form))).Status);
    }

    [Fact]
    public async Task Only_rupiah_and_only_configured_services()
    {
        await Assert.ThrowsAsync<ValidationException>(() => RequestAsync("paypal"));
        Assert.Equal(["doku", "duitku", "ipaymu", "midtrans", "signed", "xendit"], erp.Services.GetServices<IPaymentGateway>().Select(g => g.Code).Order());
        // SHA-512 of "a2001.00k", the formula of the Midtrans documentation.
        Assert.Equal(Convert.ToHexStringLower(System.Security.Cryptography.SHA512.HashData(Encoding.UTF8.GetBytes("a2001.00k"))), MidtransGateway.Signature("a", "200", "1.00", "k"));
    }
}
