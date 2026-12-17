using System.Globalization;
using System.Text;
using BagusErp.Abstractions;
using BagusErp.Finance.Contracts;
using BagusErp.Finance.Domain;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Email;
using BagusErp.Kernel.Localization;
using BagusErp.Kernel.Platform;
using BagusErp.Kernel.Security;
using Microsoft.EntityFrameworkCore;

namespace BagusErp.Finance.Application;

/// <summary>
/// E-mails customers about invoices that are late. The parameter <c>finance.reminder-days</c> lists the levels in days after the due date,
/// such as "3, 14, 30"; each invoice gets each level once. Without the parameter, or without e-mail, nothing is sent.
/// </summary>
public sealed class ReminderService(ErpDbContext db, ErpContext ctx, ParameterService parameters, TranslationStore texts, IEnumerable<IEmailSender> senders)
{
    public const string Days = "finance.reminder-days";

    public async Task<int> SendAsync(CancellationToken ct = default)
    {
        if (senders.FirstOrDefault() is not { } mail) return 0;
        var levels = (await parameters.GetAsync(Days, null, ct) ?? "").Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries)
            .Select(x => int.TryParse(x, out var d) ? d : -1).Where(d => d >= 0).Distinct().Order().ToArray();
        if (levels.Length == 0) return 0;
        var today = ctx.Today;
        var first = today.AddDays(-levels[0]);
        var late = await db.Set<OpenItem>().AsNoTracking().Where(i => i.Kind == OpenItemKind.Receivable && i.Active && i.DueDate <= first && i.ReminderLevel < levels.Length).ToListAsync(ct);
        var due = late.Select(i => (Item: i, Level: levels.Count(l => today.DayNumber - i.DueDate.DayNumber >= l))).Where(x => x.Level > x.Item.ReminderLevel).ToList();
        var ids = due.Select(x => x.Item.PartnerId).Distinct().ToArray();
        var partners = await db.Set<Partner>().AsNoTracking().Where(p => ids.Contains(p.Id) && p.SendReminders && p.Email != null && p.Email != "").ToDictionaryAsync(p => p.Id, ct);
        var company = await db.Set<Company>().AsNoTracking().FirstAsync(c => c.Id == ctx.CompanyId, ct);
        CultureInfo.CurrentUICulture = CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("id-ID");
        var l = new Localizer(texts, ctx);
        var sent = 0;
        foreach (var g in due.Where(x => partners.ContainsKey(x.Item.PartnerId)).GroupBy(x => x.Item.PartnerId))
        {
            // Claim first, so two nodes never send the same reminder; give it back when the mail fails.
            var claimed = new List<(OpenItem Item, int Level)>();
            foreach (var x in g)
                if (await db.Set<OpenItem>().Where(i => i.Id == x.Item.Id && i.ReminderLevel == x.Item.ReminderLevel).ExecuteUpdateAsync(u => u.SetProperty(i => i.ReminderLevel, x.Level).SetProperty(i => i.RemindedOn, today), ct) == 1) claimed.Add(x);
            if (claimed.Count == 0) continue;
            var p = partners[g.Key];
            var body = new StringBuilder($"{l["Dear {0},", p.Name]}\n\n{l["According to our records these invoices are still open:"]}\n\n");
            foreach (var (item, _) in claimed.OrderBy(x => x.Item.DueDate))
                body.AppendLine($"- {item.Code}: {item.Currency} {item.Amount - item.Paid:N0}, {l["due {0:dd MMM yyyy}, {1} days ago", item.DueDate, today.DayNumber - item.DueDate.DayNumber]}");
            body.Append($"\n{l["Please pay, or tell us when you already have."]}\n\n{company.Name}\n{company.Phone}\n{company.Email}");
            try
            {
                await mail.SendAsync(new EmailMessage([p.Email!], $"{company.Name}: {l["Reminder of open invoices"]}", body.ToString()), ct);
                sent++;
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                foreach (var (item, _) in claimed) await db.Set<OpenItem>().Where(i => i.Id == item.Id).ExecuteUpdateAsync(u => u.SetProperty(i => i.ReminderLevel, item.ReminderLevel).SetProperty(i => i.RemindedOn, item.RemindedOn), ct);
                throw;
            }
        }
        return sent;
    }
}

/// <summary>Sends reminders for every company, at most every ten minutes.</summary>
public sealed class ReminderJob(ErpScopeFactory scopes) : IScheduledJob
{
    private DateTime _last;

    public async Task<int> RunAsync(DateTime now, CancellationToken ct)
    {
        if (now - _last < TimeSpan.FromMinutes(10)) return 0;
        _last = now;
        List<Company> companies;
        await using (var scope = scopes.CreateSystem())
            companies = await scope.ServiceProvider.GetRequiredService<ErpDbContext>().Set<Company>().IgnoreQueryFilters().AsNoTracking().ToListAsync(ct);
        var sent = 0;
        foreach (var c in companies)
        {
            await using var scope = scopes.CreateSystem(c.TenantId, c.Id);
            sent += await scope.ServiceProvider.GetRequiredService<ReminderService>().SendAsync(ct);
        }
        return sent;
    }
}
