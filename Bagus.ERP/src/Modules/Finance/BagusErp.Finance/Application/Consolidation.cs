using System.Text.Json.Nodes;
using BagusErp.Abstractions;
using BagusErp.Finance.Contracts;
using BagusErp.Finance.Domain;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Documents;
using BagusErp.Kernel.Platform;
using Microsoft.EntityFrameworkCore;

namespace BagusErp.Finance.Application;

/// <summary>
/// Finds what the companies of the group owe each other and sold to each other, and proposes journals that take it out of the consolidated
/// figures. The proposals are drafts in the consolidation book: a person checks them, for example for profit in goods that are still in stock.
/// </summary>
public sealed class ConsolidationService(ErpDbContext db, ErpContext ctx, DocumentService documents, FinanceReports reports, Ledger ledger)
{
    public const string Permission = "finance.consolidation.eliminate";
    private static readonly string[] SaleTypes = ["sales-invoices", "credit-notes"], PurchaseTypes = ["purchase-invoices", "debit-notes"];

    private IQueryable<T> Everywhere<T>() where T : class => db.Set<T>().AsNoTracking().IgnoreQueryFilters([ErpDbContext.CompanyFilter]);

    private Task<Dictionary<Guid, Guid>> GroupPartnersAsync(CancellationToken ct) => db.Set<Partner>().AsNoTracking().Where(p => p.GroupCompanyId != null).ToDictionaryAsync(p => p.Id, p => p.GroupCompanyId!.Value, ct);

