using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;

namespace BagusErp.Finance.Application.Gateways;

/// <summary>
/// iPaymu: virtual accounts, QRIS, retail and cards, much used by small businesses. Payments:Ipaymu:Va and ApiKey. Its notification is not
/// signed in a way that is easy to get wrong (PHP JSON of sorted fields), so the transaction is asked back from iPaymu before anything is booked.
/// </summary>
public sealed class IpaymuGateway(IHttpClientFactory http, IConfiguration config, TimeProvider? clock = null) : GatewayBase(http, config, "Ipaymu"), IPaymentGateway
{
    public string Code => "ipaymu";
    private string Host => Production ? "https://my.ipaymu.com" : "https://sandbox.ipaymu.com";

    /// <summary>HMAC-SHA256 with the API key of "POST:{va}:{sha256 of the body}:{api key}".</summary>
    public static string Signature(string va, string body, string apiKey) => Hex(HMACSHA256.HashData(Utf8(apiKey), Utf8($"POST:{va}:{Hex(SHA256.HashData(Utf8(body)))}:{apiKey}")));

    private async Task<JsonNode> PostAsync(string path, JsonObject json, CancellationToken ct)
    {
        string va = Need("Va"), key = Need("ApiKey"), body = json.ToJsonString();
        using var request = Json(HttpMethod.Post, Host + path, body);
        request.Headers.Add("va", va);
        request.Headers.Add("signature", Signature(va, body, key));
        request.Headers.Add("timestamp", (clock ?? TimeProvider.System).GetUtcNow().ToOffset(TimeSpan.FromHours(7)).ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture));
        return await SendAsync(request, "iPaymu", ct);
    }

    public async Task<string?> CreateLinkAsync(PaymentLinkInfo info, CancellationToken ct)
    {
        RequireRupiah(info);
        var answer = await PostAsync("/api/v2/payment", new JsonObject
        {
            ["product"] = new JsonArray($"{info.InvoiceNo} {info.Number}"), ["qty"] = new JsonArray("1"), ["price"] = new JsonArray(Rupiah(info.Amount).ToString(CultureInfo.InvariantCulture)),
            ["returnUrl"] = info.ReturnUrl, ["cancelUrl"] = info.ReturnUrl, ["notifyUrl"] = NotifyUrl(Code), ["referenceId"] = info.Token,
            ["buyerName"] = info.Customer, ["buyerEmail"] = info.Email
        }, ct);
        return answer["Data"]?["Url"]?.GetValue<string>();
    }

    public async Task<GatewayPayment?> ReadCallbackAsync(HttpRequest request, CancellationToken ct)
    {
        if (Settings["Va"] is not { Length: > 0 } || Settings["ApiKey"] is not { Length: > 0 } || !request.HasFormContentType) return null;
        var f = await request.ReadFormAsync(ct);
        if (!long.TryParse(f["trx_id"].ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out var trx)) return null;
        // The notification is a hint; the answer of iPaymu itself decides.
        JsonNode answer;
        try { answer = await PostAsync("/api/v2/transaction", new JsonObject { ["transactionId"] = trx, ["account"] = Settings["Va"] }, ct); }
        catch (BagusErp.Abstractions.BusinessRuleException) { return null; }
        var data = answer["Data"];
        if (data?["ReferenceId"]?.ToString() is not { Length: > 0 } reference) return null;
        var paid = Number(data["Status"]) is 1 or 6 or 7; // berhasil, and the settled variants
        return new GatewayPayment(reference, paid ? Number(data["Amount"]) ?? 0 : 0, trx.ToString(CultureInfo.InvariantCulture));
    }
}
