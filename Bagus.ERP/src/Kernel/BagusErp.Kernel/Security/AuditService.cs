using System.Security.Cryptography;
using System.Text;
using BagusErp.Abstractions;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Platform;
using Microsoft.EntityFrameworkCore;

namespace BagusErp.Kernel.Security;

public sealed record AuditCheck(long Sealed, int Unsealed, long? BrokenAt);

/// <summary>
/// Links audit entries into a hash chain. Sealing runs in the background: computing the chain inside business transactions
/// would serialize every write of a tenant.
/// </summary>
public sealed class AuditService(ErpDbContext db, ErpContext ctx)
{
    private const string ChainKey = "audit-chain";

    public async Task<int> SealAsync(int max = 1000, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var head = db.Set<NumberSequence>().Where(s => s.Key == ChainKey && s.CompanyId == Guid.Empty);
        // The no-op update takes the row lock, so two instances cannot fork the chain.
        if (await head.ExecuteUpdateAsync(s => s.SetProperty(x => x.LastNumber, x => x.LastNumber), ct) == 0)
        {
            db.Add(new NumberSequence { TenantId = ctx.TenantId, Key = ChainKey });
            await db.SaveChangesAsync(ct);
        }
        var last = await head.Select(x => x.LastNumber).SingleAsync(ct);
        var hash = last == 0 ? "" : await db.Set<AuditEntry>().Where(a => a.Sequence == last).Select(a => a.Hash).SingleAsync(ct) ?? "";
        var batch = await db.Set<AuditEntry>().AsNoTracking().Where(a => a.Sequence == null).OrderBy(a => a.Id).Take(max).ToListAsync(ct);
        foreach (var a in batch)
        {
            last++;
            hash = Hash(hash, last, a);
            await db.Set<AuditEntry>().Where(x => x.Id == a.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.Sequence, last).SetProperty(x => x.Hash, hash), ct);
        }
        await head.ExecuteUpdateAsync(s => s.SetProperty(x => x.LastNumber, last), ct);
        await tx.CommitAsync(ct);
        return batch.Count;
    }

    public async Task<AuditCheck> VerifyAsync(CancellationToken ct = default)
    {
        ctx.Require("platform.audit.read");
        var hash = ""; long expected = 0;
        await foreach (var a in db.Set<AuditEntry>().AsNoTracking().Where(a => a.Sequence != null).OrderBy(a => a.Sequence).AsAsyncEnumerable().WithCancellation(ct))
        {
            expected++;
            hash = Hash(hash, expected, a);
            if (a.Sequence != expected || a.Hash != hash) return new AuditCheck(expected, 0, expected);
        }
        // A truncated tail leaves the head counter ahead of the last entry.
        var head = await db.Set<NumberSequence>().Where(s => s.Key == ChainKey).Select(s => s.LastNumber).FirstOrDefaultAsync(ct);
        return new AuditCheck(expected, await db.Set<AuditEntry>().CountAsync(a => a.Sequence == null, ct), head > expected ? expected + 1 : null);
    }

    private static string Hash(string previous, long sequence, AuditEntry a) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(
        string.Join('\u001f', previous, sequence, a.Id, a.TenantId, a.EntityType, a.EntityId, a.Action, a.Changes, a.UserName, a.Channel, a.At.Ticks / 10))));

    public async Task<List<AuditEntry>> RecentAsync(string? search, int take = 200, CancellationToken ct = default)
    {
        ctx.Require("platform.audit.read");
        var q = db.Set<AuditEntry>().AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search)) q = q.Where(a => a.UserName.Contains(search) || a.EntityType.Contains(search));
        return await q.OrderByDescending(a => a.Id).Take(take).ToListAsync(ct);
    }
}
