using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using BagusErp.Abstractions;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Documents;
using BagusErp.Kernel.Email;
using BagusErp.Kernel.Messaging;
using BagusErp.Kernel.Platform;
using BagusErp.Kernel.Security;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace BagusErp.Tests;

public sealed class SecureHostFixture : HostFixture
{
    public FakeOidc Provider { get; } = new();
    protected override Dictionary<string, string> Extra => new()
    {
        ["Security:RequireMfa"] = "true", ["Oidc:Authority"] = Provider.Url, ["Oidc:ClientId"] = "bagus", ["Oidc:ClientSecret"] = "s3cret", ["Oidc:RequireHttps"] = "false", ["Oidc:Name"] = "Akun Kantor", ["Oidc:AutoCreateRole"] = "Cashier"
    };
    public override async ValueTask DisposeAsync() { await base.DisposeAsync(); await Provider.DisposeAsync(); }

    public async Task<T> Db<T>(Func<ErpDbContext, Task<T>> work)
    {
        await using var scope = Services.GetRequiredService<ErpScopeFactory>().CreateSystem();
        return await work(scope.ServiceProvider.GetRequiredService<ErpDbContext>());
    }
}

public class SignInTests(SecureHostFixture host) : IClassFixture<SecureHostFixture>
{
    private HttpClient Browser() => host.CreateClient(new() { AllowAutoRedirect = false });

    private static async Task<HttpResponseMessage> Form(HttpClient c, string page, string action, params (string, string)[] fields)
    {
        var token = Regex.Match(await c.GetStringAsync(page), "name=\"__RequestVerificationToken\" value=\"([^\"]+)\"").Groups[1].Value;
        return await c.PostAsync(action, new FormUrlEncodedContent(fields.Append(("__RequestVerificationToken", token)).Select(f => KeyValuePair.Create(f.Item1, f.Item2))));
    }

    private static async Task<JsonObject> Me(HttpClient c) => (await c.GetFromJsonAsync<JsonObject>("/api/v1/meta/me"))!;

