using System.Globalization;
using BagusErp.Kernel.Data;
using Microsoft.EntityFrameworkCore;

namespace BagusErp.Kernel.Platform;

/// <summary>Layered settings: user over company over tenant, latest effective date first.</summary>
public sealed class ParameterService(ErpDbContext db)
{
    public async Task<string?> GetAsync(string key, DateOnly? on = null, CancellationToken ct = default)
    {
        var date = on ?? DateOnly.FromDateTime(DateTime.UtcNow);
        Guid company = db.Context.CompanyId, user = db.Context.UserId;
        var rows = await db.Set<Parameter>().AsNoTracking()
            .Where(p => p.Key == key && p.EffectiveFrom <= date && (p.CompanyId == null || p.CompanyId == company) && (p.UserId == null || p.UserId == user))
            .ToListAsync(ct);
        return rows.OrderByDescending(p => p.UserId != null).ThenByDescending(p => p.CompanyId != null).ThenByDescending(p => p.EffectiveFrom).FirstOrDefault()?.Value;
    }

    public async Task<decimal> GetDecimalAsync(string key, decimal fallback, DateOnly? on = null, CancellationToken ct = default) =>
        decimal.TryParse(await GetAsync(key, on, ct), NumberStyles.Number, CultureInfo.InvariantCulture, out var v) ? v : fallback;

    public async Task<bool> GetBoolAsync(string key, bool fallback, CancellationToken ct = default) =>
        bool.TryParse(await GetAsync(key, null, ct), out var v) ? v : fallback;

    public async Task SetAsync(string key, string value, Guid? companyId = null, Guid? userId = null, DateOnly? from = null, CancellationToken ct = default)
    {
        if (userId is null || userId != db.Context.UserId) db.Context.Require("platform.settings.update");
        var date = from ?? new DateOnly(2000, 1, 1);
        var row = await db.Set<Parameter>().FirstOrDefaultAsync(p => p.Key == key && p.CompanyId == companyId && p.UserId == userId && p.EffectiveFrom == date, ct);
        if (row is null) db.Add(new Parameter { Key = key, Value = value, CompanyId = companyId, UserId = userId, EffectiveFrom = date });
        else row.Value = value;
        await db.SaveChangesAsync(ct);
    }
}
