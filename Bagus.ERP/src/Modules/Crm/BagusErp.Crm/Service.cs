using BagusErp.Abstractions;
using BagusErp.Crm.Domain;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Documents;
using Microsoft.EntityFrameworkCore;

namespace BagusErp.Crm;

/// <summary>Deadlines of a ticket from its service level, and when it was answered and solved.</summary>
public sealed class TicketRule(ErpDbContext db) : IRecordRule
{
    public async Task CheckAsync(AuditableEntity record, CancellationToken ct)
    {
        var t = (Ticket)record;
        var now = DateTime.UtcNow;
        var opened = t.CreatedAt == default ? now : t.CreatedAt;
        if (t.RespondBy is null)
        {
            var (priority, partner) = (t.Priority, t.PartnerId);
            var level = await db.Set<ServiceLevel>().AsNoTracking().Where(l => l.Active && l.Priority == priority && (l.PartnerId == null || l.PartnerId == partner)).OrderBy(l => l.PartnerId == null).FirstOrDefaultAsync(ct);
            if (level is not null) (t.RespondBy, t.ResolveBy) = (opened.AddHours((double)level.RespondHours), opened.AddHours((double)level.ResolveHours));
        }
        if (t.Status != TicketStatus.Open) t.RespondedAt ??= now;
        t.ResolvedAt = t.Status == TicketStatus.Closed ? t.ResolvedAt ?? now : null;
        t.Late = Late(t, now);
    }

    public static bool Late(Ticket t, DateTime now) => (t.RespondBy is { } r && (t.RespondedAt ?? now) > r) || (t.ResolveBy is { } s && (t.ResolvedAt ?? now) > s);
}

public sealed class AppointmentRule(ErpDbContext db) : IRecordRule
{
    public async Task CheckAsync(AuditableEntity record, CancellationToken ct)
    {
        var a = (Appointment)record;
        if (!TimeOnly.TryParse(a.Starts, out var start) || a.Minutes is <= 0 or > 24 * 60) throw new ValidationException("Give a start such as 09:30 and a length in minutes.");
        a.Person = a.Person.Trim();
        if (a.Status == AppointmentStatus.Cancelled) return;
        var (id, date, person) = (a.Id, a.Date, a.Person);
        var end = start.AddMinutes(a.Minutes);
        foreach (var o in await db.Set<Appointment>().AsNoTracking().Where(x => x.Id != id && x.Date == date && x.Person == person && x.Status != AppointmentStatus.Cancelled && x.Active).ToListAsync(ct))
            if (TimeOnly.TryParse(o.Starts, out var s) && s < end && s.AddMinutes(o.Minutes) > start) throw new BusinessRuleException($"{person} already has {o.Name} at {o.Starts}.");
    }
}

public sealed class ServiceVisitHandler(ErpDbContext db) : DocumentHandler<ServiceVisit>
{
    protected override Task ValidateAsync(ServiceVisit v, CancellationToken ct) => v.Hours is < 0 or > 24 ? throw new ValidationException("Hours are between 0 and 24.") : Task.CompletedTask;

    protected override async Task PostAsync(ServiceVisit v, CancellationToken ct)
    {
        if (!v.CloseTicket || v.TicketId is not { } id || await db.Set<Ticket>().FirstOrDefaultAsync(t => t.Id == id, ct) is not { } t) return;
        t.Status = TicketStatus.Closed;
        var now = DateTime.UtcNow;
        (t.RespondedAt, t.ResolvedAt) = (t.RespondedAt ?? now, t.ResolvedAt ?? now);
        t.Late = TicketRule.Late(t, now);
    }
}

public sealed class ServiceQueries(ErpDbContext db, ErpContext ctx)
{
    /// <summary>Tickets opened in the period, and how many were answered and solved in time.</summary>
    public async Task<TableModel> LevelsAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        // The days are the company's days; the times are stored in UTC.
        DateTime a = ErpClock.ToUtc(from.ToDateTime(default), ctx.TimeZone), b = ErpClock.ToUtc(to.AddDays(1).ToDateTime(default), ctx.TimeZone);
        var tickets = await db.Set<Ticket>().AsNoTracking().Where(t => t.CreatedAt >= a && t.CreatedAt < b).ToListAsync(ct);
        var now = DateTime.UtcNow;
        static decimal Pct(int part, int all) => all == 0 ? 0 : Math.Round(100m * part / all, 1);
        return new("", [new("Priority", "Priority"), new("Tickets", "Tickets", true), new("Answered in time %", "Answered in time %", true), new("Solved in time %", "Solved in time %", true), new("Open and late", "Open and late", true)],
            [.. tickets.GroupBy(t => t.Priority).OrderByDescending(g => g.Key).Select(g => new object?[] { g.Key.ToString(), (decimal)g.Count(),
                Pct(g.Count(t => t.RespondBy is { } r && t.RespondedAt is { } x && x <= r), g.Count(t => t.RespondBy is not null && t.RespondedAt is not null)),
                Pct(g.Count(t => t.ResolveBy is { } r && t.ResolvedAt is { } x && x <= r), g.Count(t => t.ResolveBy is not null && t.ResolvedAt is not null)),
                (decimal)g.Count(t => t.Status != TicketStatus.Closed && TicketRule.Late(t, now)) })]);
    }

    /// <summary>Hours planned per person and day for the next two weeks, from appointments and visits.</summary>
    public async Task<TableModel> LoadAsync(DateOnly from, CancellationToken ct)
    {
        var to = from.AddDays(13);
        var appointments = await db.Set<Appointment>().AsNoTracking().Where(x => x.Active && x.Status == AppointmentStatus.Planned && x.Date >= from && x.Date <= to).Select(x => new { x.Person, x.Date, Hours = x.Minutes / 60m }).ToListAsync(ct);
        var visits = await db.Set<ServiceVisit>().AsNoTracking().Where(x => x.Status != DocumentStatus.Cancelled && x.Status != DocumentStatus.Posted && x.Date >= from && x.Date <= to).Select(x => new { Person = x.Technician, x.Date, x.Hours }).ToListAsync(ct);
        var all = appointments.Concat(visits).ToList();
        var days = Enumerable.Range(0, 14).Select(i => from.AddDays(i)).ToList();
        return new("", [new("Person", "Person"), .. days.Select(d => new TableColumn(d.ToString("dd MMM"), d.ToString("dd MMM"), true)), new("Total", "Total", true)],
            [.. all.GroupBy(x => x.Person).OrderBy(g => g.Key).Select(g => (object?[])[g.Key, .. days.Select(d => (object?)Math.Round(g.Where(x => x.Date == d).Sum(x => x.Hours), 2)), Math.Round(g.Sum(x => x.Hours), 2)])]);
    }
}
