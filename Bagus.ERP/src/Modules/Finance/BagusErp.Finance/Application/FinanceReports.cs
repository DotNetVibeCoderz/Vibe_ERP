using BagusErp.Abstractions;
using BagusErp.Finance.Contracts;
using BagusErp.Finance.Domain;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Platform;
using Microsoft.EntityFrameworkCore;

namespace BagusErp.Finance.Application;

public sealed class FinanceReports(ErpDbContext db, ErpContext ctx) : IFinanceQueries
{
    private sealed record Balance(Guid AccountId, decimal Debit, decimal Credit) { public decimal Net => Debit - Credit; }

    private async Task<Dictionary<Guid, Balance>> BalancesAsync(DateOnly? from, DateOnly to, Book book = Book.Commercial, bool allCompanies = false, CancellationToken ct = default)
    {
        IQueryable<JournalEntry> q = db.Set<JournalEntry>().AsNoTracking();
        if (allCompanies) q = q.IgnoreQueryFilters([ErpDbContext.CompanyFilter]);
        // PostedAt, not Status: a cancelled journal stays in the ledger next to its reversal.
        q = q.Where(j => j.PostedAt != null && j.Date <= to && (j.Book == Book.All || j.Book == book));
        if (from is { } f) q = q.Where(j => j.Date >= f);
        return await q.SelectMany(j => j.Lines).GroupBy(l => l.AccountId).Select(g => new Balance(g.Key, g.Sum(x => x.Debit), g.Sum(x => x.Credit))).ToDictionaryAsync(b => b.AccountId, ct);
    }

    private Task<List<Account>> AccountsAsync(CancellationToken ct) => db.Set<Account>().AsNoTracking().OrderBy(a => a.Code).ToListAsync(ct);

    private static TableColumn[] Cols(params string[] c) => [.. c.Select(x => x.StartsWith('#') ? new TableColumn(x[1..], x[1..], true) : new TableColumn(x, x))];

    public Task<TableModel> TrialBalanceAsync(DateOnly from, DateOnly to, CancellationToken ct) => TrialAsync(from, to, false, ct);
    public Task<TableModel> ConsolidatedAsync(DateOnly from, DateOnly to, CancellationToken ct) => TrialAsync(from, to, true, ct);

    private async Task<TableModel> TrialAsync(DateOnly from, DateOnly to, bool all, CancellationToken ct)
    {
        var open = await BalancesAsync(null, from.AddDays(-1), allCompanies: all, ct: ct);
        var move = await BalancesAsync(from, to, allCompanies: all, ct: ct);
        var rows = new List<object?[]>();
        decimal o = 0, d = 0, c = 0;
        foreach (var a in await AccountsAsync(ct))
        {
            var ob = open.GetValueOrDefault(a.Id)?.Net ?? 0;
            var m = move.GetValueOrDefault(a.Id);
            if (ob == 0 && m is null) continue;
            rows.Add([a.Code, a.Name, ob, m?.Debit ?? 0m, m?.Credit ?? 0m, ob + (m?.Net ?? 0)]);
            o += ob; d += m?.Debit ?? 0; c += m?.Credit ?? 0;
        }
        rows.Add(["", "Total", o, d, c, o + d - c]);
        return new("", Cols("Code", "Account", "#Opening", "#Debit", "#Credit", "#Closing"), rows);
    }

