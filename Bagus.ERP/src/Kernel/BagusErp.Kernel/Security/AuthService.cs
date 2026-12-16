using System.Security.Claims;
using System.Security.Cryptography;
using BagusErp.Abstractions;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Platform;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace BagusErp.Kernel.Security;

public static class ErpClaims
{
    public const string UserId = "sub", Company = "company", Stamp = "stamp", Client = "client";
}

/// <summary>Creates DI scopes that act as a given user. Blazor circuits and background jobs use one scope per operation.</summary>
public sealed class ErpScopeFactory(IServiceScopeFactory scopes)
{
    public AsyncServiceScope Create(ErpContext context)
    {
        var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ErpContext>().CopyFrom(context);
        return scope;
    }

    public AsyncServiceScope CreateSystem(Guid tenantId = default, Guid companyId = default) =>
        Create(new ErpContext { TenantId = tenantId, CompanyId = companyId, UserName = "system", DisplayName = "System", IsSystem = true, ApprovalLimit = null });
}

/// <summary>Sign-in and resolution of the acting context. Runs in its own system scope because the tenant is not known yet.</summary>
public sealed class AuthService(ErpScopeFactory scopes, IMemoryCache cache)
{
    private const int MaxFailures = 5;
    private static readonly TimeSpan Lockout = TimeSpan.FromMinutes(15), CacheTime = TimeSpan.FromSeconds(30);
    private static readonly PasswordHasher<User> Hasher = new();
    private static readonly string DummyHash = Hasher.HashPassword(new User(), Guid.NewGuid().ToString());