    [Fact]
    public async Task Required_second_factor_from_enrolment_to_recovery_code()
    {
        // Without a second factor the account can sign in, but may do nothing
        var first = Browser();
        Assert.Equal("/", (await Form(first, "/login", "/account/login", ("userName", "admin"), ("password", HostFixture.Password))).Headers.Location!.ToString());
        Assert.Empty((await Me(first))["permissions"]!.AsArray());
        Assert.Equal(HttpStatusCode.Forbidden, (await first.GetAsync("/api/v1/partners")).StatusCode);

        var secret = Totp.NewSecret();
        var user = await host.Db(db => db.Set<User>().IgnoreQueryFilters().AsNoTracking().FirstAsync(u => u.UserName == "admin"));
        string[] codes;
        await using (var scope = host.Services.GetRequiredService<ErpScopeFactory>().Create(new ErpContext { TenantId = user.TenantId, CompanyId = user.DefaultCompanyId, UserId = user.Id, UserName = "admin" }))
        {
            var mfa = scope.ServiceProvider.GetRequiredService<MfaService>();
            await Assert.ThrowsAsync<ValidationException>(() => mfa.EnableAsync(secret, "000000"));
            codes = await mfa.EnableAsync(secret, Totp.Code(secret, Totp.Step(DateTime.UtcNow)));
        }
        Assert.Equal(10, codes.Length);
        var stored = await host.Db(db => db.Set<User>().IgnoreQueryFilters().AsNoTracking().FirstAsync(u => u.UserName == "admin"));
        Assert.DoesNotContain(secret, stored.MfaSecret);
        Assert.DoesNotContain(await host.Db(db => db.Set<AuditEntry>().IgnoreQueryFilters().AsNoTracking().Where(a => a.EntityId == user.Id).Select(a => a.Changes).ToListAsync()), c => c.Contains("Mfa"));

        // The password alone gives no session, and the enrolment code cannot be used again
        var c = Browser();
        Assert.StartsWith("/login/verify", (await Form(c, "/login", "/account/login", ("userName", "admin"), ("password", HostFixture.Password), ("returnUrl", "/reports"))).Headers.Location!.ToString());
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.GetAsync("/api/v1/partners")).StatusCode);
        Assert.Contains("failed=1", (await Form(c, "/login/verify", "/account/verify", ("code", Totp.Code(secret, Totp.Step(DateTime.UtcNow) - 1)))).Headers.Location!.ToString());
        Assert.Equal("/reports", (await Form(c, "/login/verify", "/account/verify", ("code", codes[0].ToLowerInvariant()), ("returnUrl", "/reports"))).Headers.Location!.ToString());
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/api/v1/partners")).StatusCode);

        // The same over the API
        Task<HttpResponseMessage> Token(string? otp) => Browser().PostAsJsonAsync("/api/token", new { grantType = "password", userName = "admin", password = HostFixture.Password, otp });
        Assert.Contains("mfa_required", await (await Token(null)).Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Unauthorized, (await Token(codes[0])).StatusCode); // used
        Assert.Equal(HttpStatusCode.OK, (await Token(codes[1])).StatusCode);

        // Guessing locks the account even when the password is right every time
        for (var i = 0; i < 5; i++) Assert.Equal(HttpStatusCode.Unauthorized, (await Token("12345")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Token(codes[2])).StatusCode);
    }

    private async Task<(HttpClient Browser, string Location)> SsoAsync(object sub, string email, bool verified, string name = "")
    {
        host.Provider.Claims = new() { ["sub"] = sub, ["email"] = email, ["email_verified"] = verified, ["name"] = name };
        var c = Browser();
        var go = await c.GetAsync("/account/sso?returnUrl=/reports");
        Assert.Equal(HttpStatusCode.Redirect, go.StatusCode);
        using var outside = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false });
        var back = (await outside.GetAsync(go.Headers.Location)).Headers.Location!;
        var done = await c.GetAsync(back.PathAndQuery);
        return (c, done.Headers.Location!.ToString());
    }

    [Fact]
    public async Task Single_sign_on_links_creates_and_refuses()
    {
        Assert.Contains("Akun Kantor", await Browser().GetStringAsync("/login"));
        var adminId = await host.Db(async db => { var r = await db.Set<Role>().IgnoreQueryFilters().FirstAsync(x => x.Permissions.Contains("*")); var t = await db.Set<User>().IgnoreQueryFilters().AsNoTracking().FirstAsync();
            var u = new User { TenantId = t.TenantId, UserName = "sari", Email = "Sari@Kantor.example", DisplayName = "Sari", DefaultCompanyId = t.DefaultCompanyId, RoleIds = [r.Id] }; db.Add(u); await db.SaveChangesAsync(); return u.Id; });

        // An address the provider did not verify must not open an existing account
        Assert.Equal("/login?failed=sso", (await SsoAsync("s-1", "sari@kantor.example", false)).Location);
        var (c, location) = await SsoAsync("s-1", "sari@kantor.example", true);
        Assert.Equal("/reports", location);
        var me = await Me(c);
        Assert.Equal(("sari", 1), (me["userName"]!.ToString(), me["permissions"]!.AsArray().Count)); // the provider is trusted for the second factor
        // From now on the subject counts, not the address. Someone else who gets the address does not get the account.
        Assert.Equal("sari", (await Me((await SsoAsync("s-1", "baru@kantor.example", true)).Browser))["userName"]!.ToString());
        Assert.Equal("/login?failed=sso", (await SsoAsync("s-2", "sari@kantor.example", true)).Location);

        var created = await Me((await SsoAsync("s-3", "budi@kantor.example", true, "Budi")).Browser);
        Assert.Equal("Budi", created["displayName"]!.ToString());
        Assert.DoesNotContain("*", created["permissions"]!.AsArray().Select(p => p!.ToString()));
        // An account without a password cannot be opened with an empty one
        Assert.Equal(HttpStatusCode.Unauthorized, (await Browser().PostAsJsonAsync("/api/token", new { grantType = "password", userName = "budi@kantor.example", password = "" })).StatusCode);

        // Switching the company keeps the sign-in method, otherwise the rights would be gone
        var page = await c.GetStringAsync("/login");
        var token = Regex.Match(page, "name=\"__RequestVerificationToken\" value=\"([^\"]+)\"").Groups[1].Value;
        await c.PostAsync("/account/company", new FormUrlEncodedContent(new Dictionary<string, string> { ["company"] = Guid.NewGuid().ToString(), ["__RequestVerificationToken"] = token }));
        Assert.Single((await Me(c))["permissions"]!.AsArray());

        await host.Db(db => db.Set<User>().IgnoreQueryFilters().Where(u => u.Id == adminId).ExecuteUpdateAsync(s => s.SetProperty(u => u.Active, false)));
        Assert.Equal("/login?failed=sso", (await SsoAsync("s-1", "sari@kantor.example", true)).Location);
    }
}

