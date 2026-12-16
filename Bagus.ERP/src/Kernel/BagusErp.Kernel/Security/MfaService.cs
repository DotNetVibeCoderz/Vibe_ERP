using System.Security.Cryptography;
using System.Text;
using BagusErp.Abstractions;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Platform;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace BagusErp.Kernel.Security;

public sealed record MfaStatus(bool Enabled, bool Required, int RecoveryCodesLeft);

/// <summary>Encrypts authenticator secrets and checks codes. The key ring is the one of ASP.NET Core data protection.</summary>
public sealed class MfaProtector(IDataProtectionProvider protection)
{
    private readonly IDataProtector _secret = protection.CreateProtector("BagusErp.Mfa.v1");
    private readonly ITimeLimitedDataProtector _ticket = protection.CreateProtector("BagusErp.MfaTicket.v1").ToTimeLimitedDataProtector();

    public string Protect(string secret) => _secret.Protect(secret);

    /// <summary>Proof that the password was right, valid for five minutes.</summary>
    public string Ticket(Guid user, string stamp) => _ticket.Protect($"{user}|{stamp}", TimeSpan.FromMinutes(5));
    public (Guid User, string Stamp)? Open(string? ticket)
    {
        try { return _ticket.Unprotect(ticket ?? "").Split('|') is [var id, var stamp] ? (Guid.Parse(id), stamp) : null; }
        catch (CryptographicException) { return null; }
    }

    /// <summary>Accepts an authenticator code or an unused recovery code and marks it as used. The caller saves the user.</summary>
    public bool Use(User u, string? code)
    {
        code = new string([.. (code ?? "").Where(char.IsAsciiLetterOrDigit)]).ToUpperInvariant();
        if (u.MfaSecret is null || code.Length == 0) return false;
        if (code.Length > 6)
        {
            var hash = Hash(code);
            if (!u.MfaRecovery.Contains(hash)) return false;
            u.MfaRecovery = [.. u.MfaRecovery.Where(h => h != hash)];
            return true;
        }
        string secret;
        try { secret = _secret.Unprotect(u.MfaSecret); }
        catch (CryptographicException) { return false; } // key ring lost: an administrator has to reset the second factor
        if (Totp.Match(secret, code, u.MfaLastStep, DateTime.UtcNow) is not { } step) return false;
        u.MfaLastStep = step;
        return true;
    }

    /// <summary>Recovery codes carry 80 random bits, so a plain hash is enough.</summary>
    public static string Hash(string code) => Convert.ToHexStringLower(SHA256.HashData(Encoding.ASCII.GetBytes(code)));
}

/// <summary>Second factor of the signed-in user, and its reset by an administrator.</summary>
public sealed class MfaService(ErpDbContext db, ErpContext ctx, AuthService auth, MfaProtector protector)
{
    private Task<User> MeAsync(CancellationToken ct) { var id = ctx.UserId; return db.Set<User>().FirstAsync(u => u.Id == id, ct); }

    public async Task<MfaStatus> StatusAsync(CancellationToken ct = default)
    {
        var id = ctx.UserId;
        var u = await db.Set<User>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        return new(u?.MfaSecret is not null, auth.RequireMfa, u?.MfaRecovery.Count ?? 0);
    }

    /// <summary>Turns the second factor on after the app has shown a correct code. Returns the recovery codes, which are shown once.</summary>
    public async Task<string[]> EnableAsync(string secret, string code, CancellationToken ct = default)
    {
        var u = await MeAsync(ct);
        if (u.MfaSecret is not null) throw new BusinessRuleException("The second factor is already on.");
        if (secret.Length != 32) throw new ValidationException("The code is not correct. Check the time on your phone.");
        if (Totp.Match(secret, code.Replace(" ", ""), 0, DateTime.UtcNow) is not { } step) throw new ValidationException("The code is not correct. Check the time on your phone.");
        (u.MfaSecret, u.MfaLastStep) = (protector.Protect(secret), step);
        var codes = NewCodes(u);
        await db.SaveChangesAsync(ct);
        auth.Forget(u.Id, ctx.CompanyId);
        return codes;
    }

    private static string[] NewCodes(User u)
    {
        string[] codes = [.. Enumerable.Range(0, 10).Select(_ => Totp.Base32(RandomNumberGenerator.GetBytes(10)))];
        u.MfaRecovery = [.. codes.Select(MfaProtector.Hash)];
        return [.. codes.Select(c => string.Join('-', c.Chunk(4).Select(x => new string(x))))];
    }

    public async Task<string[]> RenewRecoveryCodesAsync(string code, CancellationToken ct = default)
    {
        var u = await CheckedAsync(code, ct);
        var codes = NewCodes(u);
        await db.SaveChangesAsync(ct);
        return codes;
    }

    public async Task DisableAsync(string code, CancellationToken ct = default)
    {
        Clear(await CheckedAsync(code, ct));
        await db.SaveChangesAsync(ct);
        auth.Forget(ctx.UserId, ctx.CompanyId);
    }

    /// <summary>Wrong codes count towards the same lock as wrong passwords.</summary>
    private async Task<User> CheckedAsync(string code, CancellationToken ct)
    {
        var u = await MeAsync(ct);
        if (u.LockedUntil <= DateTime.UtcNow || u.LockedUntil is null)
        {
            if (protector.Use(u, code)) return u;
            AuthService.Failed(u);
            await db.SaveChangesAsync(ct);
        }
        throw new ValidationException("The code is not correct. Check the time on your phone.");
    }

    /// <summary>For a lost phone. The administrator must hold every right the user holds.</summary>
    public async Task ResetAsync(Guid userId, CancellationToken ct = default)
    {
        ctx.Require("platform.users.update");
        var u = await db.Set<User>().FirstOrDefaultAsync(x => x.Id == userId, ct) ?? throw new NotFoundException("User was not found.");
        var roles = u.RoleIds;
        foreach (var p in (await db.Set<Role>().AsNoTracking().Where(r => roles.Contains(r.Id)).ToListAsync(ct)).SelectMany(r => r.Permissions))
            if (!ctx.Can(p)) throw new ForbiddenException($"You cannot grant '{p}' because you do not hold it.");
        Clear(u);
        u.SecurityStamp = Guid.NewGuid().ToString("N");
        await db.SaveChangesAsync(ct);
        auth.Forget(u.Id, u.DefaultCompanyId);
    }

    private static void Clear(User u) => (u.MfaSecret, u.MfaLastStep, u.MfaRecovery) = (null, 0, []);
}