    public static string Hash(string secret) => Hasher.HashPassword(new User(), secret);
    private static bool Verify(string hash, string secret) => Hasher.VerifyHashedPassword(new User(), hash, secret) != PasswordVerificationResult.Failed;
    public static string NewSecret() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));

    public static void CheckPassword(string password)
    {
        if (password.Length < 10) throw new ValidationException("The password needs at least 10 characters.");
    }

    /// <summary>Returns null when the credentials are wrong or the account is locked.</summary>
    public async Task<ClaimsPrincipal?> SignInAsync(string userName, string password, string scheme, CancellationToken ct = default)
    {
        await using var scope = scopes.CreateSystem();
        var db = scope.ServiceProvider.GetRequiredService<ErpDbContext>();
        var name = userName.Trim().ToLowerInvariant();
        var user = await db.Set<User>().IgnoreQueryFilters().FirstOrDefaultAsync(u => u.UserName == name, ct);
        if (user is null || !user.Active || user.LockedUntil > DateTime.UtcNow)
        {
            Verify(DummyHash, password); // same cost, so response time does not reveal which names exist
            return null;
        }
        scope.ServiceProvider.GetRequiredService<ErpContext>().TenantId = user.TenantId;
        if (!Verify(user.PasswordHash, password))
        {
            if (++user.FailedLogins >= MaxFailures) { user.LockedUntil = DateTime.UtcNow + Lockout; user.FailedLogins = 0; }
            await db.SaveChangesAsync(ct);
            return null;
        }
        if (user.FailedLogins > 0 || user.LockedUntil is not null)
        {
            user.FailedLogins = 0; user.LockedUntil = null;
            await db.SaveChangesAsync(ct);
        }
        return Principal(user.Id, user.UserName, user.DefaultCompanyId, user.SecurityStamp, scheme);
    }

    public static ClaimsPrincipal Principal(Guid id, string name, Guid company, string stamp, string scheme) => new(new ClaimsIdentity(
        [new(ErpClaims.UserId, id.ToString()), new(ClaimTypes.Name, name), new(ErpClaims.Company, company.ToString()), new(ErpClaims.Stamp, stamp)], scheme));

    public async Task<ClaimsPrincipal?> SignInClientAsync(string clientId, string secret, string scheme, CancellationToken ct = default)
    {
        await using var scope = scopes.CreateSystem();
        var client = await scope.ServiceProvider.GetRequiredService<ErpDbContext>().Set<ApiClient>().IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(c => c.ClientId == clientId, ct);
        if (client is null || !client.Active) { Verify(DummyHash, secret); return null; }
        if (!Verify(client.SecretHash, secret)) return null;
        return new ClaimsPrincipal(new ClaimsIdentity([new(ErpClaims.Client, client.Id.ToString()), new(ClaimTypes.Name, client.Name), new(ErpClaims.Company, client.CompanyId.ToString())], scheme));
    }

    /// <summary>Resolves current rights. Cached briefly, so a revoked user loses access within seconds.</summary>
    public async Task<ErpContext?> ResolveAsync(ClaimsPrincipal principal, string channel, CancellationToken ct = default)
    {
        if (principal.Identity?.IsAuthenticated != true) return null;
        Guid.TryParse(principal.FindFirstValue(ErpClaims.Company), out var company);
        if (Guid.TryParse(principal.FindFirstValue(ErpClaims.Client), out var clientId))
            return await cache.GetOrCreateAsync($"ctx:c:{clientId}", async e => { e.AbsoluteExpirationRelativeToNow = CacheTime; return await LoadClientAsync(clientId, ct); });
        if (!Guid.TryParse(principal.FindFirstValue(ErpClaims.UserId), out var userId)) return null;
        var stamp = principal.FindFirstValue(ErpClaims.Stamp);
        var entry = await cache.GetOrCreateAsync($"ctx:u:{userId}:{company}", async e => { e.AbsoluteExpirationRelativeToNow = CacheTime; return await LoadUserAsync(userId, company, ct); });
        if (entry is not { } found || found.Stamp != stamp) return null;
        var copy = new ErpContext();
        copy.CopyFrom(found.Context);
        copy.Channel = channel;
        return copy;
    }

    private async Task<(ErpContext Context, string Stamp)?> LoadUserAsync(Guid id, Guid company, CancellationToken ct)
    {
        await using var scope = scopes.CreateSystem();
        var db = scope.ServiceProvider.GetRequiredService<ErpDbContext>();
        var u = await db.Set<User>().IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.Active, ct);
        if (u is null) return null;
        if (company == Guid.Empty || (u.CompanyIds.Count > 0 && !u.CompanyIds.Contains(company))) company = u.DefaultCompanyId;
        var tenant = u.TenantId;
        if (!await db.Set<Company>().IgnoreQueryFilters().AnyAsync(c => c.Id == company && c.TenantId == tenant, ct)) company = u.DefaultCompanyId;
        var ids = u.RoleIds;
        var roles = await db.Set<Role>().IgnoreQueryFilters().AsNoTracking().Where(r => r.TenantId == tenant && ids.Contains(r.Id)).ToListAsync(ct);
        return (new ErpContext
        {
            TenantId = tenant, CompanyId = company, BranchId = u.BranchId, UserId = u.Id, UserName = u.UserName, DisplayName = u.DisplayName,
            Permissions = [.. roles.SelectMany(r => r.Permissions).Distinct()], RoleIds = [.. roles.Select(r => r.Id)],
            ApprovalLimit = roles.Count == 0 ? 0 : roles.Any(r => r.ApprovalLimit is null) ? null : roles.Max(r => r.ApprovalLimit)
        }, u.SecurityStamp);
    }

    private async Task<ErpContext?> LoadClientAsync(Guid id, CancellationToken ct)
    {
        await using var scope = scopes.CreateSystem();
        var db = scope.ServiceProvider.GetRequiredService<ErpDbContext>();
        var c = await db.Set<ApiClient>().IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.Active, ct);
        if (c is null) return null;
        var role = await db.Set<Role>().IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(r => r.Id == c.RoleId && r.TenantId == c.TenantId, ct);
        return role is null ? null : new ErpContext
        {
            TenantId = c.TenantId, CompanyId = c.CompanyId, UserId = c.Id, UserName = c.ClientId, DisplayName = c.Name, Permissions = role.Permissions,
            RoleIds = [role.Id], ApprovalLimit = role.ApprovalLimit, Channel = "api"
        };
    }

    public void Forget(Guid userId, Guid company) => cache.Remove($"ctx:u:{userId}:{company}");
}

/// <summary>Administration of users, roles and API clients.</summary>
public sealed class UserService(ErpDbContext db, ErpContext ctx, AuthService auth)
{
    public async Task<List<User>> UsersAsync(CancellationToken ct = default)
    {
        ctx.Require("platform.users.read");
        return await db.Set<User>().AsNoTracking().OrderBy(u => u.UserName).ToListAsync(ct);
    }

