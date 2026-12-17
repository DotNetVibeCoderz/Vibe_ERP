using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;

namespace BagusErp.Finance.Application.Gateways;

/// <summary>
/// Midtrans Snap: cards, virtual accounts, QRIS and e-wallets on one page. Payments:Midtrans:ServerKey, and SignatureKey for notifications
/// (a separate key since October 2026; it starts equal to the server key). PreviousSignatureKey is also accepted while keys are rotated.
/// </summary>
public sealed class MidtransGateway(IHttpClientFactory http, IConfiguration config) : GatewayBase(http, config, "Midtrans"), IPaymentGateway
{
    public string Code => "midtrans";
    private string Snap => Production ? "https://app.midtrans.com/snap/v1/transactions" : "https://app.sandbox.midtrans.com/snap/v1/transactions";

    public async Task<string?> CreateLinkAsync(PaymentLinkInfo info, CancellationToken ct)
    {
        RequireRupiah(info);
        var body = new JsonObject
        {
            ["transaction_details"] = new JsonObject { ["order_id"] = info.Token, ["gross_amount"] = Rupiah(info.Amount) },
            ["customer_details"] = new JsonObject { ["first_name"] = info.Customer.Length > 50 ? info.Customer[..50] : info.Customer, ["email"] = info.Email },
            ["item_details"] = new JsonArray(new JsonObject { ["id"] = info.Number, ["price"] = Rupiah(info.Amount), ["quantity"] = 1, ["name"] = (info.InvoiceNo.Length > 50 ? info.InvoiceNo[..50] : info.InvoiceNo) }),
            ["callbacks"] = new JsonObject { ["finish"] = info.ReturnUrl },
            ["expiry"] = new JsonObject { ["unit"] = "day", ["duration"] = Settings.GetValue("ExpiryDays", 7) }
        };
        using var request = Json(HttpMethod.Post, Snap, body.ToJsonString());
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", BasicAuth(Need("ServerKey")));
        var answer = await SendAsync(request, "Midtrans", ct);
        return answer["redirect_url"]?.GetValue<string>();
    }

    /// <summary>signature_key = SHA512(order_id + status_code + gross_amount + signature key), gross_amount exactly as received.</summary>
    public static string Signature(string orderId, string statusCode, string grossAmount, string serverKey) => Hex(SHA512.HashData(Utf8(orderId + statusCode + grossAmount + serverKey)));

    public async Task<GatewayPayment?> ReadCallbackAsync(HttpRequest request, CancellationToken ct)
    {
        var keys = new[] { Settings["SignatureKey"] ?? Settings["ServerKey"], Settings["PreviousSignatureKey"] }.OfType<string>().Where(k => k.Length > 0).ToArray();
        if (keys.Length == 0) return null;
        if (JsonNode.Parse(await BodyAsync(request, ct) is { Length: > 0 } b ? b : "null") is not JsonObject o) return null;
        string? order = o["order_id"]?.ToString(), status = o["status_code"]?.ToString(), gross = o["gross_amount"]?.ToString();
        if (order is null || status is null || gross is null || !keys.Any(k => Same(o["signature_key"]?.ToString(), Signature(order, status, gross, k)))) return null;
        var state = o["transaction_status"]?.ToString();
        // fraud_status is missing for some channels, such as convenience stores.
        var paid = state == "settlement" || state == "capture" && (o["fraud_status"]?.ToString() is null or "accept");
        return new GatewayPayment(order, paid ? Number(o["gross_amount"]) ?? 0 : 0, o["transaction_id"]?.ToString() ?? "");
    }
}
