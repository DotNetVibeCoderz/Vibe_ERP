using BagusErp.Abstractions;
using BagusErp.Kernel.Data;
using Microsoft.EntityFrameworkCore;
using ValidationException = BagusErp.Abstractions.ValidationException;

namespace BagusErp.Kernel.Platform;

/// <summary>When an invoice is paid, possibly in parts: 30% now and 70% after 60 days.</summary>
[ErpType("payment-terms", "Payment terms", Icon = "CalendarMonth")]
public sealed class PaymentTerm : MasterEntity
{
    public List<PaymentTermLine> Lines { get; set; } = [];

    /// <summary>The instalments of an amount. The last one takes what rounding leaves, so they add up exactly.</summary>
    public List<(DateOnly Due, decimal Amount)> Split(DateOnly date, decimal total, int decimals)
    {
        var parts = new List<(DateOnly, decimal)>();
        decimal before = 0, done = 0;
        foreach (var l in Lines.OrderBy(l => l.Days).ThenBy(l => l.LineNo))
        {
            before += l.Percent;
            var upTo = before >= 100 ? total : Money.Round(total * before / 100, decimals);
            parts.Add((date.AddDays(l.Days), upTo - done));
            done = upTo;
        }
        return parts;
    }
}

public sealed class PaymentTermLine : DocumentLine
{
    [Field("Percent", Order = 1, Required = true)] public decimal Percent { get; set; }
    [Field("Days after the invoice", Order = 2)] public int Days { get; set; }
}

public sealed class PaymentTermRule : IRecordRule
{
    public Task CheckAsync(AuditableEntity record, CancellationToken ct)
    {
        var t = (PaymentTerm)record;
        if (t.Lines.Count == 0) throw new ValidationException("Add at least one line.");
        if (t.Lines.Any(l => l.Percent <= 0 || l.Days is < 0 or > 3650)) throw new ValidationException("Each instalment needs a percentage above zero and 0 to 3650 days.");
        if (t.Lines.Sum(l => l.Percent) != 100) throw new ValidationException("The instalments must add up to 100%.");
        return Task.CompletedTask;
    }
}

public static class PaymentTerms
{
    /// <summary>The term of the document, or else of the partner, with its lines; null when neither has one.</summary>
    public static async Task<PaymentTerm?> OfAsync(ErpDbContext db, TradeDocument doc, CancellationToken ct)
    {
        if (doc.PaymentTermId is null && doc.PartnerId != Guid.Empty) { var partner = doc.PartnerId; doc.PaymentTermId = await db.Set<Partner>().Where(p => p.Id == partner).Select(p => p.PaymentTermId).FirstOrDefaultAsync(ct); }
        if (doc.PaymentTermId is not { } id) return null;
        return await db.Set<PaymentTerm>().AsNoTracking().FirstOrDefaultAsync(t => t.Id == id, ct) ?? throw new ValidationException("The payment term was not found.");
    }
}
