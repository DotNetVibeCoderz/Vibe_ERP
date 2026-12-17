using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using BagusErp.Abstractions;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Platform;
using Fido2NetLib;
using Fido2NetLib.Objects;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using ValidationException = BagusErp.Abstractions.ValidationException;

namespace BagusErp.Kernel.Security;

/// <summary>A passkey of a user: the public key of a credential that lives on their phone, computer or security key.</summary>
public sealed class Passkey : Entity
{
    public Guid UserId { get; set; }
    [MaxLength(512)] public string CredentialId { get; set; } = "";
    public byte[] PublicKey { get; set; } = [];
    public long SignCount { get; set; }
    [MaxLength(100)] public string Name { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public DateTime? LastUsedAt { get; set; }
}

public sealed record NewPasskey(string Ticket, JsonElement Answer, string? Name);
public sealed record PasskeyInfo(Guid Id, string Name, DateTime CreatedAt, DateTime? LastUsedAt);
/// <param name="Ticket">The challenge, sealed by the server: sent back with the answer, so no state is kept between the two calls.</param>
public sealed record PasskeyChallenge(string Ticket, JsonElement Options);

/// <summary>
/// Passkeys (WebAuthn) as a way to sign in without a password. They count as two factors, so a user with a passkey is not asked for a
/// code. The relying party is the host of the request unless Passkeys:Domain is set.
/// </summary>
public sealed class PasskeyService(ErpScopeFactory scopes, IDataProtectionProvider protection, IConfiguration config)
{
    public const string Method = "passkey";
    private readonly ITimeLimitedDataProtector _seal = protection.CreateProtector("bagus.passkeys").ToTimeLimitedDataProtector();

    private Fido2 Fido(string origin)
    {
        var uri = new Uri(origin);
        var domain = config["Passkeys:Domain"] is { Length: > 0 } d ? d : uri.Host;
        return new Fido2(new Fido2Configuration { RPID = domain, RPName = "Bagus ERP", Origins = new HashSet<string>([origin.TrimEnd('/')]) }, null!);
    }

    private string Seal(string kind, string json) => _seal.Protect($"{kind}\n{json}", TimeSpan.FromMinutes(5));
    private string Open(string kind, string ticket)
    {
        string text;
        try { text = _seal.Unprotect(ticket); } catch (System.Security.Cryptography.CryptographicException) { throw new ValidationException("The passkey request expired. Try again."); }
        var cut = text.IndexOf('\n');
        if (cut < 0 || text[..cut] != kind) throw new ValidationException("The passkey request expired. Try again.");
        return text[(cut + 1)..];
    }

    private static JsonElement Element(string json) => JsonDocument.Parse(json).RootElement.Clone();
    public static byte[] FromUrl(string id) => Convert.FromBase64String(id.Replace('-', '+').Replace('_', '/') + new string('=', (4 - id.Length % 4) % 4));
    public static string Url(byte[] id) => Convert.ToBase64String(id).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public async Task<List<PasskeyInfo>> ListAsync(ErpContext who, CancellationToken ct = default)
    {
        await using var scope = scopes.CreateSystem();
        var user = who.UserId;
        return await scope.ServiceProvider.GetRequiredService<ErpDbContext>().Set<Passkey>().AsNoTracking().Where(p => p.UserId == user).OrderBy(p => p.CreatedAt).Select(p => new PasskeyInfo(p.Id, p.Name, p.CreatedAt, p.LastUsedAt)).ToListAsync(ct);
    }

    public async Task<PasskeyChallenge> BeginAddAsync(ErpContext who, string origin, CancellationToken ct = default)
    {
        await using var scope = scopes.CreateSystem();
        var db = scope.ServiceProvider.GetRequiredService<ErpDbContext>();
        // API clients have no user row, so only people get here.
        var user = await db.Set<User>().IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(u => u.Id == who.UserId, ct) ?? throw new ForbiddenException("Only a signed-in person can add a passkey.");
        var existing = await db.Set<Passkey>().AsNoTracking().Where(p => p.UserId == user.Id).Select(p => p.CredentialId).ToListAsync(ct);
        var options = Fido(origin).RequestNewCredential(new RequestNewCredentialParams
        {
            User = new Fido2User { Id = user.Id.ToByteArray(), Name = user.UserName, DisplayName = user.DisplayName },
            ExcludeCredentials = [.. existing.Select(c => new PublicKeyCredentialDescriptor(FromUrl(c)))],
            AuthenticatorSelection = new AuthenticatorSelection { ResidentKey = ResidentKeyRequirement.Required, UserVerification = UserVerificationRequirement.Required },
            AttestationPreference = AttestationConveyancePreference.None
        });
        var json = options.ToJson();
        return new(Seal("add:" + user.Id, json), Element(json));
    }

