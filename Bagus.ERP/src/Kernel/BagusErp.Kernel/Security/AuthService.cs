using System.Security.Claims;
using System.Security.Cryptography;
using BagusErp.Abstractions;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Platform;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;

namespace BagusErp.Kernel.Security;

public static class ErpClaims
{
    public const string UserId = "sub", Company = "company", Stamp = "stamp", Client = "client", Method = "amr";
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

/// <summary>Either a principal, or a ticket that asks for the second factor, or neither when the credentials are wrong.</summary>
public sealed record SignInOutcome(ClaimsPrincipal? Principal, string? MfaTicket = null)
{
    public static readonly SignInOutcome Refused = new((ClaimsPrincipal?)null);
}

/// <summary>Sign-in and resolution of the acting context. Runs in its own system scope because the tenant is not known yet.</summary>
public sealed class AuthService(ErpScopeFactory scopes, IMemoryCache cache, MfaProtector mfa, IConfiguration config)
{
    public const string SingleSignOn = "sso";
    public bool RequireMfa => config.GetValue("Security:RequireMfa", false);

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

    internal static void Failed(User u)
    {
        if (++u.FailedLogins < MaxFailures) return;
        (u.LockedUntil, u.FailedLogins) = (DateTime.UtcNow + Lockout, 0);
    }

    /// <summary>Refused when the credentials are wrong or the account is locked. A user with a second factor needs a code as well.</summary>
    public async Task<SignInOutcome> SignInAsync(string userName, string password, string scheme, string? code = null, CancellationToken ct = default)
    {
        await using var scope = scopes.CreateSystem();
        var db = scope.ServiceProvider.GetRequiredService<ErpDbContext>();
        var name = userName.Trim().ToLowerInvariant();
        var user = await db.Set<User>().IgnoreQueryFilters().FirstOrDefaultAsync(u => u.UserName == name, ct);
        if (user is null || !user.Active || user.LockedUntil > DateTime.UtcNow)
        {
            Verify(DummyHash, password); // same cost, so response time does not reveal which names exist
            return SignInOutcome.Refused;
        }
        scope.ServiceProvider.GetRequiredService<ErpContext>().TenantId = user.TenantId;
        if (!Verify(user.PasswordHash, password))
        {
            Failed(user);
            await db.SaveChangesAsync(ct);
            return SignInOutcome.Refused;
        }
        // A right password alone does not clear the failure count, otherwise codes could be guessed without end.
        if (user.MfaSecret is not null && string.IsNullOrWhiteSpace(code)) return new(null, mfa.Ticket(user.Id, user.SecurityStamp));
        return new(await FinishAsync(db, user, code, scheme, ct));
    }

    /// <summary>Second step of the browser sign-in.</summary>
    public async Task<ClaimsPrincipal?> VerifyAsync(string? ticket, string? code, string scheme, CancellationToken ct = default)
    {
        if (mfa.Open(ticket) is not { } t) return null;
        await using var scope = scopes.CreateSystem();
        var db = scope.ServiceProvider.GetRequiredService<ErpDbContext>();
        var user = await db.Set<User>().IgnoreQueryFilters().FirstOrDefaultAsync(u => u.Id == t.User, ct);
        if (user is null || !user.Active || user.SecurityStamp != t.Stamp || user.LockedUntil > DateTime.UtcNow) return null;
        scope.ServiceProvider.GetRequiredService<ErpContext>().TenantId = user.TenantId;
        return await FinishAsync(db, user, code, scheme, ct);
    }

    private async Task<ClaimsPrincipal?> FinishAsync(ErpDbContext db, User user, string? code, string scheme, CancellationToken ct)
    {
        var ok = user.MfaSecret is null || mfa.Use(user, code);
        if (!ok) Failed(user);
        else if (user.FailedLogins > 0 || user.LockedUntil is not null) (user.FailedLogins, user.LockedUntil) = (0, null);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return null; } // the same code in two requests at once: only one may win
        return ok ? Principal(user.Id, user.UserName, user.DefaultCompanyId, user.SecurityStamp, scheme) : null;
    }

