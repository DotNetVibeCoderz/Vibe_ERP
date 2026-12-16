using System.Globalization;
using System.Text.Json;
using BagusErp.Abstractions;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Localization;
using BagusErp.Kernel.Platform;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace BagusErp.Kernel.Email;

/// <summary>Events whose names start with "internal." are work for this application and are never sent to webhooks.</summary>
public static class InternalEvents
{
    public const string Prefix = "internal.", Notification = Prefix + "notification", Report = Prefix + "report-schedule", Workflow = Prefix + "workflow";
}

/// <summary>Sends a copy of a notification by email. The outbox gives retries with growing pauses.</summary>
public sealed class NotificationEmail(ErpDbContext db, TranslationStore texts, ErpContext ctx, IConfiguration config, IEnumerable<IEmailSender> senders) : IEventHandler
{
    public bool Handles(string eventType) => eventType == InternalEvents.Notification;

    public async Task HandleAsync(ErpEvent e, CancellationToken ct)
    {
        if (senders.FirstOrDefault() is not { } mail) return;
        var id = JsonDocument.Parse(e.Payload).RootElement.GetProperty("id").GetGuid();
        var n = await db.Set<Notification>().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (n is null || n.EmailedAt is not null || n.Read) return;
        var userId = n.UserId;
        var u = await db.Set<User>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == userId, ct);
        if (u is not { Active: true, EmailNotifications: true } || string.IsNullOrWhiteSpace(u.Email)) return;
        CultureInfo.CurrentUICulture = CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(u.Culture == "en" ? "en-US" : "id-ID");
        var l = new Localizer(texts, ctx);
        var link = n.Href is not null && config["App:BaseUrl"] is { Length: > 0 } root ? root.TrimEnd('/') + n.Href : null;
        var text = $"{l["Hello {0},", u.DisplayName]}\n\n{n.Title}\n{(link is null ? "" : $"\n{l["Open: {0}", link]}\n")}\n{l["You can turn these emails off in Settings."]}\nBagus ERP";
        await mail.SendAsync(new EmailMessage([u.Email], "[Bagus ERP] " + n.Title, text), ct);
        n.EmailedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
    }
}
