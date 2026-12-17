using BagusErp.Abstractions;
using BagusErp.Inventory.Domain;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Documents;
using BagusErp.Kernel.Localization;
using Microsoft.EntityFrameworkCore;

namespace BagusErp.Inventory.Application;

public sealed record ScanCode(string Code, Guid ItemId, decimal Factor);
public sealed record ScanItem(Guid Id, string Code, string Name, string Uom, bool Batch, bool Serial);
public sealed record ScanChoice(Guid Id, string Name);
public sealed record ScanCatalog(string Language, ScanItem[] Items, ScanCode[] Codes, ScanChoice[] Warehouses, Dictionary<string, string> Texts);

/// <summary>What the barcode screen needs: every barcode, of items and of their packs, and the warehouses.</summary>
public sealed class ScannerService(ErpDbContext db, ErpContext ctx, EntityService entities, Localizer l)
{
    public static readonly string[] Texts =
    [
        "Count stock", "Warehouse", "Scan a barcode or type a code", "Nothing scanned yet.", "Unknown barcode", "Save as stock count", "Saved as {0}. It waits as a draft for review.", "Clear", "Use the camera",
        "Back to Bagus ERP", "Sign in", "Sign in again to save.", "Items", "Units", "Remove"
    ];

    public async Task<ScanCatalog> CatalogAsync(CancellationToken ct = default)
    {
        ctx.Require("inventory.stock-counts.create");
        var items = await db.Set<Item>().AsNoTracking().Where(i => i.Active && i.Type == ItemType.Stock).OrderBy(i => i.Code).Take(20_000)
            .Select(i => new { i.Id, i.Code, i.Name, i.Uom, i.Barcode, i.TrackBatch, i.TrackSerial }).ToListAsync(ct);
        var units = await db.Set<ItemUnit>().AsNoTracking().Where(u => u.Active && u.Barcode != null).Select(u => new { u.ItemId, u.Barcode, u.Factor }).ToListAsync(ct);
        var codes = items.SelectMany(i => new[] { new ScanCode(i.Code.ToUpperInvariant(), i.Id, 1) }.Concat(i.Barcode is { Length: > 0 } b ? [new ScanCode(b, i.Id, 1)] : []))
            .Concat(units.Select(u => new ScanCode(u.Barcode!, u.ItemId, u.Factor))).DistinctBy(c => c.Code).ToArray();
        return new(System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName, [.. items.Select(i => new ScanItem(i.Id, i.Code, i.Name, i.Uom, i.TrackBatch, i.TrackSerial))], codes,
            [.. (await entities.LookupAsync("warehouses", null, 200, ct)).Select(w => new ScanChoice(w.Id, w.Name))], Texts.ToDictionary(t => t, t => l[t].Value));
    }
}