public class TotpTests
{
    // RFC 6238 appendix B, SHA-1, last six digits
    [Theory, InlineData(59, "287082"), InlineData(1111111109, "081804"), InlineData(1111111111, "050471"), InlineData(1234567890, "005924"), InlineData(2000000000, "279037")]
    public void Matches_the_rfc_vectors(long seconds, string code)
    {
        var secret = Totp.Base32("12345678901234567890"u8);
        Assert.Equal("GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ", secret);
        Assert.Equal(code, Totp.Code(secret, seconds / 30));
        var at = DateTimeOffset.FromUnixTimeSeconds(seconds).UtcDateTime;
        Assert.Equal(seconds / 30, Totp.Match(secret, code, 0, at.AddSeconds(30)));
        Assert.Null(Totp.Match(secret, code, seconds / 30, at));
        Assert.Null(Totp.Match(secret, code, 0, at.AddSeconds(90)));
    }
}

public sealed class MailFixture : ErpFixture
{
    public FakeSmtp Smtp { get; } = new();
    public FakeClamAv Clam { get; } = new();
    protected override Dictionary<string, string?> Settings => new()
    {
        ["Email:Host"] = "127.0.0.1", ["Email:Port"] = Smtp.Port.ToString(), ["Email:Security"] = "None", ["Email:From"] = "erp@contoh.example", ["Email:AllowedDomains:0"] = "contoh.example", ["App:BaseUrl"] = "https://erp.contoh.example/",
        ["Antivirus:Host"] = "127.0.0.1", ["Antivirus:Port"] = Clam.Port.ToString()
    };
    public override async ValueTask DisposeAsync() { await base.DisposeAsync(); Smtp.Dispose(); Clam.Dispose(); }
}

public class EmailTests(MailFixture erp) : IClassFixture<MailFixture>
{
    private async Task DispatchAsync() { while (await erp.Services.GetRequiredService<OutboxDispatcher>().DispatchAsync() > 0) { } }
    private Task DueNowAsync() => erp.As(erp.Admin, sp => sp.GetRequiredService<ErpDbContext>().Set<OutboxMessage>().Where(m => m.Status == OutboxStatus.Pending).ExecuteUpdateAsync(s => s.SetProperty(m => m.AvailableAt, DateTime.UtcNow.AddSeconds(-1))));

    [Fact]
    public async Task Approvers_get_an_email_once()
    {
        await erp.As(erp.Admin, async sp =>
        {
            var db = sp.GetRequiredService<ErpDbContext>();
            var role = new Role { Name = "Penyetuju" };
            db.AddRange(role, new User { UserName = "a1", DisplayName = "Ani", Email = "ani@contoh.example", DefaultCompanyId = erp.Admin.CompanyId, RoleIds = [role.Id] },
                new User { UserName = "a2", DisplayName = "Adi", Email = "adi@contoh.example", EmailNotifications = false, DefaultCompanyId = erp.Admin.CompanyId, RoleIds = [role.Id] });
            return await db.SaveChangesAsync();
        });
        await erp.MasterAsync("approval-rules", new { code = "X", name = "X", documentType = "purchase-requisitions", minAmount = 0, level = 1, roleName = "Penyetuju" });
        await DispatchAsync();
        lock (erp.Smtp.Mails) erp.Smtp.Mails.Clear();
        erp.Smtp.FailNext = 1;
        var id = await erp.DraftAsync("purchase-requisitions", new { purpose = "Uji", lines = new[] { new { itemId = erp.Item, qty = 1 } } });
        await erp.ActAsync("purchase-requisitions", id, DocumentAction.Submit);
        await DispatchAsync();
        Assert.Empty(erp.Smtp.Mails); // refused by the server, waiting for the next try
        await DueNowAsync();
        await DispatchAsync();
        var (to, data) = Assert.Single(erp.Smtp.Mails);
        Assert.Equal(["ani@contoh.example"], to);
        Assert.Contains("Halo Ani,", data);
        Assert.Contains("https://erp.contoh.example/d/purchase-requisitions/" + id, data.Replace("=\r\n", "").Replace("=3D", "="));
    }

