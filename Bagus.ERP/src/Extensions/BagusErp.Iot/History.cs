using System.Text.Json;
using BagusErp.Abstractions;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Email;
using BagusErp.Kernel.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using MaxLengthAttribute = System.ComponentModel.DataAnnotations.MaxLengthAttribute;

namespace BagusErp.Iot;

/// <summary>One hour of one numeric value of a device: what charts and reports read, long after the raw readings are gone.</summary>
public sealed class ReadingHour : TenantEntity
{
    public Guid DeviceId { get; set; }
    public DateTime Hour { get; set; }
    [MaxLength(64)] public string Field { get; set; } = "";
    public int Count { get; set; }
    [Precision(28, 8)] public decimal Min { get; set; }
    [Precision(28, 8)] public decimal Max { get; set; }
    [Precision(28, 8)] public decimal Sum { get; set; }
}

public sealed record HourValue(DateTime Hour, decimal Average, decimal Min, decimal Max, int Count);

/// <summary>
/// Keeps sensor data small without a separate time-series database: each finished hour is summed up per device and numeric field, and
/// raw readings older than Iot:KeepRawDays (30 by default) are deleted once their hour is summed up.
/// </summary>
public sealed class ReadingRollup(ErpScopeFactory scopes, IConfiguration config) : IScheduledJob
{
    private DateTime _last;

    public async Task<int> RunAsync(DateTime now, CancellationToken ct)
    {
        if (now - _last < TimeSpan.FromMinutes(5)) return 0;
        _last = now;
        List<Guid> tenants;
        await using (var scope = scopes.CreateSystem())
            tenants = await scope.ServiceProvider.GetRequiredService<ErpDbContext>().Set<Reading>().IgnoreQueryFilters().Select(r => r.TenantId).Distinct().ToListAsync(ct);
        var done = 0;
        foreach (var tenant in tenants) done += await RollUpAsync(tenant, now, ct);
        return done;
    }

    public async Task<int> RollUpAsync(Guid tenant, DateTime now, CancellationToken ct = default)
    {
        await using var scope = scopes.CreateSystem(tenant, Guid.Empty);
        var db = scope.ServiceProvider.GetRequiredService<ErpDbContext>();
        var thisHour = new DateTime(now.Year, now.Month, now.Day, now.Hour, 0, 0, DateTimeKind.Utc);
        // Only hours after the last summed-up one, so a late reading of an old hour does not change history twice.
        var after = await db.Set<ReadingHour>().MaxAsync(h => (DateTime?)h.Hour, ct) is { } last ? last.AddHours(1) : DateTime.MinValue;
        var written = 0;
        for (var from = after; ;)
        {
            var batch = await db.Set<Reading>().AsNoTracking().Where(r => r.At >= from && r.At < thisHour).OrderBy(r => r.At).Take(20_000).ToListAsync(ct);
            if (batch.Count == 0) break;
            // Finish whole hours only; the last hour of a full batch may continue in the next one.
            var cut = batch.Count == 20_000 ? Hour(batch[^1].At) : thisHour;
            var rows = batch.Where(r => r.At < cut).ToList();
            if (rows.Count == 0) { cut = Hour(batch[^1].At).AddHours(1); rows = batch; }
            foreach (var g in rows.SelectMany(r => Numbers(r.Data).Select(n => (r.DeviceId, Hour: Hour(r.At), n.Field, n.Value))).GroupBy(x => (x.DeviceId, x.Hour, x.Field)))
            {
                db.Add(new ReadingHour { TenantId = tenant, DeviceId = g.Key.DeviceId, Hour = g.Key.Hour, Field = g.Key.Field, Count = g.Count(), Min = g.Min(x => x.Value), Max = g.Max(x => x.Value), Sum = g.Sum(x => x.Value) });
                written++;
            }
            await db.SaveChangesAsync(ct);
            from = cut;
        }
        var keep = config.GetValue("Iot:KeepRawDays", 30);
        var summed = await db.Set<ReadingHour>().MaxAsync(h => (DateTime?)h.Hour, ct);
        if (keep > 0 && summed is { } s)
        {
            var before = new[] { now.AddDays(-keep), s.AddHours(1) }.Min();
            await db.Set<Reading>().Where(r => r.At < before).ExecuteDeleteAsync(ct);
        }
        return written;
    }

    private static DateTime Hour(DateTime t) => new(t.Year, t.Month, t.Day, t.Hour, 0, 0, DateTimeKind.Utc);

    /// <summary>The numeric values of a reading, nested objects as "a.b".</summary>
    public static IEnumerable<(string Field, decimal Value)> Numbers(string json)
    {
        JsonDocument doc;
        try { doc = JsonDocument.Parse(json); } catch (JsonException) { yield break; }
        using (doc)
        {
            var stack = new Stack<(string Prefix, JsonElement Element)>();
            stack.Push(("", doc.RootElement));
            while (stack.Count > 0)
            {
                var (prefix, e) = stack.Pop();
                if (e.ValueKind != JsonValueKind.Object) continue;
                foreach (var p in e.EnumerateObject())
                {
                    var name = prefix.Length == 0 ? p.Name : prefix + "." + p.Name;
                    if (name.Length > 64) continue;
                    if (p.Value.ValueKind == JsonValueKind.Number && p.Value.TryGetDecimal(out var v) && Math.Abs(v) < 1e19m) yield return (name, v);
                    else if (p.Value.ValueKind == JsonValueKind.Object) stack.Push((name, p.Value));
                }
            }
        }
    }
}

public sealed class IotHistory(ErpDbContext db, ErpContext ctx)
{
    public async Task<List<HourValue>> HoursAsync(Guid deviceId, string field, DateTime from, DateTime to, CancellationToken ct = default)
    {
        ctx.Require("iot.devices.read");
        if ((to - from).TotalDays > 400) throw new ValidationException("Ask for at most 400 days.");
        return [.. (await db.Set<ReadingHour>().AsNoTracking().Where(h => h.DeviceId == deviceId && h.Field == field && h.Hour >= from && h.Hour < to).OrderBy(h => h.Hour).ToListAsync(ct))
            .Select(h => new HourValue(h.Hour, h.Count == 0 ? 0 : Math.Round(h.Sum / h.Count, 6), h.Min, h.Max, h.Count))];
    }
}
