using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;

namespace BagusErp.Finance.Application.Gateways;

/// <summary>Xendit invoices: virtual accounts, QRIS, e-wallets, retail outlets and cards. Payments:Xendit:SecretKey and CallbackToken.</summary>
public sealed class XenditGateway(IHttpClientFactory http, IConfiguration config) : GatewayBase(http, config, "Xendit"), IPaymentGateway
{
    public string Code => "xendit";

    public async Task<string?> CreateLinkAsync(PaymentLinkInfo info, CancellationToken ct)
    {
        RequireRupiah(info);
        var body = new JsonObject
        {
            ["external_id"] = info.Token, ["amount"] = Rupiah(info.Amount), ["currency"] = "IDR",
            ["description"] = $"{info.InvoiceNo} · {info.Number}",
            ["invoice_duration"] = Settings.GetValue("ExpiryDays", 7) * 86_400,
            ["customer"] = new JsonObject { ["given_names"] = info.Customer, ["email"] = info.Email },
            ["success_redirect_url"] = info.ReturnUrl, ["failure_redirect_url"] = info.ReturnUrl
        };
        using var request = Json(HttpMethod.Post, "https://api.xendit.co/v2/invoices", body.ToJsonString());
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", BasicAuth(Need("SecretKey")));
        return (await SendAsync(request, "Xendit", ct))["invoice_url"]?.GetValue<string>();
    }

    /// <summary>Xendit signs nothing; it sends the callback token of the account in x-callback-token.</summary>
    public async Task<GatewayPayment?> ReadCallbackAsync(HttpRequest request, CancellationToken ct)
    {
        if (Settings["CallbackToken"] is not { Length: >= 16 } token || !Same(request.Headers["x-callback-token"].ToString(), token)) return null;
        if (JsonNode.Parse(await BodyAsync(request, ct) is { Length: > 0 } b ? b : "null") is not JsonObject o || o["external_id"]?.ToString() is not { Length: > 0 } external) return null;
        var paid = o["status"]?.ToString() == "PAID"; // the callback knows PAID and EXPIRED
        return new GatewayPayment(external, paid ? Number(o["paid_amount"]) ?? Number(o["amount"]) ?? 0 : 0, o["id"]?.ToString() ?? "");
    }
}
