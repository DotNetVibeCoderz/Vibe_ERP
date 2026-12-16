using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace BagusErp.Tests;

/// <summary>Accepts TCP connections and hands each one to the handler.</summary>
public abstract class FakeServer : IDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    protected FakeServer()
    {
        _listener.Start();
        _ = Task.Run(async () =>
        {
            while (true)
            {
                TcpClient c;
                try { c = await _listener.AcceptTcpClientAsync(); } catch (Exception) { return; }
                _ = Task.Run(async () => { using (c) try { await HandleAsync(c.GetStream()); } catch (IOException) { } });
            }
        });
    }

    protected abstract Task HandleAsync(NetworkStream s);
    public void Dispose() { _listener.Dispose(); GC.SuppressFinalize(this); }
}

/// <summary>Just enough SMTP for MailKit.</summary>
public sealed class FakeSmtp : FakeServer
{
    public List<(string[] To, string Data)> Mails { get; } = [];
    /// <summary>Answers this many messages with a temporary error first.</summary>
    public int FailNext;

    protected override async Task HandleAsync(NetworkStream s)
    {
        using var r = new StreamReader(s, Encoding.Latin1);
        await using var w = new StreamWriter(s, Encoding.Latin1) { NewLine = "\r\n", AutoFlush = true };
        var to = new List<string>();
        await w.WriteLineAsync("220 fake ESMTP");
        while (await r.ReadLineAsync() is { } line)
        {
            var verb = line.Split(' ')[0].ToUpperInvariant();
            if (verb == "RCPT") to.Add(line[(line.IndexOf('<') + 1)..line.IndexOf('>')]);
            if (verb == "QUIT") { await w.WriteLineAsync("221 bye"); return; }
            if (verb != "DATA") { await w.WriteLineAsync("250 ok"); continue; }
            await w.WriteLineAsync("354 go on");
            var data = new StringBuilder();
            while (await r.ReadLineAsync() is { } l && l != ".") data.Append(l).Append("\r\n");
            if (Interlocked.Decrement(ref FailNext) >= 0) { await w.WriteLineAsync("451 try later"); continue; }
            lock (Mails) Mails.Add(([.. to], data.ToString()));
            await w.WriteLineAsync("250 stored");
        }
    }
}

/// <summary>Speaks clamd's INSTREAM and reports the EICAR test file.</summary>
public sealed class FakeClamAv : FakeServer
{
    protected override async Task HandleAsync(NetworkStream s)
    {
        var command = new byte[10];
        await s.ReadExactlyAsync(command);
        Assert.Equal("zINSTREAM\0", Encoding.ASCII.GetString(command));
        var body = new MemoryStream();
        var size = new byte[4];
        while (true)
        {
            await s.ReadExactlyAsync(size);
            var n = BinaryPrimitives.ReadInt32BigEndian(size);
            if (n == 0) break;
            var chunk = new byte[n];
            await s.ReadExactlyAsync(chunk);
            body.Write(chunk);
        }
        var bad = Encoding.ASCII.GetString(body.ToArray()).Contains("EICAR-STANDARD-ANTIVIRUS-TEST-FILE");
        await s.WriteAsync(Encoding.ASCII.GetBytes(bad ? "stream: Eicar-Test-Signature FOUND\0" : "stream: OK\0"));
    }
}

/// <summary>OpenID Connect provider with discovery, keys, authorization code and PKCE.</summary>
public sealed class FakeOidc : IAsyncDisposable
{
    private readonly WebApplication _app;
    private readonly RSA _rsa = RSA.Create(2048);
    private readonly Dictionary<string, (string Challenge, string Nonce)> _codes = [];
    public string Url { get; }
    /// <summary>Who signs in next.</summary>
    public Dictionary<string, object> Claims { get; set; } = [];

    public FakeOidc()
    {
        var b = WebApplication.CreateSlimBuilder();
        b.Logging.ClearProviders();
        b.WebHost.UseUrls("http://127.0.0.1:0");
        _app = b.Build();
        var key = new RsaSecurityKey(_rsa) { KeyId = "k1" };
        _app.MapGet("/.well-known/openid-configuration", () => new Dictionary<string, object>
        {
            ["issuer"] = Url!, ["authorization_endpoint"] = Url + "/authorize", ["token_endpoint"] = Url + "/token", ["jwks_uri"] = Url + "/keys",
            ["response_types_supported"] = new[] { "code" }, ["subject_types_supported"] = new[] { "public" }, ["id_token_signing_alg_values_supported"] = new[] { "RS256" }
        });
        _app.MapGet("/keys", () =>
        {
            var p = _rsa.ExportParameters(false);
            return new { keys = new[] { new { kty = "RSA", use = "sig", kid = "k1", alg = "RS256", n = Base64UrlEncoder.Encode(p.Modulus), e = Base64UrlEncoder.Encode(p.Exponent) } } };
        });
        _app.MapGet("/authorize", (HttpRequest r) =>
        {
            var code = Guid.NewGuid().ToString("N");
            _codes[code] = (r.Query["code_challenge"]!, r.Query["nonce"]!);
            return Results.Redirect($"{r.Query["redirect_uri"]}?code={code}&state={Uri.EscapeDataString(r.Query["state"]!)}");
        });
        _app.MapPost("/token", async (HttpRequest r) =>
        {
            var f = await r.ReadFormAsync();
            if (!_codes.Remove(f["code"]!, out var c) || Base64UrlEncoder.Encode(SHA256.HashData(Encoding.ASCII.GetBytes(f["code_verifier"]!))) != c.Challenge || f["client_secret"] != "s3cret") return Results.BadRequest(new { error = "invalid_grant" });
            var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
            {
                Issuer = Url, Audience = f["client_id"], Expires = DateTime.UtcNow.AddMinutes(5), Claims = new Dictionary<string, object>(Claims) { ["nonce"] = c.Nonce },
                SigningCredentials = new SigningCredentials(key, SecurityAlgorithms.RsaSha256)
            });
            return Results.Ok(new { access_token = "x", token_type = "Bearer", expires_in = 300, id_token = token });
        });
        _app.StartAsync().GetAwaiter().GetResult();
        Url = _app.Urls.First();
    }

    public async ValueTask DisposeAsync() { await _app.DisposeAsync(); _rsa.Dispose(); }
}
