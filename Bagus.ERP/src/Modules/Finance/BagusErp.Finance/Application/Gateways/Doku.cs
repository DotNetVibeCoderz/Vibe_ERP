using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;

namespace BagusErp.Finance.Application.Gateways;

/// <summary>
/// DOKU Checkout: virtual accounts, cards, QRIS, e-wallets and convenience stores. Payments:Doku:ClientId and SecretKey. The invoice number
/// is the first 30 characters of the token, the most DOKU allows with cards; a confirmation finds its request by them.
/// </summary>
public sealed class DokuGateway(IHttpClientFactory http, IConfiguration config, TimeProvider? clock = null) : GatewayBase(http, config, "Doku"), IPaymentGateway
{
    public string Code => "doku";
    private const string Target = "/checkout/v1/payment";
    private string Host => Production ? "https://api.doku.com" : "https://api-sandbox.doku.com";

    /// <summary>"HMACSHA256=" + base64 HMAC of the client id, request id, time, target and the base64 SHA-256 of the body.</summary>
    public static string Signature(string clientId, string requestId, string timestamp, string target, string body, string secret)
    {
        var digest = Convert.ToBase64String(SHA256.HashData(Utf8(body)));
        var component = $"Client-Id:{clientId}\nRequest-Id:{requestId}\nRequest-Timestamp:{timestamp}\nRequest-Target:{target}\nDigest:{digest}";
        return "HMACSHA256=" + Convert.ToBase64String(HMACSHA256.HashData(Utf8(secret), Utf8(component)));
    }

    public async Task<string?> CreateLinkAsync(PaymentLinkInfo info, CancellationToken ct)
    {
        RequireRupiah(info);
        var body = new JsonObject
        {
            ["order"] = new JsonObject { ["amount"] = Rupiah(info.Amount), ["invoice_number"] = info.Token![..30], ["callback_url"] = info.ReturnUrl, ["currency"] = "IDR" },
            ["payment"] = new JsonObject { ["payment_due_date"] = Settings.GetValue("ExpiryDays", 7) * 1440 },
            ["customer"] = new JsonObject { ["name"] = info.Customer, ["email"] = info.Email }
        }.ToJsonString();
        string clientId = Need("ClientId"), requestId = Guid.NewGuid().ToString(), timestamp = (clock ?? TimeProvider.System).GetUtcNow().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
        using var request = Json(HttpMethod.Post, Host + Target, body);
        request.Headers.Add("Client-Id", clientId);
        request.Headers.Add("Request-Id", requestId);
        request.Headers.Add("Request-Timestamp", timestamp);
        request.Headers.Add("Signature", Signature(clientId, requestId, timestamp, Target, body, Need("SecretKey")));
        return (await SendAsync(request, "DOKU", ct))["response"]?["payment"]?["url"]?.GetValue<string>();
    }

    /// <summary>DOKU signs its notification the same way, with the path of this server as the target.</summary>
    public async Task<GatewayPayment?> ReadCallbackAsync(HttpRequest request, CancellationToken ct)
    {
        if (Settings["ClientId"] is not { Length: > 0 } clientId || Settings["SecretKey"] is not { Length: > 0 } secret) return null;
        var body = await BodyAsync(request, ct);
        var h = request.Headers;
        if (!Same(h["Client-Id"].ToString(), clientId)) return null;
        var wanted = Signature(clientId, h["Request-Id"].ToString(), h["Request-Timestamp"].ToString(), request.PathBase + request.Path, body, secret);
        if (!Same(h["Signature"].ToString(), wanted)) return null;
        if (JsonNode.Parse(body) is not JsonObject o || o["order"]?["invoice_number"]?.ToString() is not { Length: > 0 } invoice) return null;
        var paid = o["transaction"]?["status"]?.ToString() == "SUCCESS";
        return new GatewayPayment(invoice, paid ? Number(o["order"]?["amount"]) ?? 0 : 0, h["Request-Id"].ToString());
    }
}