    public async Task<TableModel> ProfitLossAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var b = await BalancesAsync(from, to, ct: ct);
        var rows = new List<object?[]>();
        var net = 0m;
        var accounts = await AccountsAsync(ct);
        foreach (var (type, sign, label) in new[] { (AccountType.Revenue, -1, "Total revenue"), (AccountType.Expense, 1, "Total expense") })
        {
            var total = 0m;
            foreach (var a in accounts.Where(a => a.Type == type && b.ContainsKey(a.Id))) { var v = sign * b[a.Id].Net; rows.Add([a.Code, a.Name, v]); total += v; }
            rows.Add(["", label, total]);
            net -= sign * total;
        }
        rows.Add(["", "Net profit", net]);
        return new("", Cols("Code", "Account", "#Amount"), rows);
    }

    public async Task<TableModel> BalanceSheetAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var b = await BalancesAsync(null, to, ct: ct);
        var accounts = await AccountsAsync(ct);
        var rows = new List<object?[]>();
        decimal Section(AccountType type, int sign, string label, decimal extra = 0)
        {
            var total = extra;
            foreach (var a in accounts.Where(a => a.Type == type && b.TryGetValue(a.Id, out var x) && x.Net != 0)) { var v = sign * b[a.Id].Net; rows.Add([a.Code, a.Name, v]); total += v; }
            if (extra != 0) rows.Add(["", "Accumulated profit", extra]);
            rows.Add(["", label, total]);
            return total;
        }
        // Earnings are derived from revenue and expense, so no closing journal is needed.
        var earnings = -accounts.Where(a => a.Type is AccountType.Revenue or AccountType.Expense).Sum(a => b.GetValueOrDefault(a.Id)?.Net ?? 0);
        Section(AccountType.Asset, 1, "Total assets");
        var liabilities = Section(AccountType.Liability, -1, "Total liabilities");
        var equity = Section(AccountType.Equity, -1, "Total equity", earnings);
        rows.Add(["", "Total liabilities and equity", liabilities + equity]);
        return new("", Cols("Code", "Account", "#Amount"), rows);
    }

    /// <summary>Direct method: each cash movement is classified by the largest other account in its journal.</summary>
    public async Task<TableModel> CashFlowAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var accounts = (await AccountsAsync(ct)).ToDictionary(a => a.Id);
        var cash = accounts.Values.Where(a => a.IsCash).Select(a => a.Id).ToArray();
        var journals = await db.Set<JournalEntry>().AsNoTracking().Where(j => j.PostedAt != null && j.Book != Book.Fiscal && j.Date >= from && j.Date <= to && j.Lines.Any(l => cash.Contains(l.AccountId))).ToListAsync(ct);
        var flows = new Dictionary<(CashFlowClass, string), decimal>();
        foreach (var j in journals)
        {
            var change = j.Lines.Where(l => accounts[l.AccountId].IsCash).Sum(l => l.Debit - l.Credit);
            var other = j.Lines.Where(l => !accounts[l.AccountId].IsCash).MaxBy(l => l.Debit + l.Credit);
            if (change == 0 || other is null) continue;
            var key = (accounts[other.AccountId].CashFlow, accounts[other.AccountId].Name);
            flows[key] = flows.GetValueOrDefault(key) + change;
        }
        var opening = await CashBalanceAsync(from.AddDays(-1), ct);
        var rows = new List<object?[]> { new object?[] { "", "Opening cash", opening } };
        foreach (var c in Enum.GetValues<CashFlowClass>())
        {
            var part = flows.Where(f => f.Key.Item1 == c).OrderByDescending(f => f.Value).ToArray();
            rows.AddRange(part.Select(f => new object?[] { c.ToString(), f.Key.Item2, f.Value }));
            rows.Add([c.ToString(), "Net cash flow", part.Sum(f => f.Value)]);
        }
        rows.Add(["", "Closing cash", opening + flows.Values.Sum()]);
        return new("", Cols("Activity", "Description", "#Amount"), rows);
    }

    public async Task<TableModel> EquityAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var open = await BalancesAsync(null, from.AddDays(-1), ct: ct);
        var move = await BalancesAsync(from, to, ct: ct);
        var accounts = await AccountsAsync(ct);
        var rows = accounts.Where(a => a.Type == AccountType.Equity).Select(a =>
        {
            decimal o = -(open.GetValueOrDefault(a.Id)?.Net ?? 0), m = -(move.GetValueOrDefault(a.Id)?.Net ?? 0);
            return new object?[] { a.Name, o, m, o + m };
        }).ToList();
        decimal Earnings(Dictionary<Guid, Balance> b) => -accounts.Where(a => a.Type is AccountType.Revenue or AccountType.Expense).Sum(a => b.GetValueOrDefault(a.Id)?.Net ?? 0);
        rows.Add(["Accumulated profit", Earnings(open), Earnings(move), Earnings(open) + Earnings(move)]);
        rows.Add(["Total", rows.Sum(r => (decimal)r[1]!), rows.Sum(r => (decimal)r[2]!), rows.Sum(r => (decimal)r[3]!)]);
        return new("", Cols("Account", "#Opening", "#Change", "#Closing"), rows);
    }

    public async Task<TableModel> GeneralLedgerAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var accounts = (await AccountsAsync(ct)).ToDictionary(a => a.Id);
        var lines = await db.Set<JournalEntry>().AsNoTracking().Where(j => j.PostedAt != null && j.Date >= from && j.Date <= to)
            .SelectMany(j => j.Lines, (j, l) => new { l.AccountId, j.Date, j.DocNo, j.SourceNo, j.Description, l.Debit, l.Credit }).Take(50_000).ToListAsync(ct);
        var rows = lines.OrderBy(l => accounts[l.AccountId].Code).ThenBy(l => l.Date).ThenBy(l => l.DocNo)
            .Select(l => new object?[] { accounts[l.AccountId].Code + " " + accounts[l.AccountId].Name, l.Date, l.DocNo, l.SourceNo, l.Description, l.Debit, l.Credit }).ToList();
        return new("", Cols("Account", "Date", "Number", "Source", "Description", "#Debit", "#Credit"), rows);
    }

    /// <summary>Commercial against fiscal book, the starting point of the corporate income tax return.</summary>
    public async Task<TableModel> FiscalReconciliationAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var commercial = await BalancesAsync(from, to, Book.Commercial, ct: ct);
        var fiscal = await BalancesAsync(from, to, Book.Fiscal, ct: ct);
        var rows = new List<object?[]>();
        decimal tc = 0, tf = 0;
        foreach (var a in (await AccountsAsync(ct)).Where(a => a.Type is AccountType.Revenue or AccountType.Expense))
        {
            decimal c = -(commercial.GetValueOrDefault(a.Id)?.Net ?? 0), f = -(fiscal.GetValueOrDefault(a.Id)?.Net ?? 0);
            if (c == 0 && f == 0) continue;
            rows.Add([a.Code, a.Name, c, f - c, f]);
            tc += c; tf += f;
        }
        rows.Add(["", "Net profit", tc, tf - tc, tf]);
        return new("", Cols("Code", "Account", "#Commercial", "#Correction", "#Fiscal"), rows);
    }

    public async Task<TableModel> BudgetAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var year = to.Year;
        var b = await BalancesAsync(new DateOnly(year, 1, 1), to, ct: ct);
        var accounts = (await AccountsAsync(ct)).ToDictionary(a => a.Id);
        var rows = (await db.Set<Budget>().AsNoTracking().Where(x => x.Year == year && x.Active).ToListAsync(ct)).OrderBy(x => accounts[x.AccountId].Code).Select(x =>
        {
            var a = accounts[x.AccountId];
            var actual = (a.Type == AccountType.Revenue ? -1 : 1) * (b.GetValueOrDefault(a.Id)?.Net ?? 0);
            return new object?[] { a.Code, a.Name, x.Amount, actual, x.Amount - actual, x.Amount == 0 ? 0 : Money.Round(actual / x.Amount * 100, 1) };
        }).ToList();
        return new("", Cols("Code", "Account", "#Budget", "#Actual", "#Remaining", "#Used %"), rows);
    }

    public async Task<IReadOnlyList<AgingRow>> AgingAsync(OpenItemKind kind, DateOnly asOf, CancellationToken ct = default)
    {
        var items = await db.Set<OpenItem>().AsNoTracking().Where(i => i.Kind == kind && i.Active && i.Date <= asOf).ToListAsync(ct);
        var ids = items.Select(i => i.PartnerId).Distinct().ToArray();
        var names = await db.Set<Partner>().AsNoTracking().Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Name, ct);
        return [.. items.GroupBy(i => i.PartnerId).Select(g =>
        {
            decimal Sum(int min, int max) => g.Where(i => asOf.DayNumber - i.DueDate.DayNumber is var d && d >= min && d <= max).Sum(i => Money.Round((i.Amount - i.Paid) * i.ExchangeRate));
            return new AgingRow(g.Key, names.GetValueOrDefault(g.Key, "?"), Sum(int.MinValue, 0), Sum(1, 30), Sum(31, 60), Sum(61, 90), Sum(91, int.MaxValue));
        }).OrderByDescending(r => r.Total)];
    }

    public async Task<TableModel> AgingTableAsync(OpenItemKind kind, DateOnly to, CancellationToken ct)
    {
        var rows = (await AgingAsync(kind, to, ct)).Select(r => new object?[] { r.Partner, r.Current, r.D30, r.D60, r.D90, r.Over90, r.Total }).ToList();
        return new("", Cols("Partner", "#Not due", "#1-30 days", "#31-60 days", "#61-90 days", "#Over 90 days", "#Total"), rows);
    }

    public async Task<(decimal Revenue, decimal Expense)> ProfitAsync(DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        var b = await BalancesAsync(from, to, ct: ct);
        var accounts = await AccountsAsync(ct);
        return (-accounts.Where(a => a.Type == AccountType.Revenue).Sum(a => b.GetValueOrDefault(a.Id)?.Net ?? 0), accounts.Where(a => a.Type == AccountType.Expense).Sum(a => b.GetValueOrDefault(a.Id)?.Net ?? 0));
    }

    public async Task<decimal> CashBalanceAsync(DateOnly asOf, CancellationToken ct = default)
    {
        var b = await BalancesAsync(null, asOf, ct: ct);
        return (await AccountsAsync(ct)).Where(a => a.IsCash).Sum(a => b.GetValueOrDefault(a.Id)?.Net ?? 0);
    }

    public async Task<DashboardModel> DashboardAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        ctx.Require("finance.reports.read");
        var (revenue, expense) = await ProfitAsync(from, to, ct);
        var ar = await AgingAsync(OpenItemKind.Receivable, to, ct);
        var ap = await AgingAsync(OpenItemKind.Payable, to, ct);
        var accounts = (await AccountsAsync(ct)).ToDictionary(a => a.Id);
        var months = await MonthlyAsync(from, to, accounts, ct);
        var expenses = (await BalancesAsync(from, to, ct: ct)).Where(b => accounts[b.Key].Type == AccountType.Expense && b.Value.Net > 0).OrderByDescending(b => b.Value.Net).Take(7).ToArray();
        string[] buckets = ["Not due", "1-30 days", "31-60 days", "61-90 days", "Over 90 days"];
        static decimal[] Split(IReadOnlyList<AgingRow> r) => [r.Sum(x => x.Current), r.Sum(x => x.D30), r.Sum(x => x.D60), r.Sum(x => x.D90), r.Sum(x => x.Over90)];
        return new DashboardModel("Finance", from, to,
            [new("Revenue", revenue, Href: "/reports/profit-loss"), new("Net profit", revenue - expense, Href: "/reports/profit-loss"), new("Cash and bank", await CashBalanceAsync(to, ct), Href: "/reports/cash-flow"), new("Receivables", ar.Sum(r => r.Total), Href: "/reports/ar-aging"), new("Payables", ap.Sum(r => r.Total), Href: "/reports/ap-aging")],
            [new("Revenue and expense per month", ChartKind.Column, [.. months.Select(m => m.Label)], [new("Revenue", [.. months.Select(m => m.Revenue)]), new("Expense", [.. months.Select(m => m.Expense)])], "/reports/profit-loss"),
             new("Open items by age", ChartKind.Column, buckets, [new("Receivables", Split(ar)), new("Payables", Split(ap))], "/reports/ar-aging"),
             new("Largest expenses", ChartKind.Bar, [.. expenses.Select(e => accounts[e.Key].Name)], [new("Amount", [.. expenses.Select(e => e.Value.Net)])], "/reports/profit-loss")],
            [new("Largest receivables", Cols("Partner", "#Not due", "#Overdue", "#Total"), [.. ar.Take(8).Select(r => new object?[] { r.Partner, r.Current, r.Total - r.Current, r.Total })])]);
    }

    private async Task<List<(string Label, decimal Revenue, decimal Expense)>> MonthlyAsync(DateOnly from, DateOnly to, Dictionary<Guid, Account> accounts, CancellationToken ct)
    {
        var data = await db.Set<JournalEntry>().AsNoTracking().Where(j => j.PostedAt != null && j.Book != Book.Fiscal && j.Date >= from && j.Date <= to)
            .SelectMany(j => j.Lines, (j, l) => new { j.Date.Year, j.Date.Month, l.AccountId, l.Debit, l.Credit })
            .GroupBy(x => new { x.Year, x.Month, x.AccountId }).Select(g => new { g.Key.Year, g.Key.Month, g.Key.AccountId, Net = g.Sum(x => x.Debit) - g.Sum(x => x.Credit) }).ToListAsync(ct);
        var result = new List<(string, decimal, decimal)>();
        for (var m = new DateOnly(from.Year, from.Month, 1); m <= to; m = m.AddMonths(1))
        {
            var part = data.Where(x => x.Year == m.Year && x.Month == m.Month).ToArray();
            result.Add((m.ToString("MMM yy"), -part.Where(x => accounts[x.AccountId].Type == AccountType.Revenue).Sum(x => x.Net), part.Where(x => accounts[x.AccountId].Type == AccountType.Expense).Sum(x => x.Net)));
        }
        return result;
    }
}
