using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;

namespace BagusErp.Finance.Application.Gateways;

/// <summary>
/// Duitku POP: virtual accounts, QRIS, e-wallets and retail. Payments:Duitku:MerchantCode and ApiKey. Signatures are HMAC-SHA256 version 2;
/// Duitku retired MD5 and plain SHA-256 in April 2026.
/// </summary>
public sealed class DuitkuGateway(IHttpClientFactory http, IConfiguration config, TimeProvider? clock = null) : GatewayBase(http, config, "Duitku"), IPaymentGateway
{
    public string Code => "duitku";
    private string Url => Production ? "https://api-prod.duitku.com/api/merchant/createInvoice" : "https://api-sandbox.duitku.com/api/merchant/createInvoice";

    private static string Hmac(string apiKey, string message) => Hex(HMACSHA256.HashData(Utf8(apiKey), Utf8(message)));
    /// <summary>Version 2: HMAC of merchant code, timestamp and the SHA-256 of the body.</summary>
    public static string HeaderSignature(string merchant, string timestamp, string body, string apiKey) => Hmac(apiKey, merchant + timestamp + Hex(SHA256.HashData(Utf8(body))));
    /// <summary>Version 2 callback: HMAC of merchant code, amount, order id, reference, payment code, result code and publisher order id, as received.</summary>
    public static string CallbackSignature(string merchant, string amount, string orderId, string reference, string paymentCode, string resultCode, string publisherOrderId, string apiKey) =>
        Hmac(apiKey, merchant + amount + orderId + reference + paymentCode + resultCode + publisherOrderId);

    public async Task<string?> CreateLinkAsync(PaymentLinkInfo info, CancellationToken ct)
    {
        RequireRupiah(info);
        string merchant = Need("MerchantCode"), key = Need("ApiKey"), timestamp = (clock ?? TimeProvider.System).GetUtcNow().ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture);
        var body = new JsonObject
        {
            ["paymentAmount"] = Rupiah(info.Amount), ["merchantOrderId"] = info.Token, ["productDetails"] = $"{info.InvoiceNo} {info.Number}",
            ["email"] = info.Email ?? "", ["customerVaName"] = info.Customer.Length > 20 ? info.Customer[..20] : info.Customer,
            ["callbackUrl"] = NotifyUrl(Code), ["returnUrl"] = info.ReturnUrl, ["expiryPeriod"] = Settings.GetValue("ExpiryDays", 7) * 1440
        };
        var text = body.ToJsonString();
        using var request = Json(HttpMethod.Post, Url, text);
        request.Headers.Add("x-duitku-signature", HeaderSignature(merchant, timestamp, text, key));
        request.Headers.Add("x-duitku-signature-version", "2");
        request.Headers.Add("x-duitku-timestamp", timestamp);
        request.Headers.Add("x-duitku-merchantcode", merchant);
        var answer = await SendAsync(request, "Duitku", ct);
        return answer["statusCode"]?.ToString() == "00" ? answer["paymentUrl"]?.GetValue<string>() : throw new BagusErp.Abstractions.BusinessRuleException($"Duitku refused the payment link: {answer["statusMessage"]}");
    }

    public async Task<GatewayPayment?> ReadCallbackAsync(HttpRequest request, CancellationToken ct)
    {
        if (Settings["MerchantCode"] is not { Length: > 0 } merchant || Settings["ApiKey"] is not { Length: > 0 } key || !request.HasFormContentType) return null;
        var f = await request.ReadFormAsync(ct);
        string amount = f["amount"].ToString(), order = f["merchantOrderId"].ToString(), result = f["resultCode"].ToString();
        var wanted = CallbackSignature(merchant, amount, order, f["reference"].ToString(), f["paymentCode"].ToString(), result, f["publisherOrderId"].ToString(), key);
        if (f["merchantCode"].ToString() != merchant || order.Length == 0 || !Same(f["signature"].ToString(), wanted)) return null;
        var paid = result == "00" && decimal.TryParse(amount, NumberStyles.Number, CultureInfo.InvariantCulture, out var value) ? value : 0;
        return new GatewayPayment(order, paid, f["reference"].ToString());
    }
}
