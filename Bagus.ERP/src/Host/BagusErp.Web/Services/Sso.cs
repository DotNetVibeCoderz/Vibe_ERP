using BagusErp.Kernel.Security;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;

namespace BagusErp.Web.Services;

/// <summary>
/// Single sign-on with any OpenID Connect provider (Entra ID, Google Workspace, Keycloak). Reads Oidc (Authority, ClientId, ClientSecret, Name,
/// Scopes, TrustEmail, AutoCreateRole, RequireHttps). Users and their roles stay in Bagus ERP.
/// </summary>
public static class Sso
{
    public const string Scheme = "oidc";
    public static bool Enabled(IConfiguration config) => config["Oidc:Authority"] is { Length: > 0 };

    public static AuthenticationBuilder AddSso(this AuthenticationBuilder auth, IConfiguration config)
    {
        if (!Enabled(config)) return auth;
        var s = config.GetSection("Oidc");
        return auth.AddOpenIdConnect(Scheme, o =>
        {
            (o.Authority, o.ClientId, o.ClientSecret) = (s["Authority"], s["ClientId"], s["ClientSecret"]);
            o.RequireHttpsMetadata = s.GetValue("RequireHttps", true);
            // The query response works with SameSite=Lax cookies; a form post from another site would not.
            (o.ResponseType, o.ResponseMode, o.UsePkce, o.MapInboundClaims, o.SaveTokens) = ("code", "query", true, false, false);
            (o.CorrelationCookie.SameSite, o.NonceCookie.SameSite) = (SameSiteMode.Lax, SameSiteMode.Lax);
            if (!o.RequireHttpsMetadata) (o.CorrelationCookie.SecurePolicy, o.NonceCookie.SecurePolicy) = (CookieSecurePolicy.SameAsRequest, CookieSecurePolicy.SameAsRequest); // local tests without TLS
            o.SignInScheme = CookieAuthenticationDefaults.AuthenticationScheme;
            o.Scope.Clear();
            foreach (var scope in (s["Scopes"] ?? "openid profile email").Split(' ', StringSplitOptions.RemoveEmptyEntries)) o.Scope.Add(scope);
            o.Events.OnTokenValidated = async c =>
            {
                string? Claim(string type) => c.Principal?.FindFirst(type)?.Value;
                // Some providers never send email_verified. TrustEmail is for those that check addresses themselves.
                var verified = bool.TryParse(Claim("email_verified"), out var v) ? v : s.GetValue("TrustEmail", false);
                var p = await c.HttpContext.RequestServices.GetRequiredService<AuthService>().SignInExternalAsync(
                    c.SecurityToken.Issuer, Claim("sub") ?? "", Claim("email"), verified, Claim("name"), CookieAuthenticationDefaults.AuthenticationScheme, c.HttpContext.RequestAborted);
                if (p is null) c.Fail("No matching user.");
                else c.Principal = p;
            };
            o.Events.OnRemoteFailure = c =>
            {
                c.HttpContext.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Sso").LogWarning("Single sign-on failed: {Message}", c.Failure?.Message);
                c.Response.Redirect("/login?failed=sso");
                c.HandleResponse();
                return Task.CompletedTask;
            };
        });
    }
}
