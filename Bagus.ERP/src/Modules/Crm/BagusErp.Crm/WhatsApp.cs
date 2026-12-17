using System.ComponentModel.DataAnnotations;
using System.Text.Json.Nodes;
using BagusErp.Abstractions;
using ValidationException = BagusErp.Abstractions.ValidationException;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Extending;
using BagusErp.Kernel.Platform;
using Microsoft.EntityFrameworkCore;

namespace BagusErp.Crm;

public sealed record WhatsAppMessage([Required] Guid PartnerId, [Required, MaxLength(4096)] string Text, string Connection = "whatsapp", string? PhoneNumberId = null);
public sealed record WhatsAppSent(string To, string? MessageId);

/// <summary>
/// Sends a WhatsApp message to a partner through the WhatsApp Business Cloud API. The connection (code "whatsapp" by default) holds the
/// address https://graph.facebook.com/v21.0/ and the access token as bearer; the sending number's id comes from the call or the parameter
/// crm.whatsapp-phone-id. Free text reaches a customer only within 24 hours of their last message, as WhatsApp rules say.
/// </summary>
public sealed class WhatsAppFunction(ErpDbContext db, ErpContext ctx, ConnectionClient connections, ParameterService parameters) : ErpFunction<WhatsAppMessage, WhatsAppSent>
{
    public override string Key => "crm-whatsapp-send";
    public override string Title => "Send a WhatsApp message";
    public override string Description => "Sends a text to the phone number of a partner through the WhatsApp connection.";
    public override string Permission => "crm.tickets.update";
    public override bool External => true;

    /// <summary>Indonesian numbers as WhatsApp wants them: digits only, 62 instead of a leading 0.</summary>
    public static string Number(string phone)
    {
        var digits = new string([.. phone.Where(char.IsDigit)]);
        if (digits.StartsWith('0')) digits = "62" + digits[1..];
        if (digits.Length is < 8 or > 15) throw new ValidationException("The phone number of the partner is not valid.");
        return digits;
    }

    protected override async Task<WhatsAppSent> RunAsync(WhatsAppMessage m, CancellationToken ct)
    {
        var phone = await db.Set<Partner>().AsNoTracking().Where(p => p.Id == m.PartnerId).Select(p => p.Phone).FirstOrDefaultAsync(ct) ?? throw new ValidationException("The partner has no phone number.");
        var from = m.PhoneNumberId ?? await parameters.GetAsync("crm.whatsapp-phone-id", null, ct) ?? throw new ValidationException("Set the parameter crm.whatsapp-phone-id to the id of the sending number.");
        if (!from.All(char.IsDigit)) throw new ValidationException("The id of the sending number has only digits.");
        var to = Number(phone);
        var body = new JsonObject { ["messaging_product"] = "whatsapp", ["to"] = to, ["type"] = "text", ["text"] = new JsonObject { ["body"] = m.Text } };
        var answer = await connections.SendAsync(ctx, m.Connection, "POST", $"{from}/messages", body, null, $"wa-{SequentialId.Next():N}", ct);
        return new(to, answer["messages"]?[0]?["id"]?.ToString());
    }
}
