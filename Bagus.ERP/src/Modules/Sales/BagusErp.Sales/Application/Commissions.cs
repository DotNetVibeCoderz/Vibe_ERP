using BagusErp.Abstractions;
using BagusErp.Finance.Contracts;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Documents;
using BagusErp.Kernel.Platform;
using BagusErp.Kernel.Reporting;
using BagusErp.Sales.Domain;
using Microsoft.EntityFrameworkCore;

namespace BagusErp.Sales.Application;

/// <summary>
/// Commission over invoices that had none yet. The lines are made from the invoices each time the draft is saved; only a rate that was typed in
/// stays. A credit note takes commission back once its invoice has earned it.
/// </summary>
public sealed class CommissionRunHandler(ErpDbContext db, ILedger ledger, ISubledger subledger) : DocumentHandler<CommissionRun>
{
    private const string Type = "commission-runs";

    private async Task RefreshAsync(CommissionRun run, CancellationToken ct)
    {
        var until = run.Until ??= run.Date;
        var only = run.SalesPersonId;
        var typed = run.Lines.GroupBy(l => l.SourceId).ToDictionary(g => g.Key, g => g.First().RatePct);
        var people = await db.Set<SalesPerson>().AsNoTracking().ToDictionaryAsync(p => p.Id, ct);
        var invoices = await db.Set<SalesInvoice>().AsNoTracking().Where(i => i.Status == DocumentStatus.Posted && i.SalesPersonId != null && i.CommissionRunId == null && i.Date <= until && (only == null || i.SalesPersonId == only))
            .OrderBy(i => i.Id).Select(i => new { i.Id, i.DocNo, i.Date, Person = i.SalesPersonId!.Value, Base = i.Subtotal * i.ExchangeRate }).ToListAsync(ct);
        var waiting = invoices.Where(i => people[i.Person].Basis == CommissionBasis.Paid).Select(i => i.Id).ToArray();
        var paid = await subledger.SettledAsync("sales-invoices", waiting, ct);
        invoices.RemoveAll(i => people[i.Person].Basis == CommissionBasis.Paid && !paid.Contains(i.Id));
        var included = invoices.Select(i => i.Id).ToArray();
        var earned = db.Set<SalesInvoice>().Where(i => i.CommissionRunId != null || included.Contains(i.Id)).Select(i => i.Id);
        var credits = await db.Set<CreditNote>().AsNoTracking().Where(c => c.Status == DocumentStatus.Posted && c.SalesPersonId != null && c.CommissionRunId == null && c.Date <= until && (only == null || c.SalesPersonId == only) && earned.Contains(c.InvoiceId))
            .OrderBy(c => c.Id).Select(c => new { c.Id, c.DocNo, c.Date, Person = c.SalesPersonId!.Value, Base = -c.Subtotal * c.ExchangeRate }).ToListAsync(ct);

        var company = db.Context.CompanyId;
        var home = await db.Set<Company>().Where(c => c.Id == company).Select(c => c.Currency).FirstAsync(ct);
        run.Lines.Clear();
        foreach (var x in invoices.Concat(credits).OrderBy(x => people[x.Person].Name).ThenBy(x => x.Date).ThenBy(x => x.Id))
        {
            var rate = typed.TryGetValue(x.Id, out var own) ? own : people[x.Person].RatePct;
            if (rate is < 0 or > 100) throw new ValidationException($"{x.DocNo}: a commission rate is between 0 and 100%.");
            run.Lines.Add(new() { LineNo = run.Lines.Count + 1, SalesPersonId = x.Person, SourceId = x.Id, DocumentNo = x.DocNo, DocumentDate = x.Date, Base = Money.RoundFor(x.Base, home), RatePct = rate, Amount = Money.RoundFor(x.Base * rate / 100, home) });
        }
        run.Total = run.Lines.Sum(l => l.Amount);
    }

    protected override Task BeforeSaveAsync(CommissionRun run, CancellationToken ct) => RefreshAsync(run, ct);