    /// <summary>Receivables of one company next to the payables of the other. A difference means one side has not booked an invoice or payment yet.</summary>
    public async Task<TableModel> IntercompanyAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var rows = (await BalancesAsync(to, ct)).Select(b => new object?[] { b.SellerName, b.BuyerName, b.Receivable, b.Payable, b.Receivable - b.Payable }).ToList();
        return new("", [new("Company", "Company"), new("Owed by", "Owed by"), new("Receivable", "Receivable", true), new("Payable", "Payable", true), new("Difference", "Difference", true)], rows);
    }

    private sealed record Pair(Guid Seller, Guid Buyer, string SellerName, string BuyerName, decimal Receivable, decimal Payable);

    private async Task<List<Pair>> BalancesAsync(DateOnly asOf, CancellationToken ct)
    {
        ctx.Require("finance.consolidation.read");
        var partners = await GroupPartnersAsync(ct);
        var ids = partners.Keys.ToArray();
        var keys = new[] { AccountKeys.Receivable, AccountKeys.Payable };
        var accounts = await db.Set<Account>().AsNoTracking().Where(a => a.SystemKey != null && keys.Contains(a.SystemKey)).ToDictionaryAsync(a => a.Id, a => a.SystemKey!, ct);
        var accountIds = accounts.Keys.ToArray();
        // From the ledger, not the open items: that is what the consolidated balance sheet adds up.
        var sums = await Everywhere<JournalEntry>().Where(j => j.PostedAt != null && j.Date <= asOf && (j.Book == Book.All || j.Book == Book.Commercial))
            .SelectMany(j => j.Lines.Where(l => l.PartnerId != null && ids.Contains(l.PartnerId.Value) && accountIds.Contains(l.AccountId)), (j, l) => new { j.CompanyId, l.PartnerId, l.AccountId, Net = l.Debit - l.Credit })
            .GroupBy(x => new { x.CompanyId, x.PartnerId, x.AccountId }).Select(g => new { g.Key.CompanyId, g.Key.PartnerId, g.Key.AccountId, Net = g.Sum(x => x.Net) }).ToListAsync(ct);
        var rates = await reports.CompanyRatesAsync(ct);
        var names = await db.Set<Company>().AsNoTracking().ToDictionaryAsync(c => c.Id, c => c.Name, ct);
        var found = new Dictionary<(Guid, Guid), (decimal Receivable, decimal Payable)>();
        foreach (var s in sums)
        {
            var other = partners[s.PartnerId!.Value];
            var value = Money.Round(s.Net * rates[s.CompanyId]);
            var receivable = accounts[s.AccountId] == AccountKeys.Receivable;
            var pair = receivable ? (s.CompanyId, other) : (other, s.CompanyId);
            var (r, p) = found.GetValueOrDefault(pair);
            found[pair] = receivable ? (r + value, p) : (r, p - value);
        }
        return [.. found.Where(f => f.Value != (0, 0)).Select(f => new Pair(f.Key.Item1, f.Key.Item2, names.GetValueOrDefault(f.Key.Item1, "?"), names.GetValueOrDefault(f.Key.Item2, "?"), f.Value.Receivable, f.Value.Payable)).OrderBy(p => p.SellerName).ThenBy(p => p.BuyerName)];
    }

    /// <summary>Makes draft journals for a period and returns their ids.</summary>
    public async Task<List<Guid>> ProposeAsync(DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        ctx.Require(Permission);
        if (from > to) throw new ValidationException("The end date is before the start date.");
        if (await db.Set<JournalEntry>().AnyAsync(j => j.Book == Book.Consolidation && j.Date == to && j.ReversalOfId == null && j.Status != DocumentStatus.Cancelled, ct)) throw new BusinessRuleException($"There are already consolidation journals for {to:yyyy-MM-dd}.");
        var accounts = await db.Set<Account>().AsNoTracking().ToListAsync(ct);
        Guid Key(string key) => accounts.Find(a => a.SystemKey == key && a.Active)?.Id ?? throw new BusinessRuleException($"No account has the posting key '{key}'. Set it in the chart of accounts.");
        var result = new List<Guid>();
        return await db.InTransactionAsync(async () =>
        {
            // Only what both sides have booked. The rest stays visible in the intercompany report.
            var balances = (await BalancesAsync(to, ct)).Select(b => (b.SellerName, b.BuyerName, Amount: Math.Min(b.Receivable, b.Payable))).Where(b => b.Amount > 0).ToList();
            if (balances.Count > 0)
                result.Add(await DraftAsync(to, "Elimination of intercompany balances", to.AddDays(1),
                    balances.SelectMany(b => new[] { Line(Key(AccountKeys.Payable), b.Amount, $"{b.BuyerName} → {b.SellerName}"), Line(Key(AccountKeys.Receivable), -b.Amount, $"{b.SellerName} ← {b.BuyerName}") }), ct));

            var revenue = await FlowsAsync(from, to, SaleTypes, AccountType.Revenue, accounts, ct);
            var total = -revenue.Values.Sum();
            if (total > 0)
            {
                var lines = revenue.Where(r => r.Value != 0).Select(r => Line(r.Key, -r.Value, "Intercompany sales")).ToList();
                // Services became an expense of the buyer. Goods went into its stock and from there into the cost of sales.
                var left = total;
                foreach (var (account, amount) in await FlowsAsync(from, to, PurchaseTypes, AccountType.Expense, accounts, ct))
                    if (Math.Min(amount, left) is > 0 and var part) { lines.Add(Line(account, -part, "Intercompany purchases")); left -= part; }
                if (left > 0) lines.Add(Line(Key(AccountKeys.Cogs), -left, "Intercompany purchases"));
                result.Add(await DraftAsync(to, "Elimination of intercompany sales", null, lines, ct));
            }
            return result.Count > 0 ? result : throw new BusinessRuleException("There is nothing to eliminate. Set \"Company in the group\" on the partners that are companies of the group.");
        }, ct);
    }

    private static JsonObject Line(Guid account, decimal amount, string text) => new() { ["accountId"] = account, ["description"] = text, ["debit"] = Math.Max(amount, 0), ["credit"] = Math.Max(-amount, 0) };

    private async Task<Guid> DraftAsync(DateOnly date, string text, DateOnly? reverse, IEnumerable<JsonObject> lines, CancellationToken ct) =>
        (Guid)(await documents.CreateAsync("journals", new JsonObject { ["date"] = date.ToString("yyyy-MM-dd"), ["description"] = text, ["book"] = "Consolidation", ["reverseOn"] = reverse?.ToString("yyyy-MM-dd"), ["lines"] = new JsonArray([.. lines]) }, ct: ct))["id"]!;

    /// <summary>Revenue or expense that comes from documents between companies of the group, per account, debit positive.</summary>
    private async Task<Dictionary<Guid, decimal>> FlowsAsync(DateOnly from, DateOnly to, string[] sources, AccountType type, List<Account> accounts, CancellationToken ct)
    {
        Guid[] partners = [.. (await GroupPartnersAsync(ct)).Keys], ids = [.. accounts.Where(a => a.Type == type && a.SystemKey is not (AccountKeys.FxGainLoss or AccountKeys.FxUnrealised or AccountKeys.PriceVariance)).Select(a => a.Id)];
        var rates = await reports.CompanyRatesAsync(ct);
        var sums = await Everywhere<JournalEntry>().Where(j => j.PostedAt != null && j.Date >= from && j.Date <= to && j.SourceType != null && sources.Contains(j.SourceType) && j.Lines.Any(l => l.PartnerId != null && partners.Contains(l.PartnerId.Value)))
            .SelectMany(j => j.Lines.Where(l => ids.Contains(l.AccountId)), (j, l) => new { j.CompanyId, l.AccountId, Net = l.Debit - l.Credit })
            .GroupBy(x => new { x.CompanyId, x.AccountId }).Select(g => new { g.Key.CompanyId, g.Key.AccountId, Net = g.Sum(x => x.Net) }).ToListAsync(ct);
        var home = await ledger.BaseCurrencyAsync(ct);
        return sums.GroupBy(s => s.AccountId).ToDictionary(g => g.Key, g => Money.RoundFor(g.Sum(x => x.Net * rates[x.CompanyId]), home));
    }
}
