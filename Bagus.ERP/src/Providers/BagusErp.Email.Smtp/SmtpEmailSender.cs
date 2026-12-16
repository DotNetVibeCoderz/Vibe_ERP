using BagusErp.Abstractions;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Configuration;
using MimeKit;

namespace BagusErp.Email.Smtp;

/// <summary>Reads Email (Host, Port, UserName, Password, From, FromName, Security). Security: StartTls (default), SslOnConnect, None or Auto.</summary>
public sealed class SmtpEmailSender(IConfiguration config) : IEmailSender
{
    public async Task SendAsync(EmailMessage m, CancellationToken ct)
    {
        var s = config.GetSection("Email");
        var mime = new MimeMessage { Subject = m.Subject };
        mime.From.Add(new MailboxAddress(s["FromName"] ?? "Bagus ERP", s["From"]!));
        // Recipients do not see each other.
        (m.To.Count == 1 ? mime.To : mime.Bcc).AddRange(m.To.Select(MailboxAddress.Parse));
        var body = new BodyBuilder { TextBody = m.Text };
        foreach (var a in m.Attachments ?? []) body.Attachments.Add(a.FileName, a.Data, ContentType.Parse(a.ContentType));
        mime.Body = body.ToMessageBody();
        using var client = new SmtpClient { Timeout = 30_000 };
        await client.ConnectAsync(s["Host"]!, s.GetValue("Port", 587), s.GetValue("Security", SecureSocketOptions.StartTls), ct);
        if (s["UserName"] is { Length: > 0 } user) await client.AuthenticateAsync(user, s["Password"] ?? "", ct);
        await client.SendAsync(mime, ct);
        await client.DisconnectAsync(true, ct);
    }
}

public static class SmtpSetup
{
    public static IServiceCollection AddSmtpEmail(this IServiceCollection services, IConfiguration config)
    {
        if (string.IsNullOrWhiteSpace(config["Email:From"])) throw new InvalidOperationException("Set Email:From.");
        return services.AddSingleton<IEmailSender, SmtpEmailSender>();
    }
}
