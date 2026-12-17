using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace BagusErp.Client;

/// <summary>How to connect. Use a client id and secret for integrations; user name and password only for personal scripts.</summary>
public sealed class BagusOptions
{
    public required Uri BaseUrl { get; init; }
    public string? ClientId { get; init; }
    public string? ClientSecret { get; init; }
    public string? UserName { get; init; }
    public string? Password { get; init; }
    /// <summary>A token you already have. It is not renewed.</summary>
    public string? Token { get; init; }
    public int MaxRetries { get; init; } = 3;
}

/// <summary>The server refused a request. <see cref="Code"/> is stable and can be used in code; the message is for people.</summary>
public sealed class BagusException(int status, string code, string message, string? traceId) : Exception(message)
{
    public int Status { get; } = status;
    public string Code { get; } = code;
    public string? TraceId { get; } = traceId;
}

public sealed record BagusFile(string Name, string ContentType, byte[] Data);

public sealed record ListOptions
{
    public string? Search { get; init; }
    public int Take { get; init; } = 50;
    public string? Cursor { get; init; }
    public DateOnly? From { get; init; }
    public DateOnly? To { get; init; }
    public IReadOnlyDictionary<string, string>? Filters { get; init; }
}

public sealed record RecordPage(IReadOnlyList<JsonObject> Items, string? NextCursor);

/// <summary>Thread-safe. Keep one instance for the life of the application.</summary>
public sealed class BagusClient : IDisposable
{
    private readonly HttpClient _http;
    private readonly BagusOptions _options;
    private readonly bool _owned;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private string? _token;
    private DateTimeOffset _expires;

    public BagusClient(BagusOptions options, HttpClient? http = null)
    {
        (_options, _owned, _http) = (options, http is null, http ?? new HttpClient());
        if (options.Token is not null) (_token, _expires) = (options.Token, DateTimeOffset.MaxValue);
    }

    public Uri BaseUrl => _options.BaseUrl;

    // Records and documents
    public async Task<RecordPage> ListAsync(string type, ListOptions? options = null, CancellationToken ct = default)
    {
        var o = options ?? new();
        var query = new List<(string, string?)> { ("search", o.Search), ("take", o.Take.ToString(CultureInfo.InvariantCulture)), ("cursor", o.Cursor), ("from", Date(o.From)), ("to", Date(o.To)) };
        query.AddRange((o.Filters ?? new Dictionary<string, string>()).Select(f => ("f." + f.Key, (string?)f.Value)));
        var r = await JsonAsync(HttpMethod.Get, $"{type}{Query(query)}", null, ct);
        return new([.. r["items"]!.AsArray().Select(i => i!.AsObject())], r["nextCursor"]?.ToString());
    }

    /// <summary>Reads every page. Records are fetched as you iterate.</summary>
    public async IAsyncEnumerable<JsonObject> AllAsync(string type, ListOptions? options = null, [EnumeratorCancellation] CancellationToken ct = default)
    {
        var o = (options ?? new()) with { Take = 200 };
        do
        {
            var page = await ListAsync(type, o, ct);
            foreach (var i in page.Items) yield return i;
            o = o with { Cursor = page.NextCursor };
        } while (o.Cursor is not null);
    }

    public async Task<JsonObject> GetAsync(string type, string id, CancellationToken ct = default) => (JsonObject)await JsonAsync(HttpMethod.Get, $"{type}/{id}", null, ct);
    /// <summary>Creates a record or a draft document. Pass your own idempotency key to make repeats across restarts safe.</summary>
    public async Task<JsonObject> CreateAsync(string type, object record, string? idempotencyKey = null, CancellationToken ct = default) => (JsonObject)await JsonAsync(HttpMethod.Post, type, record, ct, idempotencyKey);
    /// <summary>Send the record's "version" to detect changes made by others.</summary>
    public async Task<JsonObject> UpdateAsync(string type, string id, object record, CancellationToken ct = default) => (JsonObject)await JsonAsync(HttpMethod.Put, $"{type}/{id}", record, ct);
    /// <summary>Deactivates master data. Documents are cancelled instead.</summary>
    public async Task DeactivateAsync(string type, string id, CancellationToken ct = default) { using var _ = await SendAsync(HttpMethod.Delete, $"{type}/{id}", null, null, ct); }
    /// <summary>Runs "submit", "approve", "reject", "post" or "cancel" on a document.</summary>
    public async Task<JsonObject> ActAsync(string type, string id, string action, string? reason = null, CancellationToken ct = default) => (JsonObject)await JsonAsync(HttpMethod.Post, $"{type}/{id}/{action}", new { reason }, ct);
    /// <summary>Creates the next document as a draft, for example an invoice from a delivery.</summary>
    public async Task<JsonObject> ConvertAsync(string type, string id, string target, CancellationToken ct = default) => (JsonObject)await JsonAsync(HttpMethod.Post, $"{type}/{id}/convert/{target}", null, ct);