    [Fact]
    public async Task Scheduled_report_is_sent_with_the_rights_of_its_owner()
    {
        await DispatchAsync();
        lock (erp.Smtp.Mails) erp.Smtp.Mails.Clear();
        object Data(string code, string to) => new { code, name = "Neraca saldo", reportKey = "trial-balance", frequency = "Daily", hour = 7, period = "MonthToDate", format = "Pdf", recipients = to };
        await Assert.ThrowsAsync<ValidationException>(() => erp.MasterAsync("report-schedules", Data("S0", "bos@luar.example")));
        await Assert.ThrowsAsync<ValidationException>(() => erp.MasterAsync("report-schedules", Data("S0", "Bos <bos@contoh.example>")));
        var limited = erp.User("terbatas", 0, [], "platform.report-schedules.*");
        await Assert.ThrowsAsync<ForbiddenException>(() => erp.As(limited, sp => sp.GetRequiredService<EntityService>().SaveAsync("report-schedules", null, ErpFixture.Json(Data("S0", "bos@contoh.example")))));
        var id = await erp.MasterAsync("report-schedules", Data("S1", "bos@contoh.example, cfo@contoh.example"));

        var scheduler = erp.Services.GetRequiredService<ReportScheduler>();
        Assert.Equal(0, await scheduler.QueueAsync(DateTime.UtcNow));
        var due = DateTime.Parse((await erp.GetAsync("report-schedules", id))["nextRunAt"]!.ToString()).ToUniversalTime();
        Assert.Equal(new TimeOnly(0, 0), TimeOnly.FromDateTime(due)); // 07:00 in Jakarta
        Assert.Equal(1, await scheduler.QueueAsync(due));
        Assert.Equal(0, await scheduler.QueueAsync(due));
        await DispatchAsync();
        var (to, data) = Assert.Single(erp.Smtp.Mails);
        Assert.Equal(["bos@contoh.example", "cfo@contoh.example"], to);
        Assert.DoesNotContain("cfo@contoh.example", data); // blind copies
        var pdf = Convert.FromBase64String(Regex.Match(data.ReplaceLineEndings("\n"), @"application/pdf.*?\n\n([A-Za-z0-9+/=\n]+)\n--", RegexOptions.Singleline).Groups[1].Value);
        Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString(pdf, 0, 4));
    }

    [Theory]
    [InlineData(ScheduleFrequency.Daily, 1, "2026-12-16T23:00", "2026-12-17T00:00")]
    [InlineData(ScheduleFrequency.Daily, 1, "2026-12-17T00:00", "2026-12-18T00:00")]
    [InlineData(ScheduleFrequency.Weekly, 1, "2026-12-17T00:00", "2026-12-21T00:00")]
    [InlineData(ScheduleFrequency.Monthly, 1, "2026-12-31T23:59", "2027-01-01T00:00")]
    public void Next_run(ScheduleFrequency f, int day, string now, string expected) =>
        Assert.Equal(DateTime.Parse(expected), new ReportSchedule { Frequency = f, Day = day, Hour = 7 }.Next(DateTime.Parse(now), "Asia/Jakarta"));

    [Fact]
    public async Task Infected_uploads_are_refused()
    {
        Task<Attachment> Upload(string text) => erp.Run<CollaborationService, Attachment>(s => s.AttachAsync("partners", erp.Customer, "surat.txt", "text/plain", new MemoryStream(System.Text.Encoding.ASCII.GetBytes(text)), text.Length));
        var big = new string('x', 300_000); // several chunks
        var saved = await Upload(big);
        Assert.Equal(big.Length, saved.Size);
        var (_, data) = await erp.Run<CollaborationService, (Attachment, Stream)>(s => s.OpenAsync(saved.Id));
        await using (data) Assert.Equal(big, await new StreamReader(data).ReadToEndAsync());
        var e = await Assert.ThrowsAsync<ValidationException>(() => Upload(big + "$EICAR-STANDARD-ANTIVIRUS-TEST-FILE!"));
        Assert.Contains("Eicar-Test-Signature", e.Message);
        erp.Clam.Dispose();
        await Assert.ThrowsAsync<BusinessRuleException>(() => Upload("aman")); // a file that cannot be checked is not stored
    }
}
