using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using BagusErp.Abstractions;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Metadata;
using BagusErp.Kernel.Security;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using ValidationException = BagusErp.Abstractions.ValidationException;

namespace BagusErp.Kernel.Extending;

public enum ConnectionAuth { None, Bearer, Basic, Header, ClientCredentials }

/// <summary>An outside service that workflows may call. Requests stay below the base address, so this list is also the list of allowed hosts.</summary>
[ErpType("connections", "Connections", Icon = "Cable")]
public sealed class Connection : MasterEntity
{
    public const string Use = "platform.connections.read";
    [Field("Base address", Order = 1, List = true, Required = true), MaxLength(1000)] public string BaseUrl { get; set; } = "";
    [Field("Sign-in", Order = 2, List = true)] public ConnectionAuth Auth { get; set; }
    /// <summary>User name, header name or client id.</summary>
    [Field("User name, header name or client id", Order = 3), MaxLength(256)] public string? Account { get; set; }
    [Field("Secret", Order = 4, Permission = "platform.connections.update"), MaxLength(8000)] public string? Secret { get; set; }
    [Field("Token address (client credentials)", Order = 5), MaxLength(1000)] public string? TokenUrl { get; set; }
    [Field("Scope (client credentials)", Order = 6), MaxLength(1000)] public string? Scope { get; set; }
}

public sealed class SecretProtector(IDataProtectionProvider protection)
{
    private const string Mark = "enc:";
    private readonly IDataProtector _p = protection.CreateProtector("BagusErp.Connections.v1");
    public string? Protect(string? secret) => string.IsNullOrEmpty(secret) || secret.StartsWith(Mark) ? secret : Mark + _p.Protect(secret);
    public string Reveal(string? value)
    {
        if (value is null || !value.StartsWith(Mark)) return "";
        try { return _p.Unprotect(value[Mark.Length..]); }
        catch (System.Security.Cryptography.CryptographicException) { throw new BusinessRuleException("The secret of the connection can no longer be read. Enter it again."); }
    }
}

public sealed class ConnectionRule(ErpDbContext db, SecretProtector secrets) : IRecordRule
{
    public Task CheckAsync(AuditableEntity record, CancellationToken ct)
    {
        var c = (Connection)record;
        c.BaseUrl = c.BaseUrl.Trim().TrimEnd('/') + "/";
        CheckUrl(c.BaseUrl);
        if (c.Auth == ConnectionAuth.ClientCredentials) CheckUrl(c.TokenUrl ?? "");
        if (c.Auth is ConnectionAuth.Basic or ConnectionAuth.Header or ConnectionAuth.ClientCredentials && string.IsNullOrWhiteSpace(c.Account)) throw new ValidationException("Enter the user name, header name or client id.");
        if (c.Auth != ConnectionAuth.None && string.IsNullOrEmpty(c.Secret)) throw new ValidationException("Enter the secret.");
        // Somebody who may change a connection but not read its secret must not be able to have it sent to another server.
        var e = db.Entry(c);
        if (e.State == EntityState.Modified && c.Secret is not null && c.Secret == e.Property(x => x.Secret).OriginalValue && (Server(c.BaseUrl) != Server(e.Property(x => x.BaseUrl).OriginalValue) || Server(c.TokenUrl) != Server(e.Property(x => x.TokenUrl).OriginalValue)))
            throw new ValidationException("The address leads to another server. Enter the secret again.");
        c.Secret = secrets.Protect(c.Secret);
        return Task.CompletedTask;
    }

    private static string? Server(string? url) => Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.GetLeftPart(UriPartial.Authority) : null;

    private static void CheckUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme is not ("https" or "http") || u.UserInfo.Length > 0 || u.Query.Length > 0) throw new ValidationException($"'{url}' is not a complete https address.");
    }
}

