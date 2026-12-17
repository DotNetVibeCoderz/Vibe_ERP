using BagusErp.Abstractions;
using BagusErp.Finance.Contracts;
using BagusErp.Finance.Domain;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Platform;
using Microsoft.EntityFrameworkCore;

namespace BagusErp.Finance.Application;

public sealed class FinanceReports(ErpDbContext db, ErpContext ctx) : IFinanceQueries, IWithholdingQueries
{
    public async Task<IReadOnlyList<WithholdingInfo>> SlipsAsync(DateOnly from, DateOnly to, bool issued, CancellationToken ct = default)
    {
        ctx.Require("finance.withholding-slips.read");
        return [.. (await db.Set<WithholdingSlip>().AsNoTracking().Where(s => s.Active && s.Issued == issued && s.Date >= from && s.Date <= to).OrderBy(s => s.Code).ToListAsync(ct))
            .Select(s => new WithholdingInfo(s.Code, s.Issued, s.Date, s.PartnerId, s.TaxCode, s.ObjectCode, s.Base, s.Rate, s.Tax, s.PaymentNo, s.OfficialNo))];
    }

    public async Task<TableModel> WithholdingAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var slips = await db.Set<WithholdingSlip>().AsNoTracking().Where(s => s.Active && s.Date >= from && s.Date <= to).OrderBy(s => s.Issued ? 0 : 1).ThenBy(s => s.TaxCode).ThenBy(s => s.Code).ToListAsync(ct);
        var rows = slips.Select(s => new object?[] { s.Issued ? "Issued" : "Received", s.TaxCode, s.Code, s.OfficialNo, s.Date, s.Name, s.PaymentNo, s.Base, s.Rate, s.Tax }).ToList();
        rows.Add(["", "", "", "", null, "Total issued", "", slips.Where(s => s.Issued).Sum(s => s.Base), null, slips.Where(s => s.Issued).Sum(s => s.Tax)]);
        rows.Add(["", "", "", "", null, "Total received", "", slips.Where(s => !s.Issued).Sum(s => s.Base), null, slips.Where(s => !s.Issued).Sum(s => s.Tax)]);
        return new("", Cols("Kind", "Tax code", "Number", "Official number", "Date", "Partner", "Payment", "#Base", "#Rate %", "#Tax"), rows);
    }

    private sealed record Balance(Guid AccountId, decimal Debit, decimal Credit) { public decimal Net => Debit - Credit; }

    /// <summary>Value of one unit of each company's currency in the currency of the current company, at the latest rates.</summary>
    internal async Task<Dictionary<Guid, decimal>> CompanyRatesAsync(CancellationToken ct)
    {
        var companies = await db.Set<Company>().AsNoTracking().Select(c => new { c.Id, c.Currency }).ToListAsync(ct);
        var home = companies.First(c => c.Id == ctx.CompanyId).Currency;
        var rates = await db.Set<Currency>().AsNoTracking().ToDictionaryAsync(c => c.Code, c => c.Rate, ct);
        decimal Rate(string code) => rates.GetValueOrDefault(code) is > 0 and var r ? r : throw new BusinessRuleException($"Enter a rate for {code}.");
        return companies.ToDictionary(c => c.Id, c => c.Currency == home ? 1m : Rate(c.Currency) / Rate(home));
    }

    /// <param name="group">All companies together, in the currency of the current one and with consolidation journals when <paramref name="book"/> is that book.</param>
    private async Task<Dictionary<Guid, Balance>> BalancesAsync(DateOnly? from, DateOnly to, Book book = Book.Commercial, bool group = false, CancellationToken ct = default)
    {
        IQueryable<JournalEntry> q = db.Set<JournalEntry>().AsNoTracking();
        if (group) q = q.IgnoreQueryFilters([ErpDbContext.CompanyFilter]);
        // PostedAt, not Status: a cancelled journal stays in the ledger next to its reversal.
        q = q.Where(j => j.PostedAt != null && j.Date <= to && (book == Book.Consolidation ? j.Book == Book.Consolidation : j.Book == Book.All || j.Book == book));
        if (from is { } f) q = q.Where(j => j.Date >= f);
        if (!group) return await q.SelectMany(j => j.Lines).GroupBy(l => l.AccountId).Select(g => new Balance(g.Key, g.Sum(x => x.Debit), g.Sum(x => x.Credit))).ToDictionaryAsync(b => b.AccountId, ct);
        var rates = await CompanyRatesAsync(ct);
        // One rate for everything keeps debit and credit equal. Average rates for the year and a translation reserve are not calculated.
        return (await q.SelectMany(j => j.Lines, (j, l) => new { j.CompanyId, l.AccountId, l.Debit, l.Credit }).GroupBy(x => new { x.CompanyId, x.AccountId })
                .Select(g => new { g.Key.CompanyId, g.Key.AccountId, Debit = g.Sum(x => x.Debit), Credit = g.Sum(x => x.Credit) }).ToListAsync(ct))
            .GroupBy(x => x.AccountId).ToDictionary(g => g.Key, g => new Balance(g.Key, g.Sum(x => x.Debit * rates[x.CompanyId]), g.Sum(x => x.Credit * rates[x.CompanyId])));
    }

    private Task<List<Account>> AccountsAsync(CancellationToken ct) => db.Set<Account>().AsNoTracking().OrderBy(a => a.Code).ToListAsync(ct);

    private static TableColumn[] Cols(params string[] c) => [.. c.Select(x => x.StartsWith('#') ? new TableColumn(x[1..], x[1..], true) : new TableColumn(x, x))];

    public async Task<TableModel> TrialBalanceAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var open = await BalancesAsync(null, from.AddDays(-1), ct: ct);
        var move = await BalancesAsync(from, to, ct: ct);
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

    /// <summary>Balances on the last day: the sum of the companies, what is eliminated, and what remains.</summary>
    public async Task<TableModel> ConsolidatedAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var sum = await BalancesAsync(null, to, group: true, ct: ct);
        var gone = await BalancesAsync(null, to, Book.Consolidation, true, ct);
        var rows = new List<object?[]>();
        decimal s = 0, g = 0;
        foreach (var a in await AccountsAsync(ct))
        {
            decimal x = Money.Round(sum.GetValueOrDefault(a.Id)?.Net ?? 0), y = Money.Round(gone.GetValueOrDefault(a.Id)?.Net ?? 0);
            if (x == 0 && y == 0) continue;
            rows.Add([a.Code, a.Name, x, y, x + y]);
            s += x; g += y;
        }
        rows.Add(["", "Total", s, g, s + g]);
        return new("", Cols("Code", "Account", "#All companies", "#Eliminations", "#Consolidated"), rows);
    }

    public async Task<TableModel> ConsolidatedProfitLossAsync(DateOnly from, DateOnly to, CancellationToken ct) =>
        Side((await ProfitLossAsync(await BalancesAsync(from, to, group: true, ct: ct), ct)).Rows, (await ProfitLossAsync(await BalancesAsync(from, to, Book.Consolidation, true, ct), ct)).Rows);

    public async Task<TableModel> ConsolidatedBalanceSheetAsync(DateOnly from, DateOnly to, CancellationToken ct) =>
        Side((await BalanceSheetAsync(await BalancesAsync(null, to, group: true, ct: ct), ct)).Rows, (await BalanceSheetAsync(await BalancesAsync(null, to, Book.Consolidation, true, ct), ct)).Rows);

    /// <summary>Puts two statements with the same shape next to each other. A row that only one of them has keeps its place before the next total.</summary>
    private static TableModel Side(IReadOnlyList<object?[]> sum, IReadOnlyList<object?[]> gone)
    {
        static List<(List<object?[]> Lines, object?[] Total)> Sections(IReadOnlyList<object?[]> rows)
        {
            var result = new List<(List<object?[]>, object?[])>();
            var lines = new List<object?[]>();
            foreach (var r in rows) if ((string)r[0]! == "" && (string)r[1]! != "Accumulated profit") { result.Add((lines, r)); lines = []; } else lines.Add(r);
            return result;
        }
        var all = new List<object?[]>();
        foreach (var (a, b) in Sections(sum).Zip(Sections(gone)))
        {
            foreach (var key in a.Lines.Concat(b.Lines).Select(r => (Code: (string)r[0]!, Name: (string)r[1]!)).Distinct().OrderBy(k => k.Code == "").ThenBy(k => k.Code, StringComparer.Ordinal))
            {
                decimal Of(List<object?[]> rows) => Money.Round(rows.Where(r => (string)r[0]! == key.Code && (string)r[1]! == key.Name).Sum(r => (decimal)r[2]!));
                all.Add([key.Code, key.Name, Of(a.Lines), Of(b.Lines), Of(a.Lines) + Of(b.Lines)]);
            }
            decimal x = Money.Round((decimal)a.Total[2]!), y = Money.Round((decimal)b.Total[2]!);
            all.Add(["", a.Total[1], x, y, x + y]);
        }
        return new("", Cols("Code", "Account", "#All companies", "#Eliminations", "#Consolidated"), all);
    }

    public async Task<TableModel> ProfitLossAsync(DateOnly from, DateOnly to, CancellationToken ct) => await ProfitLossAsync(await BalancesAsync(from, to, ct: ct), ct);

    private async Task<TableModel> ProfitLossAsync(Dictionary<Guid, Balance> b, CancellationToken ct)
    {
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

    public async Task<TableModel> BalanceSheetAsync(DateOnly from, DateOnly to, CancellationToken ct) => await BalanceSheetAsync(await BalancesAsync(null, to, ct: ct), ct);

    private async Task<TableModel> BalanceSheetAsync(Dictionary<Guid, Balance> b, CancellationToken ct)
    {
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
        var journals = await db.Set<JournalEntry>().AsNoTracking().Where(j => j.PostedAt != null && (j.Book == Book.All || j.Book == Book.Commercial) && j.Date >= from && j.Date <= to && j.Lines.Any(l => cash.Contains(l.AccountId))).ToListAsync(ct);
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

    /// <summary>Revenue and expense per account and cost center, in the commercial book.</summary>
    private async Task<List<(Guid Account, Guid? Center, decimal Net)>> ByCenterAsync(DateOnly from, DateOnly to, CancellationToken ct) =>
        [.. (await db.Set<JournalEntry>().AsNoTracking().Where(j => j.PostedAt != null && j.Date >= from && j.Date <= to && (j.Book == Book.All || j.Book == Book.Commercial))
            .SelectMany(j => j.Lines).GroupBy(l => new { l.AccountId, l.CostCenterId }).Select(g => new { g.Key.AccountId, g.Key.CostCenterId, Net = g.Sum(x => x.Debit - x.Credit) }).ToListAsync(ct))
            .Select(x => (x.AccountId, x.CostCenterId, x.Net))];

    public async Task<TableModel> ProfitLossByCostCenterAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var accounts = (await AccountsAsync(ct)).Where(a => a.Type is AccountType.Revenue or AccountType.Expense).ToDictionary(a => a.Id);
        var data = (await ByCenterAsync(from, to, ct)).Where(x => accounts.ContainsKey(x.Account) && x.Net != 0).ToList();
        var centers = await db.Set<CostCenter>().AsNoTracking().OrderBy(c => c.Code).ToListAsync(ct);
        var shown = centers.Where(c => data.Any(x => x.Center == c.Id)).Select(c => (Id: (Guid?)c.Id, c.Name)).ToList();
        if (data.Any(x => x.Center is null)) shown.Add((null, "No cost center"));
        decimal Value(Account a, Guid? center) => (a.Type == AccountType.Revenue ? -1 : 1) * data.Where(x => x.Account == a.Id && x.Center == center).Sum(x => x.Net);
        var rows = new List<object?[]>();
        foreach (var (type, label) in new[] { (AccountType.Revenue, "Total revenue"), (AccountType.Expense, "Total expense") })
        {
            var mine = accounts.Values.Where(a => a.Type == type && data.Any(x => x.Account == a.Id)).OrderBy(a => a.Code).ToList();
            foreach (var a in mine) rows.Add([a.Code, a.Name, .. shown.Select(c => (object?)Value(a, c.Id)), shown.Sum(c => Value(a, c.Id))]);
            rows.Add(["", label, .. shown.Select(c => (object?)mine.Sum(a => Value(a, c.Id))), mine.Sum(a => shown.Sum(c => Value(a, c.Id)))]);
        }
        decimal Profit(Guid? c) => accounts.Values.Sum(a => (a.Type == AccountType.Revenue ? 1 : -1) * Value(a, c));
        rows.Add(["", "Net profit", .. shown.Select(c => (object?)Profit(c.Id)), shown.Sum(c => Profit(c.Id))]);
        return new("", [.. Cols("Code", "Account"), .. shown.Select(c => new TableColumn(c.Name, c.Name, true)), new TableColumn("Total", "Total", true)], rows);
    }

    /// <summary>Outgoing payments with the bank details of each partner, to export and upload to the bank.</summary>
    public async Task<TableModel> TransfersAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var pays = await db.Set<Payment>().AsNoTracking().Where(p => p.Status == DocumentStatus.Posted && p.Direction == PaymentDirection.Pay && p.Date >= from && p.Date <= to).OrderBy(p => p.Date).ThenBy(p => p.DocNo).ToListAsync(ct);
        var ids = pays.Select(p => p.PartnerId).Distinct().ToArray();
        var partners = await db.Set<Partner>().AsNoTracking().Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);
        var accounts = await db.Set<Account>().AsNoTracking().ToDictionaryAsync(a => a.Id, a => a.Name, ct);
        return new("", Cols("Number", "Date", "From account", "Partner", "Bank", "Bank account number", "Account holder", "Currency", "#Amount", "Reference"),
            [.. pays.Select(p => { var x = partners[p.PartnerId]; return new object?[] { p.DocNo, p.Date, accounts.GetValueOrDefault(p.AccountId), x.Name, x.BankName, x.BankAccountNo, x.BankAccountName ?? x.Name, p.Currency, p.Amount, p.Reference ?? p.DocNo }; })]);
    }

    public async Task<TableModel> BudgetAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var year = to.Year;
        var data = await ByCenterAsync(new DateOnly(year, 1, 1), to, ct);
        var accounts = (await AccountsAsync(ct)).ToDictionary(a => a.Id);
        var centers = await db.Set<CostCenter>().AsNoTracking().ToDictionaryAsync(c => c.Id, c => c.Name, ct);
        var rows = (await db.Set<Budget>().AsNoTracking().Where(x => x.Year == year && x.Active).ToListAsync(ct)).OrderBy(x => accounts[x.AccountId].Code).ThenBy(x => x.CostCenterId is null).Select(x =>
        {
            var a = accounts[x.AccountId];
            // A budget for the whole company is measured against everything; one for a cost center against that cost center only.
            var actual = (a.Type == AccountType.Revenue ? -1 : 1) * data.Where(d => d.Account == a.Id && (x.CostCenterId is null || d.Center == x.CostCenterId)).Sum(d => d.Net);
            return new object?[] { a.Code, a.Name, x.CostCenterId is { } c ? centers.GetValueOrDefault(c) : null, x.Amount, actual, x.Amount - actual, x.Amount == 0 ? 0 : Money.Round(actual / x.Amount * 100, 1) };
        }).ToList();
        return new("", Cols("Code", "Account", "Cost center", "#Budget", "#Actual", "#Remaining", "#Used %"), rows);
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

    public async Task<IReadOnlyList<(Guid Id, string Name)>> CashAccountsAsync(CancellationToken ct = default) =>
        [.. (await db.Set<Account>().AsNoTracking().Where(x => x.IsCash && x.Active).OrderBy(x => x.Code).Select(x => new { x.Id, x.Name }).ToListAsync(ct)).Select(x => (x.Id, x.Name))];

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
        var data = await db.Set<JournalEntry>().AsNoTracking().Where(j => j.PostedAt != null && (j.Book == Book.All || j.Book == Book.Commercial) && j.Date >= from && j.Date <= to)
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
