using BagusErp.Kernel.Data;
using BagusErp.Kernel.Platform;
using Microsoft.EntityFrameworkCore;

namespace BagusErp.Kernel.Documents;

/// <summary>Gap-free numbers per company and month. The row lock is held until the caller's transaction ends.</summary>
public sealed class NumberingService(ErpDbContext db)
{
    public async Task<string> NextAsync(string key, string prefix, DateOnly date, CancellationToken ct = default)
    {
        if (db.Database.CurrentTransaction is null) throw new InvalidOperationException("Numbering needs a transaction.");
        var company = db.Context.CompanyId;
        var period = date.ToString("yyyyMM");
        var row = db.Set<NumberSequence>().Where(s => s.CompanyId == company && s.Key == key && s.Period == period);
        if (await row.ExecuteUpdateAsync(s => s.SetProperty(x => x.LastNumber, x => x.LastNumber + 1), ct) == 0)
        {
            // First document of the period. A concurrent first insert loses on the unique index and the client retries.
            db.Add(new NumberSequence { CompanyId = company, Key = key, Period = period, LastNumber = 1 });
            await db.SaveChangesAsync(ct);
            return $"{prefix}-{period}-0001";
        }
        var n = await row.Select(x => x.LastNumber).SingleAsync(ct);
        return $"{prefix}-{period}-{n:0000}";
    }
}