    /// <summary>
    /// Finds the user of an identity provider: by its stable subject, or on the first visit by a verified email address that exactly one
    /// account has. Creates the user when Oidc:AutoCreateRole names a role. The provider is responsible for a second factor.
    /// </summary>
    public async Task<ClaimsPrincipal?> SignInExternalAsync(string issuer, string subject, string? email, bool emailVerified, string? displayName, string scheme, CancellationToken ct = default)
    {
        await using var scope = scopes.CreateSystem();
        var db = scope.ServiceProvider.GetRequiredService<ErpDbContext>();
        var id = $"{issuer}|{subject}";
        if (subject.Length == 0 || id.Length > 400) return null;
        var user = await db.Set<User>().IgnoreQueryFilters().FirstOrDefaultAsync(u => u.ExternalId == id, ct);
        if (user is null && emailVerified && !string.IsNullOrWhiteSpace(email))
        {
            var mail = email.Trim().ToLowerInvariant();
            var same = await db.Set<User>().IgnoreQueryFilters().Where(u => u.Email.ToLower() == mail).OrderBy(u => u.Id).Take(2).ToListAsync(ct);
            if (same.Count == 1 && same[0].ExternalId is null) user = same[0];
            else if (same.Count == 0 && config["Oidc:AutoCreateRole"] is { Length: > 0 } roleName)
            {
                var roles = await db.Set<Role>().IgnoreQueryFilters().AsNoTracking().Where(r => r.Name == roleName).OrderBy(r => r.Id).Take(2).ToListAsync(ct);
                if (roles.Count != 1 || await db.Set<User>().IgnoreQueryFilters().AnyAsync(u => u.UserName == mail, ct)) return null;
                var tenant = roles[0].TenantId;
                var company = await db.Set<Company>().IgnoreQueryFilters().Where(c => c.TenantId == tenant && c.Active).OrderBy(c => c.Id).Select(c => c.Id).FirstAsync(ct);
                user = new User { TenantId = tenant, UserName = mail, Email = mail, DisplayName = displayName is { Length: > 0 } ? displayName : mail, DefaultCompanyId = company, RoleIds = [roles[0].Id] };
                db.Add(user);
            }
        }
        if (user is null || !user.Active) return null;
        scope.ServiceProvider.GetRequiredService<ErpContext>().TenantId = user.TenantId;
        if (user.ExternalId is null) { user.ExternalId = id; await db.SaveChangesAsync(ct); }
        var p = Principal(user.Id, user.UserName, user.DefaultCompanyId, user.SecurityStamp, scheme);
        ((ClaimsIdentity)p.Identity!).AddClaim(new(ErpClaims.Method, SingleSignOn));
        return p;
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
        if (RequireMfa && !found.HasMfa && principal.FindFirstValue(ErpClaims.Method) is not (SingleSignOn or PasskeyService.Method)) (copy.Permissions, copy.MustEnrollMfa) = ([], true);
        return copy;
    }

    /// <summary>Current rights of a user, for work done on their behalf in the background. Null when the account is inactive.</summary>
    public async Task<ErpContext?> ContextOfAsync(Guid user, Guid company, CancellationToken ct = default) => (await LoadUserAsync(user, company, ct))?.Context ?? await LoadClientAsync(user, ct);

