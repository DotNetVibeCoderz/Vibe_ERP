using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using BagusErp.Abstractions;
using Microsoft.Extensions.Caching.Hybrid;

namespace BagusErp.Kernel.Data;

/// <summary>
/// Optional cache over whatever <see cref="HybridCache"/> the host registers (Microsoft HybridCache or FusionCache, with or without Redis).
/// Without one, every call goes to the database. Keys and tags always contain the tenant.
/// </summary>
public sealed class ErpCache(IServiceProvider services)
{
    // Values are stored as JSON text, so all providers behave the same and callers never share mutable instances.
    private static readonly JsonSerializerOptions Json = new() { Converters = { new JsonStringEnumConverter(), new CellsConverter() } };
    private readonly HybridCache? _cache = services.GetService<HybridCache>();

    public bool Enabled => _cache is not null;

    public static string Tag(Guid tenant, Type type) => $"{tenant:N}:{type.Name}";

    public async Task<T> GetAsync<T>(ErpContext ctx, string key, Type[] dependsOn, TimeSpan lifetime, Func<Task<T>> load, CancellationToken ct = default)
    {
        if (_cache is null) return await load();
        var json = await _cache.GetOrCreateAsync($"erp:{ctx.TenantId:N}:{key}", async _ => JsonSerializer.Serialize(await load(), Json),
            new HybridCacheEntryOptions { Expiration = lifetime, LocalCacheExpiration = lifetime < TimeSpan.FromMinutes(1) ? lifetime : TimeSpan.FromMinutes(1) },
            [.. dependsOn.Select(t => Tag(ctx.TenantId, t))], ct);
        return JsonSerializer.Deserialize<T>(json, Json)!;
    }

    public ValueTask InvalidateAsync(IReadOnlyCollection<string> tags) => _cache?.RemoveByTagAsync(tags) ?? ValueTask.CompletedTask;

    /// <summary>Keeps the types of report cells, which plain JSON would turn into JsonElement.</summary>
    internal sealed class CellsConverter : JsonConverter<object?[]>
    {
        public override void Write(Utf8JsonWriter w, object?[] cells, JsonSerializerOptions o)
        {
            w.WriteStartArray();
            foreach (var c in cells)
                switch (c)
                {
                    case null: w.WriteNullValue(); break;
                    case bool b: w.WriteBooleanValue(b); break;
                    case int i: w.WriteStringValue("i" + i.ToString(CultureInfo.InvariantCulture)); break;
                    case decimal d: w.WriteNumberValue(d); break;
                    case DateOnly d: w.WriteStringValue("d" + d.ToString("yyyy-MM-dd")); break;
                    default: w.WriteStringValue("s" + c); break;
                }
            w.WriteEndArray();
        }

        public override object?[] Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o)
        {
            var cells = new List<object?>();
            while (r.Read() && r.TokenType != JsonTokenType.EndArray)
                cells.Add(r.TokenType switch
                {
                    JsonTokenType.Null => null,
                    JsonTokenType.True => true,
                    JsonTokenType.False => false,
                    JsonTokenType.Number => r.GetDecimal(),
                    _ => r.GetString()! is var s && s[0] == 'i' ? int.Parse(s[1..], CultureInfo.InvariantCulture) : s[0] == 'd' ? DateOnly.ParseExact(s[1..], "yyyy-MM-dd") : s[1..]
                });
            return [.. cells];
        }
    }
}
