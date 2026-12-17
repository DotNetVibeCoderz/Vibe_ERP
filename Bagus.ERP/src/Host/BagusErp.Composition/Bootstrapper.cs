using System.Globalization;
using BagusErp.Abstractions;
using BagusErp.Composition.Seeding;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Localization;
using BagusErp.Kernel.Platform;
using BagusErp.Kernel.Plugins;
using BagusErp.Kernel.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace BagusErp.Composition;

/// <summary>Prepares the database: migrations, plugin tables, first tenant and demo data.</summary>
public sealed class Bootstrapper(ErpScopeFactory scopes, TranslationStore translations, IConfiguration config, ILogger<Bootstrapper> log)
{
    public async Task RunAsync(CancellationToken ct = default)
    {
        await using (var scope = scopes.CreateSystem())
        {
            var db = scope.ServiceProvider.GetRequiredService<ErpDbContext>();
            if (config.GetValue("Database:AutoMigrate", true)) await db.Database.MigrateAsync(ct);
            await PluginLoader.CreateTablesAsync(db, ct);
        }
        if (!await HasTenantAsync(ct))
        {
            var demo = config.GetValue("Demo:Enabled", false);
            await CreateTenantAsync("main", demo ? "PT Bagus Sejahtera Nusantara" : config["Setup:CompanyName"] ?? "My Company", demo, ct);
        }
        // After the first tenant exists, so a step finds data to change also on a new installation; steps are written to run on any data.
        await PluginMigrations.RunAsync(scopes, log, ct);
        await using (var scope = scopes.CreateSystem())
            foreach (var t in await scope.ServiceProvider.GetRequiredService<ErpDbContext>().Set<Tenant>().Select(t => t.Id).ToListAsync(ct)) await translations.ReloadAsync(t, ct);
    }

    private async Task<bool> HasTenantAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateSystem();
        return await scope.ServiceProvider.GetRequiredService<ErpDbContext>().Set<Tenant>().AnyAsync(ct);
    }

    public async Task<Guid> CreateTenantAsync(string code, string companyName, bool demo, CancellationToken ct = default)
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("id-ID");
        var tenant = new Tenant { Code = code, Name = companyName };
        var company = new Company { TenantId = tenant.Id, Code = "BSN", Name = companyName, Currency = "IDR", TaxId = demo ? "0012345678901000" : null, City = demo ? "Jakarta" : null, Address = demo ? "Jl. Industri Raya No. 88, Cakung, Jakarta Timur" : null };
        await using var scope = scopes.CreateSystem(tenant.Id, company.Id);
        var db = scope.ServiceProvider.GetRequiredService<ErpDbContext>();
        var seeders = scope.ServiceProvider.GetServices<IDataSeeder>().OrderBy(s => s.Order).ToArray();
        // One transaction: a failed first start must not leave a half-filled tenant behind.
        await db.InTransactionAsync(async () =>
        {
            db.AddRange(tenant, company);
            await db.SaveChangesAsync(ct);
            foreach (var s in seeders) await s.SeedReferenceAsync(ct);
            if (!demo) await CreateAdminAsync(db, company.Id, ct);
            if (demo) foreach (var s in seeders) await s.SeedDemoAsync(ct);
        }, ct);
        return tenant.Id;
    }

    private async Task CreateAdminAsync(ErpDbContext db, Guid companyId, CancellationToken ct)
    {
        var password = config["Setup:AdminPassword"];
        if (string.IsNullOrEmpty(password))
        {
            password = AuthService.NewSecret()[..16];
            log.LogWarning("First start: sign in as 'admin' with password {Password} and change it", password);
        }
        AuthService.CheckPassword(password);
        var role = await db.Set<Role>().FirstAsync(r => r.Name == "Administrator", ct);
        db.Add(new User { UserName = "admin", DisplayName = "Administrator", PasswordHash = AuthService.Hash(password), RoleIds = [role.Id], DefaultCompanyId = companyId });
        await db.SaveChangesAsync(ct);
    }
}