    // Files
    public Task<BagusFile> ExportAsync(string type, string format = "xlsx", CancellationToken ct = default) => FileAsync($"{type}/export?format={format}", ct);
    /// <summary>Imports .xlsx or .csv. Either every row is saved or none; with <paramref name="dryRun"/> nothing is saved.</summary>
    public async Task<JsonObject> ImportAsync(string type, string fileName, byte[] data, bool dryRun = false, CancellationToken ct = default)
    {
        using var r = await SendAsync(HttpMethod.Post, $"{type}/import?dryRun={(dryRun ? "true" : "false")}", () => new MultipartFormDataContent { { new ByteArrayContent(data), "file", fileName } }, null, ct, acceptInvalid: true);
        var body = await r.Content.ReadFromJsonAsync<JsonObject>(ct);
        return body?["errors"] is null ? throw Error(r.StatusCode, body) : body;
    }

    // Reports and dashboards
    public async Task<JsonObject> ReportAsync(string key, DateOnly? from = null, DateOnly? to = null, CancellationToken ct = default) => (JsonObject)await JsonAsync(HttpMethod.Get, $"reports/{key}{Query([("from", Date(from)), ("to", Date(to))])}", null, ct);
    public Task<BagusFile> ExportReportAsync(string key, string format = "xlsx", DateOnly? from = null, DateOnly? to = null, CancellationToken ct = default) => FileAsync($"reports/{key}/export{Query([("format", format), ("from", Date(from)), ("to", Date(to))])}", ct);
    public async Task<JsonObject> DashboardAsync(string key, DateOnly? from = null, DateOnly? to = null, CancellationToken ct = default) => (JsonObject)await JsonAsync(HttpMethod.Get, $"dashboards/{key}{Query([("from", Date(from)), ("to", Date(to))])}", null, ct);
    public Task<BagusFile> ExportDashboardAsync(string key, string format = "pdf", DateOnly? from = null, DateOnly? to = null, CancellationToken ct = default) => FileAsync($"dashboards/{key}/export{Query([("format", format), ("from", Date(from)), ("to", Date(to))])}", ct);

    // Functions and plugins
    /// <summary>Calls a function of the ERP or of a plugin. The result is null when the function returns nothing.</summary>
    public async Task<JsonNode?> CallAsync(string function, object? input = null, CancellationToken ct = default) => await JsonAsync(HttpMethod.Post, "functions/" + Uri.EscapeDataString(function), input ?? new { }, ct);
    /// <summary>Stages a plugin (zip of its publish folder) for the next start. The server must allow it with Plugins:AllowUpload.</summary>
    public async Task<JsonObject> StagePluginAsync(string name, byte[] zip, CancellationToken ct = default)
    {
        using var r = await SendAsync(HttpMethod.Post, "plugins/" + Uri.EscapeDataString(name), () => new MultipartFormDataContent { { new ByteArrayContent(zip), "file", name + ".zip" } }, null, ct);
        return (await r.Content.ReadFromJsonAsync<JsonObject>(ct))!;
    }

    /// <summary>Any other endpoint under /api/v1.</summary>
    public async Task<JsonNode> JsonAsync(HttpMethod method, string path, object? body, CancellationToken ct = default, string? idempotencyKey = null)
    {
        using var r = await SendAsync(method, path, body is null ? null : () => JsonContent.Create(body), idempotencyKey, ct);
        var data = await r.Content.ReadAsByteArrayAsync(ct);
        return data.Length == 0 ? null! : JsonNode.Parse(data)!;
    }

