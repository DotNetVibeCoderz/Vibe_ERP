using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using BagusErp.Client;

namespace BagusErp.DevKit;

/// <summary>
/// The visual designer for one workflow file, in the browser. It listens on this computer only, below an address with a random part that
/// other programs and web pages do not know, and passes on only the calls that the designer needs, with the rights of the given account.
/// </summary>
public sealed class WorkflowDesigner : IDisposable
{
    private HttpListener _http = new();
    private readonly BagusClient _erp;
    private readonly string _file, _base;
    private static readonly Dictionary<string, string> Assets = new() { ["shell.js"] = "text/javascript", ["designer.js"] = "text/javascript", ["designer.css"] = "text/css" };

    public string Url { get; }

    public WorkflowDesigner(BagusClient erp, string file)
    {
        (_erp, _file) = (erp, Path.GetFullPath(file));
        for (var attempt = 0; ; attempt++)
        {
            // Below the ports the system hands out for outgoing connections (Linux from 32768, Windows from 49152), so no one else holds it.
            var port = RandomNumberGenerator.GetInt32(20000, 32700);
            _base = "/" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(20)) + "/";
            Url = $"http://127.0.0.1:{port}{_base}";
            _http.Prefixes.Add(Url);
            try { _http.Start(); break; } catch (HttpListenerException) when (attempt < 20) { _http = new(); } // a listener that failed to start cannot be used again
        }
    }

    public async Task RunAsync(Action<string> output, CancellationToken ct = default)
    {
        using var stop = ct.Register(_http.Close);
        while (!ct.IsCancellationRequested)
        {
            HttpListenerContext c;
            try { c = await _http.GetContextAsync(); } catch (Exception e) when (e is HttpListenerException or ObjectDisposedException or InvalidOperationException) { return; }
            _ = Task.Run(() => AnswerAsync(c, output, ct), CancellationToken.None);
        }
    }

    private async Task AnswerAsync(HttpListenerContext c, Action<string> output, CancellationToken ct)
    {
        var (status, type, data) = (200, "application/json", Array.Empty<byte>());
        try
        {
            var path = c.Request.Url!.AbsolutePath[_base.Length..];
            var body = c.Request.HasEntityBody ? await new StreamReader(c.Request.InputStream, Encoding.UTF8).ReadToEndAsync(ct) : null;
            if (path == "") (type, data) = ("text/html; charset=utf-8", Encoding.UTF8.GetBytes(Page()));
            else if (Assets.TryGetValue(path, out var known)) (type, data) = (known + "; charset=utf-8", Asset(path));
            else if (path == "file" && c.Request.HttpMethod == "GET") data = Json(Read());
            else if (path == "file" && c.Request.HttpMethod == "PUT") { await File.WriteAllTextAsync(_file, WorkflowFiles.ToFile(JsonNode.Parse(body!)!.AsObject()), ct); output(_file); data = Json(new JsonObject()); }
            else if (path.StartsWith("api/") && Allowed(c.Request.HttpMethod, path[4..])) data = Json(await _erp.JsonAsync(new HttpMethod(c.Request.HttpMethod), path[4..] + c.Request.Url.Query, body is null ? null : JsonNode.Parse(body), ct));
            else status = 404;
        }
        catch (BagusException e) { (status, data) = (Math.Clamp((int)e.Status, 400, 599), Json(new JsonObject { ["detail"] = e.Message })); }
        catch (Exception e) when (e is IOException or JsonException or HttpRequestException or UnauthorizedAccessException or InvalidOperationException) { (status, data) = (500, Json(new JsonObject { ["detail"] = e.Message })); }
        try
        {
            (c.Response.StatusCode, c.Response.ContentType) = (status, type);
            c.Response.Headers["Cache-Control"] = "no-store";
            c.Response.Headers["X-Content-Type-Options"] = "nosniff";
            c.Response.Headers["Referrer-Policy"] = "no-referrer";
            await c.Response.OutputStream.WriteAsync(data, ct);
            c.Response.Close();
        }
        catch (Exception e) when (e is HttpListenerException or ObjectDisposedException or OperationCanceledException) { }
    }

    private static bool Allowed(string method, string path) => !path.Contains("..") && (path == "workflows" || path.StartsWith("workflows/") || method == "GET" && path.EndsWith("/lookup"));

    private JsonObject Read()
    {
        var name = Path.GetFileName(_file);
        name = name[..name.IndexOf('.')];
        if (!File.Exists(_file)) return new JsonObject { ["code"] = name.ToUpperInvariant(), ["name"] = name, ["trigger"] = "Manual", ["active"] = true, ["steps"] = new JsonArray() };
        return JsonNode.Parse(File.ReadAllText(_file), documentOptions: new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }) as JsonObject ?? throw new InvalidOperationException("A workflow file is one JSON object.");
    }

    private static byte[] Json(JsonNode? n) => Encoding.UTF8.GetBytes(n?.ToJsonString() ?? "null");

    /// <summary>A file of the designer, also for editors that show it themselves.</summary>
    public static byte[] Asset(string name)
    {
        using var s = typeof(WorkflowDesigner).Assembly.GetManifestResourceStream("designer:" + name)!;
        using var m = new MemoryStream();
        s.CopyTo(m);
        return m.ToArray();
    }

    private string Page() => $$"""
        <!doctype html><html lang="{{System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName}}"><head><meta charset="utf-8"><title>{{WebUtility.HtmlEncode(Path.GetFileName(_file))}} · Bagus ERP</title><meta name="viewport" content="width=device-width">
        <link rel="stylesheet" href="designer.css"><style>
        html, body { margin: 0; height: 100%; font-family: "Segoe UI", system-ui, sans-serif; color-scheme: light dark; } #page { height: 100vh; }
        @media (prefers-color-scheme: dark) { :root { --mud-palette-background: #0e1524; --mud-palette-surface: #141c2e; --mud-palette-text-primary: #e6ebf7; --mud-palette-text-secondary: #9da9c4; --mud-palette-lines-default: #27324a; --mud-palette-primary: #7fa2f2; --mud-palette-error: #f0808a; } }
        </style></head><body><div id="page"></div><script type="module">
        import { openWorkflow } from "./shell.js";
        const call = async (url, method, body) => { const r = await fetch(url, { method, body: body === undefined ? undefined : JSON.stringify(body) }), text = await r.text(); const json = text ? JSON.parse(text) : null; if (!r.ok) throw new Error(json?.detail ?? r.statusText); return json; };
        const page = document.getElementById("page"); if (matchMedia("(prefers-color-scheme: dark)").matches) page.classList.add("dark");
        try { await openWorkflow(page, { api: (method, path, body) => call("api/" + path, method, body), file: { workflow: await call("file", "GET"), save: w => call("file", "PUT", w) }, language: navigator.language, origin: {{JsonSerializer.Serialize(_erp.BaseUrl.GetLeftPart(UriPartial.Authority))}} }); } catch (e) { page.textContent = e.message; }
        </script></body></html>
        """;

    public void Dispose() => _http.Close();
}
