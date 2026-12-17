using BagusErp.Abstractions;
using BagusErp.Ai;
using BagusErp.Finance.Application;
using BagusErp.Finance.Domain;
using BagusErp.Hr;
using BagusErp.Hr.Contracts;
using BagusErp.Kernel.Messaging;
using BagusErp.Kernel.Metadata;
using BagusErp.Localization.Indonesia;
using BagusErp.Manufacturing.Application;

namespace BagusErp.Tests;

public class ExpressionTests
{
    private static readonly Dictionary<string, object?> Vars = new(StringComparer.OrdinalIgnoreCase) { ["qty"] = 5m, ["price"] = 200m, ["city"] = "Jakarta Timur", ["empty_"] = null };

    [Theory]
    [InlineData("1 + 2 * 3", 7)]
    [InlineData("(1 + 2) * 3", 9)]
    [InlineData("-qty + 10", 5)]
    [InlineData("if(qty > 3, price * 2, 0)", 400)]
    [InlineData("round(10 / 3, 2)", 3.33)]
    [InlineData("max(qty, price, 7)", 200)]
    public void Numbers(string expression, double expected) => Assert.Equal((decimal)expected, Expressions.ToNumber(Expressions.Evaluate(expression, Vars)));

    [Theory]
    [InlineData("qty * price >= 1000 and contains(city, 'jakarta')", true)]
    [InlineData("not (qty = 5)", false)]
    [InlineData("city = 'x' or qty != 4", true)]
    [InlineData("empty(empty_)", true)]
    public void Conditions(string expression, bool expected) => Assert.Equal(expected, Expressions.EvaluateBool(expression, Vars));

    [Theory]
    [InlineData("unknown + 1")]
    [InlineData("1 / 0")]
    [InlineData("1 +")]
    [InlineData("System.IO.File.Delete('x')")]
    [InlineData("'open")]
    public void Rejects(string expression) => Assert.Throws<ValidationException>(() => Expressions.Evaluate(expression, Vars));

    [Fact]
    public void Deep_nesting_is_rejected_instead_of_overflowing() => Assert.Throws<ValidationException>(() => Expressions.Evaluate(new string('(', 900) + "1" + new string(')', 900), Vars));
}

public class PermissionTests
{
    [Theory]
    [InlineData("*", "sales.orders.read", true)]
    [InlineData("sales.*", "sales.orders.approve", true)]
    [InlineData("*.*.read", "finance.journals.read", true)]
    [InlineData("*.*.read", "finance.journals.post", false)]
    [InlineData("sales.orders.read", "sales.orders.read", true)]
    [InlineData("sales.orders", "sales.orders.read", false)]
    [InlineData("sales.orders.read", "sales.orders", false)]
    public void Wildcards(string pattern, string permission, bool expected) => Assert.Equal(expected, ErpContext.Matches(pattern, permission));
}

public class TaxTests
{
    private static readonly TaxRule Ppn = new() { Code = "PPN", Lines = [new() { EffectiveFrom = new(2022, 4, 1), Rate = 11 }, new() { EffectiveFrom = new(2025, 1, 1), Rate = 12, BaseNumerator = 11, BaseDenominator = 12 }] };

    [Theory]
    [InlineData("2024-12-31", 1_000_000, 1_000_000, 110_000)]
    [InlineData("2025-01-01", 1_000_000, 916_667, 110_000)]
    [InlineData("2026-06-01", 12_345_678, 11_316_872, 1_358_025)]
    public void Ppn_follows_the_rule_of_its_date(string date, decimal amount, decimal taxBase, decimal tax) =>
        Assert.Equal(new TaxResult(taxBase, tax), TaxService.Calculate(Ppn, amount, DateOnly.Parse(date), "IDR"));

    [Fact]
    public void A_date_before_the_first_rule_is_an_error() => Assert.Throws<BusinessRuleException>(() => TaxService.Calculate(Ppn, 1, new(2020, 1, 1), "IDR"));
}

public class PayrollTests
{
    private static readonly BpjsRates Rates = new(4, 1, 12_000_000, 3.7m, 2, 2, 1, 10_547_400, 0.24m, 0.3m);