    private async Task<BagusFile> FileAsync(string path, CancellationToken ct)
    {
        using var r = await SendAsync(HttpMethod.Get, path, null, null, ct);
        var d = r.Content.Headers.ContentDisposition;
        return new((d?.FileNameStar ?? d?.FileName ?? "export").Trim('"'), r.Content.Headers.ContentType?.MediaType ?? "", await r.Content.ReadAsByteArrayAsync(ct));
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, Func<HttpContent>? content, string? key, CancellationToken ct, bool acceptInvalid = false)
    {
        // Every POST carries a key, so a retry after a lost response cannot create a second record.
        if (method == HttpMethod.Post) key ??= Guid.NewGuid().ToString("N");
        var renewed = false;
        for (var attempt = 0; ; attempt++)
        {
            HttpResponseMessage? r = null;
            try
            {
                using var m = new HttpRequestMessage(method, new Uri(_options.BaseUrl, "/api/v1/" + path)) { Content = content?.Invoke() };
                m.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await TokenAsync(ct));
                if (key is not null) m.Headers.Add("Idempotency-Key", key);
                r = await _http.SendAsync(m, ct);
            }
            catch (HttpRequestException) when (attempt < _options.MaxRetries) { }
            if (r is not null)
            {
                if (r.IsSuccessStatusCode || (acceptInvalid && r.StatusCode == HttpStatusCode.UnprocessableEntity)) return r;
                if (r.StatusCode == HttpStatusCode.Unauthorized && !renewed && _options.Token is null) { renewed = true; _expires = default; r.Dispose(); attempt--; continue; }
                if (r.StatusCode is not (HttpStatusCode.TooManyRequests or HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout) || attempt >= _options.MaxRetries)
                {
                    JsonObject? problem = null;
                    try { problem = await r.Content.ReadFromJsonAsync<JsonObject>(ct); } catch (Exception e) when (e is JsonException or NotSupportedException) { }
                    using (r) throw Error(r.StatusCode, problem);
                }
            }
            var wait = r?.Headers.RetryAfter?.Delta ?? TimeSpan.FromMilliseconds(250 * Math.Pow(2, attempt) + Random.Shared.Next(100));
            r?.Dispose();
            await Task.Delay(wait, ct);
        }
    }

    private static BagusException Error(HttpStatusCode status, JsonObject? p) => new((int)status, p?["title"]?.ToString() ?? "http_error", p?["detail"]?.ToString() ?? $"The server answered {(int)status}.", p?["traceId"]?.ToString());

    private async Task<string> TokenAsync(CancellationToken ct)
    {
        if (_token is not null && DateTimeOffset.UtcNow < _expires) return _token;
        await _gate.WaitAsync(ct);
        try
        {
            if (_token is not null && DateTimeOffset.UtcNow < _expires) return _token;
            object body = _options.ClientId is not null ? new { grantType = "client_credentials", clientId = _options.ClientId, clientSecret = _options.ClientSecret } : new { grantType = "password", userName = _options.UserName, password = _options.Password };
            using var r = await _http.PostAsJsonAsync(new Uri(_options.BaseUrl, "/api/token"), body, ct);
            if (r.StatusCode == HttpStatusCode.TooManyRequests) throw new BagusException(429, "too_many_requests", "Too many sign-ins. Wait a minute and try again.", null);
            if (!r.IsSuccessStatusCode) throw new BagusException((int)r.StatusCode, "unauthorized", "Sign-in failed. Check the credentials.", null);
            var t = (await r.Content.ReadFromJsonAsync<JsonObject>(ct))!;
            _expires = DateTimeOffset.UtcNow.AddSeconds((int)t["expiresIn"]! - 60);
            return _token = t["accessToken"]!.ToString();
        }
        finally { _gate.Release(); }
    }

    private static string? Date(DateOnly? d) => d?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static string Query(IEnumerable<(string Key, string? Value)> q)
    {
        var s = string.Join('&', q.Where(x => !string.IsNullOrEmpty(x.Value)).Select(x => $"{x.Key}={Uri.EscapeDataString(x.Value!)}"));
        return s.Length > 0 ? "?" + s : "";
    }

    public void Dispose() { if (_owned) _http.Dispose(); _gate.Dispose(); }
}