/// <summary>Calls connections. Plain http and private addresses are refused unless Workflows:AllowPrivateNetwork is on.</summary>
public sealed class ConnectionClient(ErpScopeFactory scopes, SecretProtector secrets, IMemoryCache cache, Microsoft.Extensions.Configuration.IConfiguration config) : IDisposable
{
    private const int MaxBody = 2 * 1024 * 1024;
    private readonly bool _private = bool.TryParse(config["Workflows:AllowPrivateNetwork"], out var p) && p;
    private HttpClient? _http;

    private HttpClient Http => _http ??= new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false, PooledConnectionLifetime = TimeSpan.FromMinutes(5), ConnectTimeout = TimeSpan.FromSeconds(10),
        // Checked here and not by name, so a name that changes its address cannot get around it.
        ConnectCallback = async (c, ct) =>
        {
            var addresses = await Dns.GetHostAddressesAsync(c.DnsEndPoint.Host, ct);
            if (!_private && addresses.FirstOrDefault(a => !IsPublic(a)) is not null) throw new BusinessRuleException($"{c.DnsEndPoint.Host} is not a public address.");
            var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try { await socket.ConnectAsync(addresses, c.DnsEndPoint.Port, ct); return new NetworkStream(socket, true); }
            catch { socket.Dispose(); throw; }
        }
    }) { Timeout = TimeSpan.FromSeconds(60) };

    public static bool IsPublic(IPAddress a)
    {
        if (a.IsIPv4MappedToIPv6) a = a.MapToIPv4();
        if (IPAddress.IsLoopback(a) || a.Equals(IPAddress.Any) || a.Equals(IPAddress.IPv6Any)) return false;
        var b = a.GetAddressBytes();
        if (a.AddressFamily == AddressFamily.InterNetworkV6) return !(a.IsIPv6LinkLocal || a.IsIPv6SiteLocal || a.IsIPv6UniqueLocal || a.IsIPv6Multicast || b[0] == 0x00 && b[1] is 0x64 or 0x00 || b[0] == 0x20 && b[1] == 0x02);
        return !(b[0] is 0 or 10 or 127 or >= 224 || b[0] == 100 && b[1] is >= 64 and < 128 || b[0] == 169 && b[1] == 254 || b[0] == 172 && b[1] is >= 16 and < 32 || b[0] == 192 && (b[1] == 168 || b[1] == 0 && b[2] == 0) || b[0] == 198 && b[1] is 18 or 19);
    }

    /// <summary>Sends the request and returns status and body. Anything but success is an error.</summary>
    public async Task<JsonObject> SendAsync(ErpContext who, string code, string method, string path, JsonNode? body, JsonObject? query, string key, CancellationToken ct)
    {
        who.Require(Connection.Use);
        Connection c;
        await using (var scope = scopes.Create(who))
            c = await scope.ServiceProvider.GetRequiredService<ErpDbContext>().Set<Connection>().AsNoTracking().FirstOrDefaultAsync(x => x.Code == code && x.Active, ct) ?? throw new NotFoundException($"Unknown connection '{code}'.");
        var root = new Uri(c.BaseUrl);
        path = path.TrimStart('/');
        // Same origin and below the base path: neither ".." nor a complete address may lead somewhere else.
        if (path.Contains('\\') || Uri.UnescapeDataString(path.Split('?')[0]).Split('/', '\\').Contains("..") || !Uri.TryCreate(root, path, out var url) || Uri.TryCreate(path, UriKind.Absolute, out _) || Uri.Compare(url, root, UriComponents.SchemeAndServer, UriFormat.Unescaped, StringComparison.OrdinalIgnoreCase) != 0 || !url.AbsolutePath.StartsWith(root.AbsolutePath, StringComparison.Ordinal)) throw new ValidationException("The path must stay below the base address of the connection.");
        if (query is { Count: > 0 }) url = new Uri(url + (url.Query.Length > 0 ? "&" : "?") + string.Join('&', query.Where(q => q.Value is not null).Select(q => Uri.EscapeDataString(q.Key) + "=" + Uri.EscapeDataString(q.Value!.ToString()))));
        CheckScheme(url);
        using var request = new HttpRequestMessage(new HttpMethod(method), url);
        if (body is not null && method != "GET") request.Content = body is JsonValue v && v.GetValueKind() == JsonValueKind.String ? new StringContent(v.ToString(), Encoding.UTF8, "text/plain") : new StringContent(body.ToJsonString(RecordBinder.Json), Encoding.UTF8, "application/json");
        request.Headers.Accept.Add(new("application/json"));
        request.Headers.TryAddWithoutValidation("Idempotency-Key", key); // the same when the call is repeated
        switch (c.Auth)
        {
            case ConnectionAuth.Bearer: request.Headers.Authorization = new("Bearer", secrets.Reveal(c.Secret)); break;
            case ConnectionAuth.Basic: request.Headers.Authorization = new("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{c.Account}:{secrets.Reveal(c.Secret)}"))); break;
            case ConnectionAuth.Header: request.Headers.TryAddWithoutValidation(c.Account!, secrets.Reveal(c.Secret)); break;
            case ConnectionAuth.ClientCredentials: request.Headers.Authorization = new("Bearer", await TokenAsync(c, ct)); break;
        }
        var (status, text) = await ReadAsync(request, ct);
        if (status is < 200 or > 299) throw new BusinessRuleException($"{url.Host} answered {status}: {(text.Length > 300 ? text[..300] : text)}");
        var result = new JsonObject { ["status"] = status };
        JsonNode? json = null;
        try { json = text.Length > 0 ? JsonNode.Parse(text) : null; } catch (JsonException) { result["text"] = text; }
        if (json is JsonObject o) foreach (var (k, x) in o) result.TryAdd(k, x?.DeepClone());
        else if (json is JsonArray a) (result["items"], result["count"]) = (a.DeepClone(), a.Count);
        else if (json is not null) result["value"] = json.DeepClone();
        return result;
    }

    private void CheckScheme(Uri url) { if (url.Scheme != Uri.UriSchemeHttps && !_private) throw new BusinessRuleException("The address of a connection must use https."); }

    private async Task<string> TokenAsync(Connection c, CancellationToken ct)
    {
        var key = $"connection-token:{c.Id}:{c.Version}";
        if (cache.TryGetValue<string>(key, out var token)) return token!;
        var url = new Uri(c.TokenUrl!);
        CheckScheme(url);
        using var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["grant_type"] = "client_credentials", ["client_id"] = c.Account!, ["client_secret"] = secrets.Reveal(c.Secret), ["scope"] = c.Scope ?? "" }.Where(p => p.Value.Length > 0))
        };
        var (status, text) = await ReadAsync(request, ct);
        try
        {
            if (status == 200 && JsonNode.Parse(text) is JsonObject o && o["access_token"]?.ToString() is { Length: > 0 } t)
            {
                cache.Set(key, t, TimeSpan.FromSeconds(Math.Max(30, (int.TryParse(o["expires_in"]?.ToString(), out var s) ? s : 300) - 60)));
                return t;
            }
        }
        catch (JsonException) { }
        throw new BusinessRuleException($"{url.Host} gave no token ({status}).");
    }

    private async Task<(int Status, string Text)> ReadAsync(HttpRequestMessage request, CancellationToken ct)
    {
        using var r = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        await using var s = await r.Content.ReadAsStreamAsync(ct);
        using var m = new MemoryStream();
        var buffer = new byte[16384];
        for (int n; (n = await s.ReadAsync(buffer, ct)) > 0;) { m.Write(buffer, 0, n); if (m.Length > MaxBody) throw new BusinessRuleException("The answer is larger than 2 MB."); }
        return ((int)r.StatusCode, Encoding.UTF8.GetString(m.ToArray()));
    }

    public void Dispose() => _http?.Dispose();
}
