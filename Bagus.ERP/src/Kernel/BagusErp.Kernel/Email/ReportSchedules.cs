using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Net.Mail;
using System.Text.Json;
using BagusErp.Abstractions;
using BagusErp.Kernel.Api;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Extending;
using BagusErp.Kernel.Localization;
using BagusErp.Kernel.Platform;
using BagusErp.Kernel.Reporting;
using BagusErp.Kernel.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ValidationException = BagusErp.Abstractions.ValidationException;

namespace BagusErp.Kernel.Email;

public enum ScheduleFrequency { Daily, Weekly, Monthly }
public enum SchedulePeriod { Yesterday, LastWeek, LastMonth, MonthToDate, YearToDate }

/// <summary>Emails a report regularly. It runs with the current rights of the person who saved it last.</summary>
[ErpType("report-schedules", "Scheduled reports", Icon = "ScheduleSend")]
public sealed class ReportSchedule : MasterEntity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    [Field("Report (key from its address)", Order = 1, List = true, Required = true), MaxLength(64)] public string ReportKey { get; set; } = "";
    [Field("Frequency", Order = 2, List = true)] public ScheduleFrequency Frequency { get; set; } = ScheduleFrequency.Monthly;
    [Field("Day (week: 1 = Monday, month: date)", Order = 3)] public int Day { get; set; } = 1;
    [Field("Hour (0-23)", Order = 4)] public int Hour { get; set; } = 7;
    [Field("Period", Order = 5, List = true)] public SchedulePeriod Period { get; set; } = SchedulePeriod.LastMonth;
    [Field("Format", Order = 6)] public ExportFormat Format { get; set; } = ExportFormat.Pdf;
    [Field("Recipients (separated by commas)", Order = 7, Required = true, Multiline = true), MaxLength(2000)] public string Recipients { get; set; } = "";
    [Field("Next run", Order = 100, List = true, ReadOnly = true)] public DateTime? NextRunAt { get; set; }
    [Field("Last run", Order = 101, ReadOnly = true)] public DateTime? LastRunAt { get; set; }
    public Guid OwnerId { get; set; }

    /// <summary>First moment after <paramref name="utc"/> that matches the schedule, in the company's time zone.</summary>
    public DateTime Next(DateTime utc, string zone) => Next(Frequency, Day, Hour, utc, zone);

    public static DateTime Next(ScheduleFrequency frequency, int on, int hour, DateTime utc, string zone)
    {
        var day = DateOnly.FromDateTime(ErpClock.ToLocal(utc, zone));
        for (; ; day = day.AddDays(1))
        {
            var hit = frequency switch { ScheduleFrequency.Daily => true, ScheduleFrequency.Weekly => ((int)day.DayOfWeek + 6) % 7 + 1 == on, _ => day.Day == on };
            if (hit && ErpClock.ToUtc(day.ToDateTime(new TimeOnly(hour, 0)), zone) is var at && at > utc) return at;
        }
    }

    public (DateOnly From, DateOnly To) Range(DateOnly today)
    {
        var month = new DateOnly(today.Year, today.Month, 1);
        var monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
        return Period switch
        {
            SchedulePeriod.Yesterday => (today.AddDays(-1), today.AddDays(-1)), SchedulePeriod.LastWeek => (monday.AddDays(-7), monday.AddDays(-1)),
            SchedulePeriod.LastMonth => (month.AddMonths(-1), month.AddDays(-1)), SchedulePeriod.MonthToDate => (month, today), _ => (new(today.Year, 1, 1), today)
        };
    }

    public string[] Addresses => Recipients.Split([',', ';', '\n'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
}

public sealed class ReportScheduleRule(ErpContext ctx, IEnumerable<IReportProvider> built, ReportEngine engine, IConfiguration config) : IRecordRule
{
    public static void CheckTime(ScheduleFrequency frequency, int day, int hour)
    {
        if (hour is < 0 or > 23) throw new ValidationException("The hour must be between 0 and 23.");
        if (frequency == ScheduleFrequency.Weekly && day is < 1 or > 7 || frequency == ScheduleFrequency.Monthly && day is < 1 or > 28) throw new ValidationException("The day must be 1 to 7 for a week and 1 to 28 for a month.");
    }

    public async Task CheckAsync(AuditableEntity record, CancellationToken ct)
    {
        var s = (ReportSchedule)record;
        if (built.FirstOrDefault(r => r.Key == s.ReportKey) is { } r) ctx.Require(r.Permission);
        else if (!Guid.TryParse(s.ReportKey, out var id) || (await engine.SavedAsync(ct)).All(x => x.Id != id)) throw new NotFoundException("Report was not found.");
        CheckTime(s.Frequency, s.Day, s.Hour);
        if (s.Addresses.Length is 0 or > 20) throw new ValidationException("Enter 1 to 20 recipients.");
        var allowed = config.GetSection("Email:AllowedDomains").Get<string[]>() ?? [];
        foreach (var a in s.Addresses)
        {
            if (!MailAddress.TryCreate(a, out var m) || m.Address != a) throw new ValidationException($"'{a}' is not a valid email address.");
            if (allowed.Length > 0 && !allowed.Contains(m.Host, StringComparer.OrdinalIgnoreCase)) throw new ValidationException($"Reports may not be sent to {m.Host}.");
        }
        // Whoever changes a schedule becomes its owner, so nobody can redirect a report that only someone else may read.
        s.OwnerId = ctx.UserId;
        s.NextRunAt = s.Active ? s.Next(DateTime.UtcNow, ctx.TimeZone) : null;
    }
}

/// <summary>Queues due schedules. The work itself runs from the outbox, which retries when the mail server is down.</summary>
/// <summary>Work that the scheduler runs every half minute, on one node at a time per item: the job claims what it does.</summary>
public interface IScheduledJob
{
    Task<int> RunAsync(DateTime now, CancellationToken ct);
}

public sealed class ReportScheduler(ErpScopeFactory scopes, IEnumerable<IScheduledJob> jobs, ILogger<ReportScheduler> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try { await QueueAsync(DateTime.UtcNow, ct); }
            catch (Exception e) when (e is not OperationCanceledException) { log.LogError(e, "Scheduled reports could not be queued"); }
            await Task.Delay(TimeSpan.FromSeconds(30), ct).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    public async Task<int> QueueAsync(DateTime now, CancellationToken ct = default)
    {
        List<ReportSchedule> due;
        await using (var scope = scopes.CreateSystem())
            due = await scope.ServiceProvider.GetRequiredService<ErpDbContext>().Set<ReportSchedule>().IgnoreQueryFilters().AsNoTracking().Where(s => s.Active && s.NextRunAt <= now).OrderBy(s => s.Id).Take(100).ToListAsync(ct);
        var queued = 0;
        foreach (var s in due)
        {
            await using var scope = scopes.CreateSystem(s.TenantId, s.CompanyId);
            var db = scope.ServiceProvider.GetRequiredService<ErpDbContext>();
            var zone = await db.Set<Company>().Where(c => c.Id == s.CompanyId).Select(c => c.TimeZone).FirstOrDefaultAsync(ct) ?? ErpClock.DefaultTimeZone;
            var (from, to) = s.Range(DateOnly.FromDateTime(ErpClock.ToLocal(now, zone)));
            var next = s.Next(now, zone);
            queued += await db.InTransactionAsync(async () =>
            {
                // Claim: with two workers only one moves the date.
                if (await db.Set<ReportSchedule>().Where(x => x.Id == s.Id && x.NextRunAt == s.NextRunAt).ExecuteUpdateAsync(u => u.SetProperty(x => x.NextRunAt, next).SetProperty(x => x.LastRunAt, now), ct) == 0) return 0;
                db.Publish(InternalEvents.Report, new ReportRun(s.Id, from, to));
                await db.SaveChangesAsync(ct);
                return 1;
            }, ct);
        }
        queued += await QueueWorkflowsAsync(now, ct) + await WorkflowClock.TickAsync(scopes, now, ct);
        foreach (var job in jobs)
        {
            try { queued += await job.RunAsync(now, ct); }
            catch (Exception e) when (e is not OperationCanceledException) { log.LogError(e, "{Job} failed", job.GetType().Name); }
        }
        return queued;
    }

    private async Task<int> QueueWorkflowsAsync(DateTime now, CancellationToken ct)
    {
        List<WorkflowDefinition> due;
        await using (var scope = scopes.CreateSystem())
            due = await scope.ServiceProvider.GetRequiredService<ErpDbContext>().Set<WorkflowDefinition>().IgnoreQueryFilters().AsNoTracking().Where(w => w.Active && w.Trigger == WorkflowTrigger.Schedule && w.NextRunAt <= now).OrderBy(w => w.Id).Take(100).ToListAsync(ct);
        var queued = 0;
        foreach (var w in due)
        {
            await using var scope = scopes.CreateSystem(w.TenantId, w.CompanyId);
            var db = scope.ServiceProvider.GetRequiredService<ErpDbContext>();
            var zone = await db.Set<Company>().Where(c => c.Id == w.CompanyId).Select(c => c.TimeZone).FirstOrDefaultAsync(ct) ?? ErpClock.DefaultTimeZone;
            var next = ReportSchedule.Next(w.Frequency, w.Day, w.Hour, now, zone);
            queued += await db.InTransactionAsync(async () =>
            {
                if (await db.Set<WorkflowDefinition>().Where(x => x.Id == w.Id && x.NextRunAt == w.NextRunAt).ExecuteUpdateAsync(u => u.SetProperty(x => x.NextRunAt, next), ct) == 0) return 0;
                await WorkflowTriggers.QueueAsync(db, w, SequentialId.Next(), "schedule", [], 0, ct);
                return 1;
            }, ct);
        }
        return queued;
    }
}

public sealed record ReportRun(Guid Id, DateOnly From, DateOnly To);

public sealed class ReportEmail(ErpDbContext db, AuthService auth, ErpScopeFactory scopes, IEnumerable<IEmailSender> senders, ILogger<ReportEmail> log) : IEventHandler
{
    public bool Handles(string eventType) => eventType == InternalEvents.Report;

    public async Task HandleAsync(ErpEvent e, CancellationToken ct)
    {
        var run = JsonSerializer.Deserialize<ReportRun>(e.Payload, JsonSerializerOptions.Web)!;
        if (await db.Set<ReportSchedule>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == run.Id && x.Active, ct) is not { } s) return;
        if (senders.FirstOrDefault() is not { } mail) { log.LogWarning("Scheduled report {Code} was not sent: Email:Host is not set", s.Code); return; }
        var owner = s.OwnerId;
        if (await auth.ContextOfAsync(owner, s.CompanyId, ct) is not { } who || who.CompanyId != s.CompanyId) { log.LogWarning("Scheduled report {Code} was not sent: its owner is no longer active", s.Code); return; }
        var culture = await db.Set<User>().Where(u => u.Id == owner).Select(u => u.Culture).FirstAsync(ct);
        CultureInfo.CurrentUICulture = CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture == "en" ? "en-US" : "id-ID");
        await using var scope = scopes.Create(who);
        var sp = scope.ServiceProvider;
        var l = sp.GetRequiredService<Localizer>();
        TableModel table;
        try { table = await sp.GetRequiredService<ReportRunner>().RunAsync(s.ReportKey, run.From, run.To, ct); }
        catch (ErpException x)
        {
            // Trying again will not help: tell the owner instead.
            Notifications.Add(db, owner, $"{s.Name}: {l.Error(x)}", "/m/report-schedules/" + s.Id);
            await db.SaveChangesAsync(ct);
            return;
        }
        var period = $"{run.From:dd MMM yyyy} – {run.To:dd MMM yyyy}";
        var file = sp.GetRequiredService<Exporter>().Table(table, s.Format, period);
        await mail.SendAsync(new EmailMessage(s.Addresses, $"{s.Name} · {period}", $"{l["The report {0} for {1} is attached.", l[table.Title].Value, period]}\n\nBagus ERP", [new(file.FileName, file.ContentType, file.Data)]), ct);
    }
}

public static class Notifications
{
    /// <summary>Adds a notification and queues its email copy. Both are saved with the current change.</summary>
    public static void Add(ErpDbContext db, Guid user, string title, string? href)
    {
        var n = new Notification { UserId = user, Title = title, Href = href, At = DateTime.UtcNow };
        db.Add(n);
        db.Publish(InternalEvents.Notification, new { n.Id });
    }
}

public static class ReportScheduleApi
{
    public static void MapReportSchedules(this IEndpointRouteBuilder api) =>
        api.MapPost("/report-schedules/{id:guid}/run", async (ErpDbContext db, ErpContext c, Guid id, CancellationToken ct) =>
        {
            c.Require("platform.report-schedules.update");
            var s = await db.Set<ReportSchedule>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Record was not found.");
            var (from, to) = s.Range(c.Today);
            db.Publish(InternalEvents.Report, new ReportRun(s.Id, from, to));
            await db.SaveChangesAsync(ct);
            return Results.Accepted();
        }).WithTags("Scheduled reports").WithSummary("Send the report now");
}