    private static readonly Pph21Rules Rules = new(54_000_000, 4_500_000, 20);
    private static PayrollResult Run(decimal salary, string status, bool final = false, int months = 12, decimal gross = 0, decimal tax = 0, decimal pension = 0) =>
        PayrollCalculator.Calculate(new(salary, 0, 0, 0, status, new(2026, final ? 12 : 1, 1), final, months, gross, tax, pension), Rates, Rules, IndonesiaSeeder.Tables["TER-" + PayrollCalculator.TerCategory(status)], IndonesiaSeeder.Tables["PPH17-OP"]);

    [Fact]
    public void Ter_month()
    {
        var r = Run(10_000_000, "TK/0");
        Assert.Equal(10_454_000, r.TaxableGross);          // 10,000,000 + 4% + 0.24% + 0.3%
        Assert.Equal(261_350, r.IncomeTax);                // TER A, 10.35m - 10.7m: 2.5%
        Assert.Equal(400_000, r.EmployeeBpjs);             // 1% + 2% + 1%
        Assert.Equal(10_000_000 - 400_000 - 261_350, r.NetPay);
    }

    [Fact]
    public void Health_and_pension_contributions_stop_at_their_ceiling()
    {
        var r = Run(50_000_000, "K/1");
        Assert.Equal(120_000 + 1_000_000 + 105_474, r.EmployeeBpjs);
    }

    [Theory]
    [InlineData(60_000_000, 3_000_000)]
    [InlineData(250_000_000, 31_500_000)]
    [InlineData(500_000_000, 94_000_000)]
    [InlineData(5_000_000_000, 1_444_000_000)]
    [InlineData(6_000_000_000, 1_794_000_000)]
    public void Article_17(decimal income, decimal tax) => Assert.Equal(tax, PayrollCalculator.Progressive(income, IndonesiaSeeder.Tables["PPH17-OP"]));

    [Fact]
    public void Twelve_months_add_up_to_the_annual_tax()
    {
        decimal gross = 0, tax = 0, pension = 0;
        for (var m = 1; m <= 11; m++) { var r = Run(10_000_000, "TK/0"); gross += r.TaxableGross; tax += r.IncomeTax; pension += r.DeductiblePension; }
        var last = Run(10_000_000, "TK/0", true, 12, gross, tax, pension);
        // 125,448,000 - 6,000,000 - 3,600,000 - 54,000,000 = 61,848,000 → 3,000,000 + 15% × 1,848,000
        Assert.Equal(3_277_200, tax + last.IncomeTax);
    }

    [Fact]
    public void Ter_tables_rise_without_gaps()
    {
        foreach (var (_, rows) in IndonesiaSeeder.Tables)
        {
            Assert.Null(rows[^1].UpTo);
            for (var i = 1; i < rows.Count; i++) { Assert.True(rows[i].Rate > rows[i - 1].Rate); if (rows[i].UpTo is { } u) Assert.True(u > rows[i - 1].UpTo); }
        }
        Assert.Equal((44, 40, 41), (IndonesiaSeeder.Tables["TER-A"].Count, IndonesiaSeeder.Tables["TER-B"].Count, IndonesiaSeeder.Tables["TER-C"].Count));
    }

    [Fact]
    public void Overtime() => Assert.Equal(Money.Round(1_730_000m / 173 * 5.5m), Money.Round(WorkCalendar.OvertimePay(1_730_000, 3)));
}

public class MrpTests
{
    private static readonly Guid Table = Guid.NewGuid(), Leg = Guid.NewGuid(), Wood = Guid.NewGuid();
    private static Mrp.Recipe Recipe(Guid item, decimal output, params (Guid, decimal)[] materials) => new(Guid.NewGuid(), item, output, materials);
    private static Dictionary<Guid, decimal> D(params (Guid Id, decimal Qty)[] x) => x.ToDictionary(y => y.Id, y => y.Qty);