    private async Task<(ErpContext Context, string Stamp, bool HasMfa)?> LoadUserAsync(Guid id, Guid company, CancellationToken ct)
    {
        await using var scope = scopes.CreateSystem();
        var db = scope.ServiceProvider.GetRequiredService<ErpDbContext>();
        var u = await db.Set<User>().IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.Active, ct);
        if (u is null) return null;
        if (company == Guid.Empty || (u.CompanyIds.Count > 0 && !u.CompanyIds.Contains(company))) company = u.DefaultCompanyId;
        var tenant = u.TenantId;
        if (!await db.Set<Company>().IgnoreQueryFilters().AnyAsync(c => c.Id == company && c.TenantId == tenant, ct)) company = u.DefaultCompanyId;
        var zone = await db.Set<Company>().IgnoreQueryFilters().Where(c => c.Id == company).Select(c => c.TimeZone).FirstOrDefaultAsync(ct);
        var ids = u.RoleIds;
        var roles = await db.Set<Role>().IgnoreQueryFilters().AsNoTracking().Where(r => r.TenantId == tenant && ids.Contains(r.Id)).ToListAsync(ct);
        return (new ErpContext
        {
            TimeZone = Zone(zone), TenantId = tenant, CompanyId = company, BranchId = u.BranchId, UserId = u.Id, UserName = u.UserName, DisplayName = u.DisplayName,
            Permissions = [.. roles.SelectMany(r => r.Permissions).Distinct()], RoleIds = [.. roles.Select(r => r.Id)],
            ApprovalLimit = roles.Count == 0 ? 0 : roles.Any(r => r.ApprovalLimit is null) ? null : roles.Max(r => r.ApprovalLimit)
        }, u.SecurityStamp, u.MfaSecret is not null);
    }

    private static string Zone(string? zone) => ErpClock.IsValid(zone) ? zone! : ErpClock.DefaultTimeZone;

    private async Task<ErpContext?> LoadClientAsync(Guid id, CancellationToken ct)
    {
        await using var scope = scopes.CreateSystem();
        var db = scope.ServiceProvider.GetRequiredService<ErpDbContext>();
        var c = await db.Set<ApiClient>().IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.Active, ct);
        if (c is null) return null;
        var role = await db.Set<Role>().IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(r => r.Id == c.RoleId && r.TenantId == c.TenantId, ct);
        var zone = await db.Set<Company>().IgnoreQueryFilters().Where(x => x.Id == c.CompanyId).Select(x => x.TimeZone).FirstOrDefaultAsync(ct);
        return role is null ? null : new ErpContext
        {
            TimeZone = Zone(zone), TenantId = c.TenantId, CompanyId = c.CompanyId, UserId = c.Id, UserName = c.ClientId, DisplayName = c.Name, Permissions = role.Permissions,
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
        (u.DisplayName, u.Email, u.Active, u.RoleIds, u.BranchId, u.PartnerId) = (input.DisplayName, input.Email, input.Active, [.. input.RoleIds], input.BranchId, input.PartnerId);
        if (input.ManagerId != u.ManagerId)
        {
            // Following the managers upwards must end, or a task for "manager" could go round in a circle.
            var chain = await db.Set<User>().AsNoTracking().Where(x => x.ManagerId != null).ToDictionaryAsync(x => x.Id, x => x.ManagerId!.Value, ct);
            for (Guid? m = input.ManagerId; m is { } id; m = chain.TryGetValue(id, out var up) ? up : null)
                if (id == u.Id) throw new ValidationException("A user cannot be their own manager, also not through others.");
            u.ManagerId = input.ManagerId;
        }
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
        if (await auth.SignInAsync(u.UserName, current, "check", null, ct) is { Principal: null, MfaTicket: null }) throw new ValidationException("The current password is wrong.");
        AuthService.CheckPassword(next);
        u.PasswordHash = AuthService.Hash(next);
        u.SecurityStamp = Guid.NewGuid().ToString("N");
        await db.SaveChangesAsync(ct);
        auth.Forget(u.Id, ctx.CompanyId);
    }

    public async Task<bool> EmailNotificationsAsync(bool? set = null, CancellationToken ct = default)
    {
        var id = ctx.UserId;
        var u = await db.Set<User>().FirstAsync(x => x.Id == id, ct);
        if (set is { } on && on != u.EmailNotifications) { u.EmailNotifications = on; await db.SaveChangesAsync(ct); }
        return u.EmailNotifications;
    }

    /// <summary>Creates a machine client for a role by name, and the role too when permissions are given.</summary>
    public async Task<(string ClientId, string Secret)> CreateClientAsync(string name, string role, IReadOnlyList<string>? permissions, CancellationToken ct = default)
    {
        ctx.Require("platform.users.update");
        if (string.IsNullOrWhiteSpace(name)) throw new ValidationException("Name is required.");
        return await db.InTransactionAsync(async () =>
        {
            var found = await db.Set<Role>().AsNoTracking().FirstOrDefaultAsync(r => r.Name == role, ct);
            if (permissions is { Count: > 0 })
            {
                if (found is not null) throw new ConflictException($"The role '{role}' already exists.");
                await SaveRoleAsync(new Role { Name = role, Description = "API client", Permissions = [.. permissions], ApprovalLimit = 0 }, ct);
                found = await db.Set<Role>().AsNoTracking().FirstAsync(r => r.Name == role.Trim(), ct);
            }
            return await CreateClientAsync(name, (found ?? throw new NotFoundException("Role was not found.")).Id, ct);
        }, ct);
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