    public async Task<PasskeyInfo> FinishAddAsync(ErpContext who, string origin, string ticket, JsonElement answer, string? name, CancellationToken ct = default)
    {
        var options = CredentialCreateOptions.FromJson(Open("add:" + who.UserId, ticket));
        var response = answer.Deserialize<AuthenticatorAttestationRawResponse>() ?? throw new ValidationException("The passkey answer is empty.");
        await using var scope = scopes.CreateSystem();
        var db = scope.ServiceProvider.GetRequiredService<ErpDbContext>();
        RegisteredPublicKeyCredential made;
        try
        {
            made = await Fido(origin).MakeNewCredentialAsync(new MakeNewCredentialParams
            {
                AttestationResponse = response, OriginalOptions = options,
                IsCredentialIdUniqueToUserCallback = async (args, c) => { var id = Url(args.CredentialId); return !await db.Set<Passkey>().AnyAsync(p => p.CredentialId == id, c); }
            }, ct);
        }
        catch (Fido2VerificationException e) { throw new ValidationException($"The passkey was refused: {e.Message}"); }
        var key = new Passkey { UserId = who.UserId, CredentialId = Url(made.Id), PublicKey = made.PublicKey, SignCount = made.SignCount, Name = string.IsNullOrWhiteSpace(name) ? "Passkey" : name.Trim()[..Math.Min(100, name.Trim().Length)], CreatedAt = DateTime.UtcNow };
        db.Add(key);
        await db.SaveChangesAsync(ct);
        return new(key.Id, key.Name, key.CreatedAt, null);
    }

    public async Task RemoveAsync(ErpContext who, Guid id, CancellationToken ct = default)
    {
        await using var scope = scopes.CreateSystem();
        var user = who.UserId;
        if (await scope.ServiceProvider.GetRequiredService<ErpDbContext>().Set<Passkey>().Where(p => p.Id == id && p.UserId == user).ExecuteDeleteAsync(ct) == 0) throw new NotFoundException("Record was not found.");
    }

    /// <summary>Options for signing in; any passkey of this site may answer, so the user name is not needed.</summary>
    public PasskeyChallenge BeginSignIn(string origin)
    {
        var options = Fido(origin).GetAssertionOptions(new GetAssertionOptionsParams { AllowedCredentials = [], UserVerification = UserVerificationRequirement.Required });
        var json = options.ToJson();
        return new(Seal("sign-in", json), Element(json));
    }

    /// <summary>Checks the answer of the authenticator and returns the user's principal, or null.</summary>
    public async Task<ClaimsPrincipal?> FinishSignInAsync(string origin, string ticket, JsonElement answer, string scheme, CancellationToken ct = default)
    {
        var options = AssertionOptions.FromJson(Open("sign-in", ticket));
        var response = answer.Deserialize<AuthenticatorAssertionRawResponse>() ?? throw new ValidationException("The passkey answer is empty.");
        await using var scope = scopes.CreateSystem();
        var db = scope.ServiceProvider.GetRequiredService<ErpDbContext>();
        var id = Url(response.RawId);
        var key = await db.Set<Passkey>().FirstOrDefaultAsync(p => p.CredentialId == id, ct);
        if (key is null) return null;
        var user = await db.Set<User>().IgnoreQueryFilters().FirstOrDefaultAsync(u => u.Id == key.UserId, ct);
        if (user is null || !user.Active || user.LockedUntil > DateTime.UtcNow) return null;
        try
        {
            var result = await Fido(origin).MakeAssertionAsync(new MakeAssertionParams
            {
                AssertionResponse = response, OriginalOptions = options, StoredPublicKey = key.PublicKey, StoredSignatureCounter = (uint)key.SignCount,
                IsUserHandleOwnerOfCredentialIdCallback = (args, _) => Task.FromResult(args.UserHandle.AsSpan().SequenceEqual(user.Id.ToByteArray()))
            }, ct);
            (key.SignCount, key.LastUsedAt) = (result.SignCount, DateTime.UtcNow);
        }
        catch (Fido2VerificationException) { return null; }
        await db.SaveChangesAsync(ct);
        var p = AuthService.Principal(user.Id, user.UserName, user.DefaultCompanyId, user.SecurityStamp, scheme);
        ((ClaimsIdentity)p.Identity!).AddClaim(new(ErpClaims.Method, Method));
        return p;
    }
}
