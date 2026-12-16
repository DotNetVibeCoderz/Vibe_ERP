using System.Security.Claims;
using BagusErp.Composition;
using BagusErp.Hosting;
using BagusErp.Kernel;
using BagusErp.Kernel.Api;
using BagusErp.Kernel.Metadata;
using BagusErp.Abstractions;
using BagusErp.Kernel.Security;
using Microsoft.AspNetCore.Authentication.BearerToken;

// A headless ERP: the REST API and background workers, without the web pages.
var builder = WebApplication.CreateBuilder(args);
var modules = builder.Services.AddBagusErp(builder.Configuration, builder.Environment);
builder.Services.AddErpWorkers();
builder.Services.AddAuthentication(BearerTokenDefaults.AuthenticationScheme).AddBearerToken();
builder.Services.AddAuthorization();
builder.Services.AddProblemDetails().AddExceptionHandler<ErpExceptionHandler>();
builder.Services.ConfigureHttpJsonOptions(o => { foreach (var c in RecordBinder.Json.Converters) o.SerializerOptions.Converters.Add(c); });

var app = builder.Build();
await app.Services.GetRequiredService<Bootstrapper>().RunAsync();
app.UseExceptionHandler();
app.UseAuthentication();
app.UseMiddleware<ErpContextMiddleware>();
app.UseAuthorization();
app.MapPost("/api/token", async (AuthService auth, TokenRequest r, CancellationToken ct) =>
{
    var user = r.ClientId is not null
        ? await auth.SignInClientAsync(r.ClientId, r.ClientSecret ?? "", BearerTokenDefaults.AuthenticationScheme, ct)
        : (await auth.SignInAsync(r.UserName ?? "", r.Password ?? "", BearerTokenDefaults.AuthenticationScheme, r.Otp, ct)).Principal;
    return user is null ? Results.Unauthorized() : Results.SignIn(user, authenticationScheme: BearerTokenDefaults.AuthenticationScheme);
});
app.MapErpApi(modules, app.Services.GetRequiredService<TypeRegistry>());
app.Run();

internal sealed record TokenRequest(string? ClientId, string? ClientSecret, string? UserName, string? Password, string? Otp);
