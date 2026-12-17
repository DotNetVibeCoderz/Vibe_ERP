using BagusErp.Abstractions;
using BagusErp.Inventory.Domain;
using BagusErp.Kernel.Data;
using Microsoft.EntityFrameworkCore;

namespace BagusErp.Inventory.Application;

/// <summary>Makes the variants of an item from lists of values, one item per combination that does not exist yet.</summary>
public sealed class VariantService(ErpDbContext db, ErpContext ctx)
{
    public const int Max = 500;

    /// <param name="attributes">Name → values, such as "Size" → S, M, L.</param>
    public async Task<List<string>> MakeAsync(Guid templateId, IReadOnlyDictionary<string, string[]> attributes, CancellationToken ct = default)
    {
        ctx.Require("inventory.items.create");
        var t = await db.Set<Item>().AsNoTracking().FirstOrDefaultAsync(i => i.Id == templateId, ct) ?? throw new NotFoundException("Record was not found.");
        if (t.TemplateId is not null) throw new BusinessRuleException($"{t.Code} is a variant itself.");
        var lists = attributes.Where(a => !string.IsNullOrWhiteSpace(a.Key)).Select(a => (Name: a.Key.Trim(), Values: a.Value.Select(v => v.Trim()).Where(v => v.Length > 0).Distinct().ToArray())).Where(a => a.Values.Length > 0).ToList();
        if (lists.Count == 0) throw new ValidationException("Give at least one attribute with values.");
        IEnumerable<List<(string Name, string Value)>> combos = [[]];
        foreach (var (name, values) in lists) combos = combos.SelectMany(c => values.Select(v => new List<(string, string)>(c) { (name, v) }));
        var all = combos.ToList();
        if (all.Count > Max) throw new ValidationException($"That makes {all.Count} variants; at most {Max} at a time.");
        var existing = await db.Set<Item>().Where(i => i.TemplateId == templateId).Select(i => i.Attributes).ToListAsync(ct);
        var made = new List<string>();
        foreach (var c in all)
        {
            var label = string.Join("; ", c.Select(x => $"{x.Name}: {x.Value}"));
            if (existing.Contains(label)) continue;
            var suffix = string.Concat(c.Select(x => "-" + new string([.. x.Value.ToUpperInvariant().Where(char.IsLetterOrDigit)])));
            var code = (t.Code + suffix) is var full && full.Length <= 64 ? full : full[..64];
            db.Add(new Item
            {
                Code = code, Name = $"{t.Name} ({string.Join(", ", c.Select(x => x.Value))})", TemplateId = t.Id, Attributes = label, Type = t.Type, Category = t.Category, Uom = t.Uom,
                SalesPrice = t.SalesPrice, PurchasePrice = t.PurchasePrice, TaxCode = t.TaxCode, Costing = t.Costing, TrackBatch = t.TrackBatch, TrackSerial = t.TrackSerial,
                ReorderPoint = t.ReorderPoint, ReorderQty = t.ReorderQty, LeadTimeDays = t.LeadTimeDays
            });
            made.Add(code);
        }
        await db.SaveChangesAsync(ct);
        return made;
    }
}
