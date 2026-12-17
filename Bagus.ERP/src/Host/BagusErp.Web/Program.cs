using Microsoft.AspNetCore.Localization;
using System.Globalization;
using System.Threading.RateLimiting;
using BagusErp.Abstractions;
using BagusErp.Composition;
using BagusErp.Hosting;
using BagusErp.Kernel;
using BagusErp.Kernel.Api;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Messaging;
using BagusErp.Kernel.Metadata;
using BagusErp.Kernel.Security;
using BagusErp.Web.Components;
using BagusErp.Web.Services;
using Microsoft.AspNetCore.Authentication.BearerToken;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using MudBlazor.Services;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;
using Scalar.AspNetCore;
using Serilog;

var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration;
var services = builder.Services;
builder.WebHost.UseStaticWebAssets();
builder.Host.UseSerilog((c, l) => l.ReadFrom.Configuration(c.Configuration).Enrich.FromLogContext().WriteTo.Console());

var modules = services.AddBagusErp(config, builder.Environment);
if (config.GetValue("Workers:Enabled", true)) services.AddErpWorkers();

services.AddRazorComponents().AddInteractiveServerComponents();
services.AddMudServices();
services.AddScoped<Ui>().AddCascadingAuthenticationState().AddHttpContextAccessor();

// Browser pages use the cookie; anything with an Authorization header uses the bearer token.
services.AddAuthentication("smart")
    .AddPolicyScheme("smart", null, o => o.ForwardDefaultSelector = c => BagusErp.Kernel.Api.ODataBasicHandler.Applies(c) ? BagusErp.Kernel.Api.ODataBasicHandler.Name : c.Request.Headers.ContainsKey("Authorization") || c.Request.ContentType?.StartsWith("application/grpc") == true || (c.Request.Path.StartsWithSegments("/hubs") && c.Request.Query.ContainsKey("access_token")) ? BearerTokenDefaults.AuthenticationScheme : CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(o =>
    {
        (o.LoginPath, o.ExpireTimeSpan, o.SlidingExpiration) = ("/login", TimeSpan.FromHours(10), true);
        (o.Cookie.Name, o.Cookie.HttpOnly, o.Cookie.SameSite) = ("bagus.auth", true, SameSiteMode.Lax);
        o.Cookie.SecurePolicy = builder.Environment.IsProduction() ? CookieSecurePolicy.Always : CookieSecurePolicy.SameAsRequest;
        o.Events.OnRedirectToLogin = c => { if (c.Request.Path.StartsWithSegments("/api")) c.Response.StatusCode = 401; else c.Response.Redirect(c.RedirectUri); return Task.CompletedTask; };
    })
    .AddBearerToken(o => o.Events = new BearerTokenEvents { OnMessageReceived = c => { if (c.HttpContext.Request.Path.StartsWithSegments("/hubs")) c.Token = c.Request.Query["access_token"]; return Task.CompletedTask; } })
    .AddScheme<Microsoft.AspNetCore.Authentication.AuthenticationSchemeOptions, BagusErp.Kernel.Api.ODataBasicHandler>(BagusErp.Kernel.Api.ODataBasicHandler.Name, null)
    .AddSso(config);
services.AddAuthorization();
services.AddDataProtection().SetApplicationName("BagusErp").PersistKeysToFileSystem(new DirectoryInfo(config["DataProtection:Path"] ?? Path.Combine(builder.Environment.ContentRootPath, "App_Data", "keys")));
services.Configure<ForwardedHeadersOptions>(o => o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto);

services.ConfigureHttpJsonOptions(o => { foreach (var c in RecordBinder.Json.Converters) o.SerializerOptions.Converters.Add(c); });
services.AddProblemDetails().AddExceptionHandler<ErpExceptionHandler>();
services.AddOpenApi("v1", o => o.AddDocumentTransformer((d, _, _) => { (d.Info.Title, d.Info.Version, d.Info.Description) = ("Bagus ERP API", "v1", "Dibuat oleh Gravicode Studios dipimpin oleh Kang Fadhil."); return Task.CompletedTask; }));
services.AddSignalR();
services.AddGrpc(o => o.Interceptors.Add<GrpcErrors>());
services.AddHostedService<LiveRelay>().AddHostedService<LiveTail>();
services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = 429;
    static RateLimitPartition<string> Window(string key, int permits) => RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions { PermitLimit = permits, Window = TimeSpan.FromMinutes(1) });
    o.AddPolicy("login", c => Window("login:" + c.Connection.RemoteIpAddress, config.GetValue("RateLimit:LoginPerMinute", 15)));
    o.AddPolicy("api", c => Window("api:" + (c.User.Identity?.Name ?? c.Connection.RemoteIpAddress?.ToString()), config.GetValue("RateLimit:ApiPerMinute", 1200)));
});
services.AddHealthChecks().AddCheck<DatabaseHealth>("database", tags: ["ready"]);
var telemetry = services.AddOpenTelemetry().WithTracing(t => t.AddAspNetCoreInstrumentation().AddSource("Microsoft.EntityFrameworkCore")).WithMetrics(m => m.AddAspNetCoreInstrumentation().AddMeter("System.Runtime"));
if (config["OTEL_EXPORTER_OTLP_ENDPOINT"] is { Length: > 0 }) telemetry.WithTracing(t => t.AddOtlpExporter()).WithMetrics(m => m.AddOtlpExporter());

