using BagusErp.Abstractions;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Documents;
using BagusErp.Manufacturing.Domain;
using Microsoft.EntityFrameworkCore;

namespace BagusErp.Manufacturing.Application;

public sealed class EngineeringChangeHandler(ErpDbContext db) : DocumentHandler<EngineeringChange>
{
    protected override async Task BeforeSaveAsync(EngineeringChange e, CancellationToken ct)
    {
        // A new change starts from the materials as they are.
        if (e.Lines.Count > 0) return;
        var bom = await db.Set<Bom>().AsNoTracking().FirstOrDefaultAsync(b => b.Id == e.BomId, ct) ?? throw new ValidationException("The bill of materials was not found.");
        e.Lines.AddRange(bom.Lines.OrderBy(l => l.LineNo).Select((l, i) => new EngineeringChangeLine { LineNo = i + 1, ItemId = l.ItemId, Qty = l.Qty, ScrapPct = l.ScrapPct, ByProduct = l.ByProduct, CostSharePct = l.CostSharePct }));
    }

    protected override async Task PostAsync(EngineeringChange e, CancellationToken ct)
    {
        var bom = await db.Set<Bom>().FirstOrDefaultAsync(b => b.Id == e.BomId, ct) ?? throw new ValidationException("The bill of materials was not found.");
        bom.Revision++;
        var archive = new Bom
        {
            Code = $"{bom.Code}-R{bom.Revision - 1}", Name = $"{bom.Name} (revision {bom.Revision - 1})", ItemId = bom.ItemId, OutputQty = bom.OutputQty, RoutingId = bom.RoutingId, RequireInspection = bom.RequireInspection, Active = false, Revision = bom.Revision - 1,
            Lines = [.. bom.Lines.Select(l => new BomLine { LineNo = l.LineNo, ItemId = l.ItemId, Qty = l.Qty, ScrapPct = l.ScrapPct, ByProduct = l.ByProduct, CostSharePct = l.CostSharePct })]
        };
        db.Add(archive);
        bom.Lines.Clear();
        bom.Lines.AddRange(e.Lines.OrderBy(l => l.LineNo).Select((l, i) => new BomLine { LineNo = i + 1, ItemId = l.ItemId, Qty = l.Qty, ScrapPct = l.ScrapPct, ByProduct = l.ByProduct, CostSharePct = l.CostSharePct }));
        // The same checks as when the bill is edited by hand: no loops, a sensible share of the cost.
        await new BomRule(db).CheckAsync(bom, ct);
        e.ArchivedAs = archive.Code;
    }

    protected override Task CancelAsync(EngineeringChange e, CancellationToken ct) => throw new BusinessRuleException("A posted engineering change is undone by a new change.");
}