    protected override Task ValidateAsync(CommissionRun run, CancellationToken ct) =>
        run.Lines.Count > 0 ? Task.CompletedTask : throw new BusinessRuleException("There are no invoices that still need commission.");

    protected override async Task PostAsync(CommissionRun run, CancellationToken ct)
    {
        var before = run.Lines.Select(l => (l.SourceId, l.Amount)).ToHashSet();
        await RefreshAsync(run, ct);
        if (!before.SetEquals(run.Lines.Select(l => (l.SourceId, l.Amount)))) throw new ConflictException("Invoices or payments changed after this run was saved. Open it and save it again.");
        await MarkAsync(run, run.Id, ct);

        var ids = run.Lines.Select(l => l.SalesPersonId).Distinct().ToArray();
        var people = await db.Set<SalesPerson>().AsNoTracking().Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);
        var lines = new List<PostingLine>();
        foreach (var g in run.Lines.GroupBy(l => l.SalesPersonId))
        {
            var (person, amount) = (people[g.Key], g.Sum(l => l.Amount));
            if (amount == 0) continue;
            lines.Add(new(AccountKeys.CommissionExpense, amount, person.Name));
            // With a partner the commission becomes a bill that a payment can settle, withholding tax included.
            var bill = person.PartnerId is not null && amount > 0;
            lines.Add(new(bill ? AccountKeys.Payable : AccountKeys.CommissionPayable, -amount, person.Name, bill ? person.PartnerId : null));
            if (bill) await subledger.OpenAsync(new(OpenItemKind.Payable, person.PartnerId!.Value, Type, g.First().Id, $"{run.DocNo}-{person.Code}", run.Date, run.Date, await HomeAsync(ct), 1, amount), ct);
        }
        if (lines.Count > 0) await ledger.PostAsync(new(Type, run.Id, run.DocNo, run.Date, $"Sales commission {run.DocNo}", lines), ct);
    }

    protected override async Task CancelAsync(CommissionRun run, CancellationToken ct)
    {
        foreach (var l in run.Lines) await subledger.VoidAsync(Type, l.Id, ct);
        await MarkAsync(run, null, ct);
        await ledger.ReverseAsync(Type, run.Id, db.Today, ct);
    }

    private async Task<string> HomeAsync(CancellationToken ct) { var company = db.Context.CompanyId; return await db.Set<Company>().Where(c => c.Id == company).Select(c => c.Currency).FirstAsync(ct); }

    private async Task MarkAsync(CommissionRun run, Guid? mark, CancellationToken ct)
    {
        var ids = run.Lines.Select(l => l.SourceId).ToArray();
        foreach (var i in await db.Set<SalesInvoice>().Where(i => ids.Contains(i.Id)).ToListAsync(ct)) i.CommissionRunId = mark;
        foreach (var c in await db.Set<CreditNote>().Where(i => ids.Contains(i.Id)).ToListAsync(ct)) c.CommissionRunId = mark;
    }
}

