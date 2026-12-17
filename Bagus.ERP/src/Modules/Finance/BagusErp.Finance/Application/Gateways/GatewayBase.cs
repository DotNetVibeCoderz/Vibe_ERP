using System.Globalization;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using BagusErp.Abstractions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;

namespace BagusErp.Finance.Application.Gateways;

/// <summary>
/// Shared plumbing of the Indonesian payment services. Each reads its keys from <c>Payments:{Name}</c>, sandbox unless
/// <c>Production</c> is true, and uses the token of the payment request as its order number, so a confirmation finds its request.
/// A confirmation is believed only after its signature, token or a status call to the service says so.
/// </summary>
public abstract class GatewayBase(IHttpClientFactory http, IConfiguration config, string section)
{
    public const string Client = "payments";
    protected IConfigurationSection Settings { get; } = config.GetSection("Payments:" + section);
    protected bool Production => Settings.GetValue("Production", false);
    protected string Need(string key) => Settings[key] is { Length: > 0 } v ? v : throw new BusinessRuleException($"Set Payments:{section}:{key} to use this payment service.");
    protected HttpClient Http() { var c = http.CreateClient(Client); c.Timeout = TimeSpan.FromSeconds(30); return c; }
    /// <summary>Where the service sends its confirmations.</summary>
    protected string NotifyUrl(string code) => $"{(config["App:BaseUrl"] ?? throw new BusinessRuleException("Set App:BaseUrl so the payment service can reach this server.")).TrimEnd('/')}/api/v1/pay/callback/{code}";

    protected static void RequireRupiah(PaymentLinkInfo info)
    {
        if (!info.Currency.Equals("IDR", StringComparison.OrdinalIgnoreCase)) throw new BusinessRuleException("This payment service takes Rupiah only.");
        if (info.Token is not { Length: > 0 }) throw new BusinessRuleException("The payment request has no token yet.");
    }

    /// <summary>Rupiah have no cents at these services.</summary>
    protected static long Rupiah(decimal amount) => (long)Math.Round(amount, 0, MidpointRounding.AwayFromZero);

    protected static string Hex(byte[] hash) => Convert.ToHexStringLower(hash);
    protected static byte[] Utf8(string s) => Encoding.UTF8.GetBytes(s);
    public static bool Same(string? a, string? b) => a is not null && b is not null && a.Length == b.Length && CryptographicOperations.FixedTimeEquals(Utf8(a), Utf8(b));
    protected static string BasicAuth(string user) => Convert.ToBase64String(Utf8(user + ":"));

    protected static async Task<string> BodyAsync(HttpRequest request, CancellationToken ct)
    {
        request.EnableBuffering();
        using var reader = new StreamReader(request.Body, Encoding.UTF8, leaveOpen: true);
        var body = await reader.ReadToEndAsync(ct);
        request.Body.Position = 0;
        return body.Length > 100_000 ? "" : body;
    }

    protected static decimal? Number(JsonNode? n) => n switch
    {
        JsonValue v when v.TryGetValue<decimal>(out var d) => d,
        JsonValue v when v.TryGetValue<string>(out var s) && decimal.TryParse(s, NumberStyles.Number, CultureInfo.InvariantCulture, out var d) => d,
        _ => null
    };

    /// <summary>Sends JSON and returns the answer; a refusal of the service becomes a message the user can read.</summary>
    protected async Task<JsonNode> SendAsync(HttpRequestMessage request, string service, CancellationToken ct)
    {
        using var c = Http();
        using var response = await c.SendAsync(request, ct);
        var text = await response.Content.ReadAsStringAsync(ct);
        JsonNode? json = null;
        try { json = text.Length > 0 ? JsonNode.Parse(text) : null; } catch (System.Text.Json.JsonException) { }
        if (!response.IsSuccessStatusCode || json is null) throw new BusinessRuleException($"{service} refused the payment link ({(int)response.StatusCode}): {(text.Length > 200 ? text[..200] : text)}");
        return json;
    }

    protected static HttpRequestMessage Json(HttpMethod method, string url, string body)
    {
        var m = new HttpRequestMessage(method, url) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        m.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        m.Headers.Accept.Add(new("application/json"));
        return m;
    }
}
