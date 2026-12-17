using System.Globalization;
using BagusErp.Gallery;
using BagusErp.Gallery.Web;
using BagusErp.Gallery.Web.Components;
using Microsoft.AspNetCore.Localization;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddRazorComponents().AddInteractiveServerComponents();
builder.Services.AddSingleton<TrySites>();
var app = builder.Build();
if (!app.Environment.IsDevelopment()) { app.UseExceptionHandler("/error", createScopeForErrors: true); app.UseHsts(); }
app.Use((c, next) =>
{
    c.Response.Headers.XContentTypeOptions = "nosniff";
    c.Response.Headers["Referrer-Policy"] = "same-origin";
    c.Response.Headers.XFrameOptions = "DENY";
    return next(c);
});
var cultures = new[] { new CultureInfo("en-US"), new CultureInfo("id-ID") };
app.UseRequestLocalization(o => (o.DefaultRequestCulture, o.SupportedCultures, o.SupportedUICultures) = (new("en-US"), cultures, cultures));
app.UseStaticFiles();
app.UseAntiforgery();
app.MapGet("/language/{name}", (HttpContext c, string name, string? back) =>
{
    c.Response.Cookies.Append(CookieRequestCultureProvider.DefaultCookieName, CookieRequestCultureProvider.MakeCookieValue(new(name == "id" ? "id-ID" : "en-US")), new() { MaxAge = TimeSpan.FromDays(365), HttpOnly = true, SameSite = SameSiteMode.Lax, IsEssential = true });
    return Results.LocalRedirect(back is { Length: > 0 } b && b.StartsWith('/') && !b.StartsWith("//") ? b : "/");
});
app.MapGet("/download/{id}.zip", (string id) => Catalog.All.FirstOrDefault(s => s.Id == id) is { } s ? Results.File(Catalog.Zip(s), "application/zip", s.Id + ".zip") : Results.NotFound());
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();
app.Run();

namespace BagusErp.Gallery.Web
{
    /// <summary>
    /// Sites a visitor may try samples on. The gallery makes the call itself, so an open list would let anyone reach the gallery's own network;
    /// only the addresses in Gallery:TrySites are allowed, plus any address when Gallery:AnySite is true (for a gallery on your own computer).
    /// </summary>
    public sealed class TrySites(IConfiguration config, IWebHostEnvironment env)
    {
        public string[] Allowed => config.GetSection("Gallery:TrySites").Get<string[]>() is { Length: > 0 } s ? s : env.IsDevelopment() ? ["http://localhost:5080"] : [];
        public bool Any => config.GetValue("Gallery:AnySite", false);
        public bool Permits(string url) => Any || Allowed.Any(a => string.Equals(a.TrimEnd('/'), url.Trim().TrimEnd('/'), StringComparison.OrdinalIgnoreCase));
    }
}