public sealed class CommissionQueries(ErpDbContext db)
{
    /// <summary>Each target with the net sales of its period so far. Territories count their customers, also those of territories below them.</summary>
    public async Task<TableModel> TargetsAsync(DateOnly to, CancellationToken ct)
    {
        var targets = await db.Set<SalesTarget>().AsNoTracking().Where(t => t.Active && t.From <= to).OrderBy(t => t.From).ThenBy(t => t.Name).ToListAsync(ct);
        var territories = await db.Set<Territory>().AsNoTracking().ToListAsync(ct);
        var people = await db.Set<SalesPerson>().AsNoTracking().ToDictionaryAsync(p => p.Id, p => p.Name, ct);
        HashSet<Guid> Below(Guid root) { var all = new HashSet<Guid> { root }; for (var grew = true; grew;) { grew = false; foreach (var t in territories) if (t.ParentId is { } p && all.Contains(p) && all.Add(t.Id)) grew = true; } return all; }
        var partners = await db.Set<Partner>().AsNoTracking().Where(p => p.TerritoryId != null).Select(p => new { p.Id, p.TerritoryId }).ToListAsync(ct);
        var rows = new List<object?[]>();
        foreach (var t in targets)
        {
            var end = t.To < to ? t.To : to;
            var docs = db.Set<SalesInvoice>().AsNoTracking().Where(i => i.Status == DocumentStatus.Posted && i.Date >= t.From && i.Date <= end).Select(i => new { i.PartnerId, i.SalesPersonId, Net = i.Subtotal * i.ExchangeRate })
                .Concat(db.Set<CreditNote>().AsNoTracking().Where(i => i.Status == DocumentStatus.Posted && i.Date >= t.From && i.Date <= end).Select(i => new { i.PartnerId, i.SalesPersonId, Net = -i.Subtotal * i.ExchangeRate }));
            if (t.SalesPersonId is { } person) docs = docs.Where(d => d.SalesPersonId == person);
            if (t.TerritoryId is { } territory)
            {
                var area = Below(territory);
                var customers = partners.Where(p => area.Contains(p.TerritoryId!.Value)).Select(p => p.Id).ToArray();
                docs = docs.Where(d => customers.Contains(d.PartnerId));
            }
            var actual = (await docs.Select(d => d.Net).ToListAsync(ct)).Sum();
            rows.Add([t.Name, t.SalesPersonId is { } sp ? people.GetValueOrDefault(sp) : null, t.TerritoryId is { } tt ? territories.Find(x => x.Id == tt)?.Name : null, t.From, t.To, t.Amount, actual, t.Amount == 0 ? 0 : Money.Round(actual / t.Amount * 100, 1)]);
        }
        static TableColumn N(string l) => new(l, l, true);
        return new("", [new("Target", "Target"), new("Salesperson", "Salesperson"), new("Territory", "Territory"), new("From", "From"), new("To", "To"), N("Target amount"), N("Net sales"), N("Reached %")], rows);
    }

    /// <summary>Net sales per salesperson in a period, and the commission booked over them so far.</summary>
    public async Task<TableModel> ReportAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var people = await db.Set<SalesPerson>().AsNoTracking().OrderBy(p => p.Name).ToListAsync(ct);
        var sales = await db.Set<SalesInvoice>().AsNoTracking().Where(i => i.Status == DocumentStatus.Posted && i.SalesPersonId != null && i.Date >= from && i.Date <= to).Select(i => new { i.Id, i.SalesPersonId, Net = i.Subtotal * i.ExchangeRate, Done = i.CommissionRunId != null }).ToListAsync(ct);
        sales.AddRange(await db.Set<CreditNote>().AsNoTracking().Where(i => i.Status == DocumentStatus.Posted && i.SalesPersonId != null && i.Date >= from && i.Date <= to).Select(i => new { i.Id, i.SalesPersonId, Net = -i.Subtotal * i.ExchangeRate, Done = i.CommissionRunId != null }).ToListAsync(ct));
        var booked = (await db.Set<CommissionRun>().AsNoTracking().Where(r => r.Status == DocumentStatus.Posted).SelectMany(r => r.Lines).Where(l => l.DocumentDate >= from && l.DocumentDate <= to).Select(l => new { l.SalesPersonId, l.Amount }).ToListAsync(ct))
            .GroupBy(l => l.SalesPersonId).ToDictionary(g => g.Key, g => g.Sum(l => l.Amount));
        static TableColumn N(string l) => new(l, l, true);
        return new("", [new("Salesperson", "Salesperson"), N("Documents"), N("Net sales"), N("Without commission yet"), N("Commission")],
            [.. people.Select(p => (p, Mine: sales.Where(s => s.SalesPersonId == p.Id).ToArray())).Where(x => x.Mine.Length > 0).Select(x => new object?[] { x.p.Name, x.Mine.Length, x.Mine.Sum(s => s.Net), x.Mine.Where(s => !s.Done).Sum(s => s.Net), booked.GetValueOrDefault(x.p.Id) })]);
    }
}