    [Fact]
    public void Explodes_all_levels_net_of_stock_and_incoming()
    {
        // Wood is used both by the table directly and by its legs.
        Mrp.Recipe[] recipes = [Recipe(Table, 1, (Leg, 4), (Wood, 2)), Recipe(Leg, 10, (Wood, 1))];
        var plan = Mrp.Plan(recipes, D((Table, 10)), D((Table, 2), (Leg, 5), (Wood, 3)), D((Leg, 7)), new Dictionary<Guid, (decimal, decimal)>()).ToDictionary(p => p.ItemId);
        Assert.Equal(8, plan[Table].Quantity);
        Assert.Equal(20, plan[Leg].Quantity);           // 32 - 5 - 7
        Assert.Equal(15, plan[Wood].Quantity);          // 16 + 2 - 3
        Assert.Null(plan[Wood].BomId);
    }

    [Fact]
    public void Reorder_policy_sets_the_minimum_lot()
    {
        var p = Assert.Single(Mrp.Plan([], D(), D((Wood, 4)), D(), new Dictionary<Guid, (decimal, decimal)> { [Wood] = (10, 50) }));
        Assert.Equal((6m, 50m), (p.Shortage, p.Quantity));
    }

    [Fact]
    public void Loops_are_rejected() => Assert.Throws<BusinessRuleException>(() => Mrp.Levels([Recipe(Table, 1, (Leg, 1)), Recipe(Leg, 1, (Table, 1))]));
}

public class InsightTests
{
    [Fact]
    public void Picks_the_trend_for_a_rising_series() => Assert.Equal(("trend", 130m), Insights.ForecastSeries([10, 20, 30, 40, 50, 60, 70, 80, 90, 100, 110, 120], 1) is var f ? (f.Method, f.Values[0]) : default);

    [Fact]
    public void Finds_only_the_outlier() => Assert.Equal(8, Assert.Single(Insights.Outliers([100, 110, 95, 105, 98, 102, 107, 99, 5000])).Index);

    [Theory]
    [InlineData("Hubungi budi@contoh.co.id atau 081234567890", "Hubungi [email] atau [phone]")]
    [InlineData("NIK 3174012345678901, NPWP 01.234.567.8-901.000", "NIK [id], NPWP [id]")]
    [InlineData("Total 12500000 rupiah", "Total 12500000 rupiah")]
    public void Masks_personal_data(string text, string expected) => Assert.Equal(expected, Masking.Apply(text));
}

public class MiscTests
{
    [Fact]
    public void Ids_always_increase()
    {
        var ids = Enumerable.Range(0, 20_000).Select(_ => SequentialId.Next()).ToArray();
        Assert.Equal(ids.Order(), ids);
        Assert.All(ids.Take(10), id => Assert.Equal(7, id.Version));
        Assert.Equal(ids.Length, ids.Distinct().Count());
        var parallel = new System.Collections.Concurrent.ConcurrentBag<Guid>();
        Parallel.For(0, 20_000, _ => parallel.Add(SequentialId.Next()));
        Assert.Equal(20_000, parallel.Distinct().Count());
    }

    [Fact]
    public void Webhook_signature_is_stable() => Assert.Equal(64, OutboxDispatcher.Sign("secret", "1", "{}").Length);

    [Theory]
    [InlineData("*", "a.b", true)]
    [InlineData("sales-invoices.*", "sales-invoices.posted", true)]
    [InlineData("sales-invoices.posted", "sales-invoices.cancelled", false)]
    public void Event_patterns(string pattern, string type, bool expected) => Assert.Equal(expected, OutboxDispatcher.Matches(pattern, type));

    [Fact]
    public void Depreciation_adds_up_to_the_basis()
    {
        var a = new FixedAsset { Cost = 100_000_000, Salvage = 1, LifeMonths = 37 };
        Assert.Equal(99_999_999, Enumerable.Range(1, 37).Sum(n => DepreciationService.AmountFor(a, n, "IDR")));
    }

    [Fact]
    public void Error_messages_keep_their_template()
    {
        var e = new BusinessRuleException($"{"SO-1"} has {3} lines");
        Assert.Equal(("{0} has {1} lines", "SO-1 has 3 lines"), (e.Format, e.Message));
    }
}
