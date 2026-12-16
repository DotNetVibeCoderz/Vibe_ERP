using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

var builder = WebApplication.CreateBuilder(args);
var secret = builder.Configuration["Webhook:Secret"] ?? throw new InvalidOperationException("Set Webhook:Secret to the secret of the ERP webhook.");
var app = builder.Build();

// Deliveries are repeated after a failure. Store the ids in your database when this receiver has more than one instance.
var seen = new ConcurrentDictionary<string, DateTimeOffset>();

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
    if (!seen.TryAdd(e.RootElement.GetProperty("id").GetString()!, DateTimeOffset.UtcNow)) return Results.Ok();

    log.LogInformation("{Type}: {Data}", e.RootElement.GetProperty("type").GetString(), e.RootElement.GetProperty("data").GetRawText());
    return Results.Ok();
});

app.Run();
