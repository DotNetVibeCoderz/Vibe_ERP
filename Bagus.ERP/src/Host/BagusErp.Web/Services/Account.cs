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
    private static string Local(string? url) => url is { Length: > 1 } && url[0] == '/' && url[1] is not ('/' or '\\') ? url : "/";

    public static void MapAccount(this WebApplication app)
    {
        app.MapPost("/account/login", async (HttpContext http, AuthService auth, [FromForm] string? userName, [FromForm] string? password, [FromForm] string? returnUrl) =>
        {
            var p = await auth.SignInAsync(userName ?? "", password ?? "", CookieAuthenticationDefaults.AuthenticationScheme, http.RequestAborted);
            if (p is null) return Results.LocalRedirect("/login?failed=1&returnUrl=" + Uri.EscapeDataString(Local(returnUrl)));
            await http.SignInAsync(p);
            return Results.LocalRedirect(Local(returnUrl));
        }).RequireRateLimiting("login").ExcludeFromDescription();

        app.MapPost("/account/logout", async (HttpContext http) => { await http.SignOutAsync(); return Results.LocalRedirect("/login"); }).ExcludeFromDescription();

        app.MapPost("/account/company", async (HttpContext http, [FromForm] Guid company) =>
        {
            // The resolver falls back to the default company when the user may not switch to this one.
            if (http.User.FindFirstValue(ErpClaims.UserId) is { } id && Guid.TryParse(id, out var user))
                await http.SignInAsync(AuthService.Principal(user, http.User.Identity!.Name ?? "", company, http.User.FindFirstValue(ErpClaims.Stamp) ?? "", CookieAuthenticationDefaults.AuthenticationScheme));
            return Results.LocalRedirect("/");
        }).RequireAuthorization().ExcludeFromDescription();

        app.MapGet("/account/culture", (HttpContext http, string culture, string? returnUrl) =>
        {
            if (culture is "id" or "en")
                http.Response.Cookies.Append(CookieRequestCultureProvider.DefaultCookieName, CookieRequestCultureProvider.MakeCookieValue(new RequestCulture(Program.Cultures[culture])), new CookieOptions { MaxAge = TimeSpan.FromDays(365), SameSite = SameSiteMode.Lax, IsEssential = true });
            return Results.LocalRedirect(Local(returnUrl));
        }).ExcludeFromDescription();

        app.MapPost("/api/token", async (HttpContext http, AuthService auth, TokenRequest r) =>
        {
            const string scheme = BearerTokenDefaults.AuthenticationScheme;
            var p = r.GrantType switch
            {
                "client_credentials" => await auth.SignInClientAsync(r.ClientId ?? "", r.ClientSecret ?? "", scheme, http.RequestAborted),
                "password" => await auth.SignInAsync(r.UserName ?? "", r.Password ?? "", scheme, http.RequestAborted),
                _ => null
            };
            return p is null ? Results.Problem("The credentials are not valid.", statusCode: 401, title: "unauthorized") : Results.SignIn(p, authenticationScheme: scheme);
        }).AllowAnonymous().DisableAntiforgery().RequireRateLimiting("login").WithTags("Authentication").WithSummary("Get a bearer token with client_credentials or password");
    }
}

public sealed record TokenRequest(string GrantType, string? ClientId = null, string? ClientSecret = null, string? UserName = null, string? Password = null);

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
