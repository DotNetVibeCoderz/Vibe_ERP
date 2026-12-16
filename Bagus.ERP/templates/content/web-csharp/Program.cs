using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BagusErp.Client;
using BagusWeb;
using BagusWeb.Components;

var builder = WebApplication.CreateBuilder(args);
string Setting(string name) => builder.Configuration[name] ?? throw new InvalidOperationException($"Set {name}.");
builder.Services.AddSingleton(new BagusClient(new BagusOptions { BaseUrl = new Uri(Setting("BAGUS_URL")), ClientId = Setting("BAGUS_CLIENT_ID"), ClientSecret = Setting("BAGUS_CLIENT_SECRET") }));
builder.Services.AddSingleton<OrderTracking>();
builder.Services.AddRazorComponents();
if (builder.Configuration["ASPNETCORE_URLS"] is null) builder.WebHost.UseUrls($"http://localhost:{builder.Configuration["PORT"] ?? "5090"}");
var app = builder.Build();
app.UseAntiforgery();
app.MapRazorComponents<App>();

// Deliveries are repeated after a failure. Store the ids in your database when this app has more than one instance.
var seen = new ConcurrentDictionary<string, DateTimeOffset>();
if (builder.Configuration["BAGUS_WEBHOOK_SECRET"] is { Length: > 0 } secret)
    app.MapPost("/bagus", async (HttpRequest request, ILogger<Program> log) =>
    {
        using var reader = new StreamReader(request.Body, Encoding.UTF8);
        var body = await reader.ReadToEndAsync();
        var timestamp = request.Headers["X-Bagus-Timestamp"].ToString();
        if (!long.TryParse(timestamp, out var seconds) || Math.Abs(DateTimeOffset.UtcNow.ToUnixTimeSeconds() - seconds) > 300) return Results.Unauthorized();
        var expected = "sha256=" + Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes($"{timestamp}.{body}")));
        if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(request.Headers["X-Bagus-Signature"].ToString()))) return Results.Unauthorized();
        foreach (var old in seen.Where(x => x.Value < DateTimeOffset.UtcNow.AddHours(-1))) seen.TryRemove(old.Key, out _);
        using var e = JsonDocument.Parse(body);
        if (seen.TryAdd(e.RootElement.GetProperty("id").GetString()!, DateTimeOffset.UtcNow)) log.LogInformation("{Type}: {Data}", e.RootElement.GetProperty("type").GetString(), e.RootElement.GetProperty("data").GetRawText());
        return Results.Ok();
    }).DisableAntiforgery();
app.Run();
