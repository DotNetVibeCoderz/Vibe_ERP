using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace BagusAppGen.Ai;

/// <summary>Internet search and web pages. Pages are read only from public addresses, so a page cannot make the assistant call services in the local network.</summary>
public sealed partial class Web : IDisposable
{
    private const int MaxPage = 3_000_000, MaxText = 20_000;
    [GeneratedRegex(@"<(script|style|noscript|svg|template|head)\b[^>]*>.*?</\1\s*>|<!--.*?-->", RegexOptions.Singleline | RegexOptions.IgnoreCase, 2000)] private static partial Regex Hidden();
    [GeneratedRegex(@"</?(p|div|li|tr|h[1-6]|br|section|article|pre|table|ul|ol)\b[^>]*>", RegexOptions.IgnoreCase, 2000)] private static partial Regex Block();
    [GeneratedRegex("<[^>]+>", RegexOptions.None, 2000)] private static partial Regex Tag();
    [GeneratedRegex(@"[ \t\f\v\u00a0]+")] private static partial Regex Blank();
    [GeneratedRegex(@"\s*\n\s*(\n\s*)*")] private static partial Regex Lines();
    [GeneratedRegex(@"<title[^>]*>(.*?)</title>", RegexOptions.Singleline | RegexOptions.IgnoreCase, 1000)] private static partial Regex Title();

    private readonly HttpClient _public, _api = new() { Timeout = TimeSpan.FromSeconds(40) };

    public Web()
    {
        _public = new(new SocketsHttpHandler { ConnectCallback = ConnectAsync, AutomaticDecompression = DecompressionMethods.All, MaxAutomaticRedirections = 5, UseProxy = false }) { Timeout = TimeSpan.FromSeconds(40), MaxResponseContentBufferSize = MaxPage };
        _public.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (compatible; BagusAppGen)");
    }

    // The check is made on the address that is really used, so a name cannot resolve to something else afterwards.
    private static async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext c, CancellationToken ct)
    {
        var addresses = (await Dns.GetHostAddressesAsync(c.DnsEndPoint.Host, ct)).Where(IsPublic).ToArray();
        if (addresses.Length == 0) throw new HttpRequestException($"{c.DnsEndPoint.Host} is not a public address.");
        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try { await socket.ConnectAsync(addresses, c.DnsEndPoint.Port, ct); return new NetworkStream(socket, true); }
        catch { socket.Dispose(); throw; }
    }

    internal static bool IsPublic(IPAddress a)
    {
        if (a.IsIPv4MappedToIPv6) a = a.MapToIPv4();
        if (IPAddress.IsLoopback(a)) return false;
        var b = a.GetAddressBytes();
        if (a.AddressFamily == AddressFamily.InterNetworkV6) return (b[0] & 0xE0) == 0x20 && !(b[0] == 0x20 && b[1] == 0x02) && !(b[0] == 0x20 && b[1] == 0x01 && b[2] == 0 && b[3] == 0);
        return b[0] is not (0 or 10 or 127 or >= 224) && !(b[0] == 100 && b[1] is >= 64 and < 128) && !(b[0] == 169 && b[1] == 254) && !(b[0] == 172 && b[1] is >= 16 and < 32) && !(b[0] == 192 && (b[1] == 168 || (b[1] == 0 && b[2] == 0))) && !(b[0] == 198 && b[1] is 18 or 19);
    }

    public async Task<string> ScrapeAsync(string url, CancellationToken ct)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")) throw new InvalidOperationException("Give a complete http or https address.");
        using var r = await _public.GetAsync(uri, ct);
        if (!r.IsSuccessStatusCode) throw new InvalidOperationException($"{uri.Host} answered {(int)r.StatusCode}.");
        var type = r.Content.Headers.ContentType?.MediaType ?? "";
        if (!(type.StartsWith("text/") || type.Contains("json") || type.Contains("xml"))) throw new InvalidOperationException($"{type} cannot be read as text.");
        var body = await r.Content.ReadAsStringAsync(ct);
        return type.Contains("html") ? Text(body) : Cut(body);
    }

    internal static string Text(string html)
    {
        var title = Title().Match(html) is { Success: true } m ? WebUtility.HtmlDecode(m.Groups[1].Value).Trim() + "\n\n" : "";
        var t = WebUtility.HtmlDecode(Tag().Replace(Block().Replace(Hidden().Replace(html, " "), "\n"), " "));
        return Cut(title + Lines().Replace(Blank().Replace(t, " "), "\n").Trim());
    }

    private static string Cut(string s) => s.Length > MaxText ? s[..MaxText] + "\n[cut]" : s;

    public async Task<string> SearchAsync(string query, string key, CancellationToken ct)
    {
        if (key.Length == 0) throw new InvalidOperationException("Internet search needs a Tavily API key. It can be entered in Settings.");
        using var m = new HttpRequestMessage(HttpMethod.Post, "https://api.tavily.com/search") { Content = JsonContent.Create(new { query, max_results = 6, include_answer = false }) };
        m.Headers.Authorization = new("Bearer", key);
        using var r = await _api.SendAsync(m, ct);
        if (!r.IsSuccessStatusCode) throw new InvalidOperationException($"Tavily answered {(int)r.StatusCode}.");
        var b = new StringBuilder();
        foreach (var x in (await r.Content.ReadFromJsonAsync<JsonObject>(ct))!["results"]!.AsArray()) b.AppendLine($"{x!["title"]}\n{x["url"]}\n{x["content"]}\n");
        return b.Length == 0 ? "Nothing was found." : b.ToString();
    }

    public void Dispose() { _public.Dispose(); _api.Dispose(); }
}
