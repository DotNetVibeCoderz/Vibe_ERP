using System.Security.Claims;
using BagusErp.Kernel.Security;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.BearerToken;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.Mvc;

namespace BagusErp.Web.Services;

public static class Account
{
    private const string MfaCookie = "bagus.mfa";
    private static string Local(string? url) => url is { Length: > 1 } && url[0] == '/' && url[1] is not ('/' or '\\') ? url : "/";

    /// <summary>A refused sign-in, for the audit of the log (Bagus Toolbox counts them). The password is never written.</summary>
    private static void Refused(HttpContext http, string channel, string? name) =>
        http.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("BagusErp.SignIn")
            .LogWarning("Sign-in refused for {UserName} from {Address} ({Channel})", (name ?? "").Length > 64 ? name![..64] : name, http.Connection.RemoteIpAddress?.ToString(), channel);

    public static void MapAccount(this WebApplication app)
    {
        app.MapPost("/account/login", async (HttpContext http, AuthService auth, [FromForm] string? userName, [FromForm] string? password, [FromForm] string? returnUrl) =>
        {
            var r = await auth.SignInAsync(userName ?? "", password ?? "", CookieAuthenticationDefaults.AuthenticationScheme, null, http.RequestAborted);
            var back = "returnUrl=" + Uri.EscapeDataString(Local(returnUrl));
            if (r.MfaTicket is { } ticket)
            {
                http.Response.Cookies.Append(MfaCookie, ticket, new CookieOptions { HttpOnly = true, Secure = http.Request.IsHttps, SameSite = SameSiteMode.Strict, MaxAge = TimeSpan.FromMinutes(5), Path = "/account", IsEssential = true });
                return Results.LocalRedirect("/login/verify?" + back);
            }
            if (r.Principal is null) { Refused(http, "web", userName); return Results.LocalRedirect("/login?failed=1&" + back); }
            await http.SignInAsync(r.Principal);
            return Results.LocalRedirect(Local(returnUrl));
        }).RequireRateLimiting("login").ExcludeFromDescription();

        app.MapPost("/account/verify", async (HttpContext http, AuthService auth, [FromForm] string? code, [FromForm] string? returnUrl) =>
        {
            var p = await auth.VerifyAsync(http.Request.Cookies[MfaCookie], code, CookieAuthenticationDefaults.AuthenticationScheme, http.RequestAborted);
            if (p is null) { Refused(http, "second factor", null); return Results.LocalRedirect("/login/verify?failed=1&returnUrl=" + Uri.EscapeDataString(Local(returnUrl))); }
            http.Response.Cookies.Delete(MfaCookie, new CookieOptions { Path = "/account" });
            await http.SignInAsync(p);
            return Results.LocalRedirect(Local(returnUrl));
        }).RequireRateLimiting("login").ExcludeFromDescription();

        // Passkeys: the browser asks for options, lets the authenticator sign them, and sends the answer back.
        static string Origin(HttpRequest r) => $"{r.Scheme}://{r.Host}";
        // Only the answer is limited like a password: options cost nothing and reveal nothing.
        app.MapPost("/account/passkey/options", (HttpContext http, PasskeyService keys) => keys.BeginSignIn(Origin(http.Request))).ExcludeFromDescription();
        app.MapPost("/account/passkey/login", async (HttpContext http, PasskeyService keys, PasskeyAnswer body) =>
        {
            var p = await keys.FinishSignInAsync(Origin(http.Request), body.Ticket, body.Answer, CookieAuthenticationDefaults.AuthenticationScheme, http.RequestAborted);
            if (p is null) { Refused(http, "passkey", null); return Results.Json(new { failed = true }, statusCode: 401); }
            await http.SignInAsync(p);
            return Results.Json(new { url = Local(body.ReturnUrl) });
        }).RequireRateLimiting("login").ExcludeFromDescription();

        app.MapGet("/account/sso", (string? returnUrl, IConfiguration config) =>
            Sso.Enabled(config) ? Results.Challenge(new AuthenticationProperties { RedirectUri = Local(returnUrl) }, [Sso.Scheme]) : Results.NotFound()).RequireRateLimiting("login").ExcludeFromDescription();

        app.MapPost("/account/logout", async (HttpContext http) => { await http.SignOutAsync(); return Results.LocalRedirect("/login"); }).ExcludeFromDescription();

        app.MapPost("/account/company", async (HttpContext http, [FromForm] Guid company) =>
        {
            // The resolver falls back to the default company when the user may not switch to this one.
            if (http.User.FindFirstValue(ErpClaims.UserId) is { } id && Guid.TryParse(id, out var user))
            {
                var p = AuthService.Principal(user, http.User.Identity!.Name ?? "", company, http.User.FindFirstValue(ErpClaims.Stamp) ?? "", CookieAuthenticationDefaults.AuthenticationScheme);
                if (http.User.FindFirst(ErpClaims.Method) is { } method) ((ClaimsIdentity)p.Identity!).AddClaim(new(method.Type, method.Value));
                await http.SignInAsync(p);
            }
            return Results.LocalRedirect("/");
        }).RequireAuthorization().ExcludeFromDescription();

        app.MapGet("/account/culture", (HttpContext http, string culture, string? returnUrl) =>
        {
            if (Program.Cultures.ContainsKey(culture))
                http.Response.Cookies.Append(CookieRequestCultureProvider.DefaultCookieName, CookieRequestCultureProvider.MakeCookieValue(new RequestCulture(Program.Cultures[culture])), new CookieOptions { MaxAge = TimeSpan.FromDays(365), SameSite = SameSiteMode.Lax, IsEssential = true });
            return Results.LocalRedirect(Local(returnUrl));
        }).ExcludeFromDescription();

        app.MapPost("/api/token", async (HttpContext http, AuthService auth, TokenRequest r) =>
        {
            const string scheme = BearerTokenDefaults.AuthenticationScheme;
            var outcome = r.GrantType switch
            {
                "client_credentials" => new(await auth.SignInClientAsync(r.ClientId ?? "", r.ClientSecret ?? "", scheme, http.RequestAborted)),
                "password" => await auth.SignInAsync(r.UserName ?? "", r.Password ?? "", scheme, r.Otp, http.RequestAborted),
                _ => SignInOutcome.Refused
            };
            if (outcome.MfaTicket is not null) return Results.Problem("Send the code of the authenticator app as 'otp'.", statusCode: 401, title: "mfa_required");
            var p = outcome.Principal;
            if (p is null) Refused(http, "api", r.GrantType == "password" ? r.UserName : r.ClientId);
            return p is null ? Results.Problem("The credentials are not valid.", statusCode: 401, title: "unauthorized") : Results.SignIn(p, authenticationScheme: scheme);
        }).AllowAnonymous().DisableAntiforgery().RequireRateLimiting("login").WithTags("Authentication").WithSummary("Get a bearer token with client_credentials or password");
    }
}

public sealed record TokenRequest(string GrantType, string? ClientId = null, string? ClientSecret = null, string? UserName = null, string? Password = null, string? Otp = null);

/// <summary>API calls that use the browser cookie must come from our own pages. Bearer tokens are not affected.</summary>
public sealed class SameOriginApi(RequestDelegate next)
{
    public Task InvokeAsync(HttpContext http)
    {
        var r = http.Request;
        if (r.Path.StartsWithSegments("/api") && !HttpMethods.IsGet(r.Method) && !HttpMethods.IsHead(r.Method) && !HttpMethods.IsOptions(r.Method) && r.Headers.Authorization.Count == 0 && r.Cookies.Count > 0)
        {
            var site = r.Headers["Sec-Fetch-Site"].ToString();
            var same = site.Length > 0 ? site is "same-origin" or "none" : r.Headers.Origin.ToString() is var o && (o.Length == 0 || (Uri.TryCreate(o, UriKind.Absolute, out var u) && u.Authority == r.Host.Value));
            if (!same) { http.Response.StatusCode = 403; return Task.CompletedTask; }
        }
        return next(http);
    }
}

public sealed record PasskeyAnswer(string Ticket, System.Text.Json.JsonElement Answer, string? ReturnUrl);