    public Task<List<Role>> RolesAsync(CancellationToken ct = default)
    {
        ctx.Require("platform.users.read");
        return db.Set<Role>().AsNoTracking().OrderBy(r => r.Name).ToListAsync(ct);
    }

    public async Task SaveUserAsync(User input, string? password, CancellationToken ct = default)
    {
        ctx.Require("platform.users.update");
        var name = input.UserName.Trim().ToLowerInvariant();
        if (name.Length < 3) throw new ValidationException("The user name needs at least 3 characters.");
        var roleIds = input.RoleIds;
        var granted = (await db.Set<Role>().AsNoTracking().Where(r => roleIds.Contains(r.Id)).ToListAsync(ct)).SelectMany(r => r.Permissions);
        CheckGrant(granted);
        var u = await db.Set<User>().FirstOrDefaultAsync(x => x.Id == input.Id, ct);
        if (u is null)
        {
            if (string.IsNullOrEmpty(password)) throw new ValidationException("Set a password for the new user.");
            if (await db.Set<User>().IgnoreQueryFilters().AnyAsync(x => x.UserName == name, ct)) throw new ConflictException("The user name is already taken.");
            u = new User { UserName = name, DefaultCompanyId = ctx.CompanyId };
            db.Add(u);
        }
        if (!string.IsNullOrEmpty(password)) { AuthService.CheckPassword(password); u.PasswordHash = AuthService.Hash(password); u.SecurityStamp = Guid.NewGuid().ToString("N"); }
        if (!input.Active && u.Active) u.SecurityStamp = Guid.NewGuid().ToString("N");
        (u.DisplayName, u.Email, u.Active, u.RoleIds, u.BranchId) = (input.DisplayName, input.Email, input.Active, [.. input.RoleIds], input.BranchId);
        await db.SaveChangesAsync(ct);
        auth.Forget(u.Id, u.DefaultCompanyId);
    }

    public async Task SaveRoleAsync(Role input, CancellationToken ct = default)
    {
        ctx.Require("platform.users.update");
        if (string.IsNullOrWhiteSpace(input.Name)) throw new ValidationException("Name is required.");
        CheckGrant(input.Permissions);
        var r = await db.Set<Role>().FirstOrDefaultAsync(x => x.Id == input.Id, ct);
        if (r is null) db.Add(r = new Role());
        (r.Name, r.Description, r.Permissions, r.ApprovalLimit) = (input.Name.Trim(), input.Description, [.. input.Permissions], input.ApprovalLimit);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Nobody can hand out rights they do not hold.</summary>
    private void CheckGrant(IEnumerable<string> permissions)
    {
        foreach (var p in permissions)
            if (!ctx.Can(p)) throw new ForbiddenException($"You cannot grant '{p}' because you do not hold it.");
    }

    public async Task ChangePasswordAsync(string current, string next, CancellationToken ct = default)
    {
        var id = ctx.UserId;
        var u = await db.Set<User>().FirstAsync(x => x.Id == id, ct);
        if (await auth.SignInAsync(u.UserName, current, "check", ct) is null) throw new ValidationException("The current password is wrong.");
        AuthService.CheckPassword(next);
        u.PasswordHash = AuthService.Hash(next);
        u.SecurityStamp = Guid.NewGuid().ToString("N");
        await db.SaveChangesAsync(ct);
        auth.Forget(u.Id, ctx.CompanyId);
    }

    /// <summary>Creates a machine client. The secret is returned once and stored only as a hash.</summary>
    public async Task<(string ClientId, string Secret)> CreateClientAsync(string name, Guid roleId, CancellationToken ct = default)
    {
        ctx.Require("platform.users.update");
        var role = await db.Set<Role>().AsNoTracking().FirstOrDefaultAsync(r => r.Id == roleId, ct) ?? throw new NotFoundException("Role was not found.");
        CheckGrant(role.Permissions);
        var secret = AuthService.NewSecret();
        var c = new ApiClient { ClientId = "erp_" + Guid.NewGuid().ToString("N")[..16], Name = name, RoleId = roleId, CompanyId = ctx.CompanyId, SecretHash = AuthService.Hash(secret) };
        db.Add(c);
        await db.SaveChangesAsync(ct);
        return (c.ClientId, secret);
    }
}