var app = builder.Build();
// Panels of the web app on the record pages of modules.
var panels = app.Services.GetRequiredService<BagusErp.Kernel.UiRegistry>();
panels.AddMenu(new("platform", "Knowledge base", "/kb", "MenuBook", "platform.articles.read", 2));
panels.AddSlot(new("record.top", "Loan", typeof(BagusErp.Web.Components.Shared.LoanPanel), "finance.loans.update"));
panels.AddSlot(new("record.side", "Drop shipping", typeof(BagusErp.Web.Components.Shared.DropShipPanel), "purchasing.purchase-orders.create"));
panels.AddSlot(new("record.side", "Hiring", typeof(BagusErp.Web.Components.Shared.HirePanel), "hr.employees.create"));
panels.AddSlot(new("record.side", "Rental return", typeof(BagusErp.Web.Components.Shared.RentalPanel), "sales.rentals.update"));
panels.AddSlot(new("record.side", "Signatures", typeof(BagusErp.Web.Components.Shared.SignaturePanel), BagusErp.Kernel.Platform.SignatureService.Create));
panels.AddSlot(new("record.side", "Variants", typeof(BagusErp.Web.Components.Shared.VariantPanel), "inventory.items.create"));
await app.Services.GetRequiredService<Bootstrapper>().RunAsync();

app.UseForwardedHeaders();
app.UseExceptionHandler("/error", createScopeForErrors: true);
if (app.Environment.IsProduction()) app.UseHsts();
app.Use((c, next) =>
{
    var h = c.Response.Headers;
    h.XContentTypeOptions = "nosniff";
    h.XFrameOptions = "SAMEORIGIN";
    h["Referrer-Policy"] = "same-origin";
    return next(c);
});
// More languages, such as Arabic: Localization:Cultures lists them, and a module or plugin brings i18n/{culture}.json with the texts.
foreach (var extra in config.GetSection("Localization:Cultures").Get<string[]>() ?? [])
    if (extra is { Length: >= 2 } && !Program.Cultures.ContainsKey(extra.Split('-')[0]))
    {
        // Books are kept in the Gregorian calendar, also where the language prefers another one (ar-SA uses Umm al-Qura).
        var culture = (System.Globalization.CultureInfo)System.Globalization.CultureInfo.GetCultureInfo(extra).Clone();
        if (culture.DateTimeFormat.Calendar is not System.Globalization.GregorianCalendar) culture.DateTimeFormat.Calendar = new System.Globalization.GregorianCalendar();
        Program.Cultures[extra.Split('-')[0].ToLowerInvariant()] = System.Globalization.CultureInfo.ReadOnly(culture);
    }
app.UseRequestLocalization(o =>
{
    var all = Program.Cultures.Values.ToArray();
    (o.DefaultRequestCulture, o.SupportedCultures, o.SupportedUICultures) = (new(all[0]), all, all);
    // Programs send "en" or "en-GB"; the built-in provider would only accept exactly en-US and fall back to Indonesian.
    var header = o.RequestCultureProviders.OfType<AcceptLanguageHeaderRequestCultureProvider>().First();
    o.RequestCultureProviders[o.RequestCultureProviders.IndexOf(header)] = new CustomRequestCultureProvider(c =>
    {
        foreach (var l in c.Request.GetTypedHeaders().AcceptLanguage.OrderByDescending(l => l.Quality ?? 1))
            if (Program.Cultures.TryGetValue(l.Value.Value?.Split('-')[0].ToLowerInvariant() ?? "", out var found)) return Task.FromResult<ProviderCultureResult?>(new(found.Name));
        return Task.FromResult<ProviderCultureResult?>(null);
    });
});
app.UseMiddleware<SameOriginApi>();
app.UseAuthentication();
app.UseMiddleware<ErpContextMiddleware>();
app.UseAuthorization();
app.UseRateLimiter();
app.UseAntiforgery();

app.MapStaticAssets();
app.MapAccount();
app.MapErpApi(modules, app.Services.GetRequiredService<TypeRegistry>()).RequireRateLimiting("api");
app.MapOpenApi();
app.MapScalarApiReference("/api-docs", o => o.WithTitle("Bagus ERP API"));
app.MapHub<LiveHub>("/hubs/live");
app.MapGrpcService<ErpGrpcService>();
app.MapHealthChecks("/health/live", new() { Predicate = _ => false });
app.MapHealthChecks("/health/ready", new() { Predicate = c => c.Tags.Contains("ready") });
app.MapRazorComponents<App>().AddInteractiveServerRenderMode().AddAdditionalAssemblies([.. modules.Modules.Where(modules.IsPlugin).Select(m => m.GetType().Assembly).Distinct()]);
// Editors find the process to attach the debugger to in this line.
app.Lifetime.ApplicationStarted.Register(() => app.Logger.LogInformation("Bagus ERP {Version} is ready, process {ProcessId}", BagusErp.Kernel.Extending.DevelopmentService.ProductVersion, Environment.ProcessId));
app.Run();

public partial class Program
{
    public static readonly Dictionary<string, CultureInfo> Cultures = new() { ["id"] = CultureInfo.GetCultureInfo("id-ID"), ["en"] = CultureInfo.GetCultureInfo("en-US") };
}

internal sealed class DatabaseHealth(ErpScopeFactory scopes) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
    {
        await using var scope = scopes.CreateSystem();
        return await scope.ServiceProvider.GetRequiredService<ErpDbContext>().Database.CanConnectAsync(ct) ? HealthCheckResult.Healthy() : HealthCheckResult.Unhealthy();
    }
}
