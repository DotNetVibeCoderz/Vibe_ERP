using BagusErp.Abstractions;
using BagusErp.Finance.Contracts;
using BagusErp.Hr.Contracts;
using BagusErp.Kernel.Platform;

namespace BagusErp.Localization.Indonesia;

/// <summary>Contribution rates in percent and the wage ceilings they apply to.</summary>
public sealed record BpjsRates(decimal HealthEmployer, decimal HealthEmployee, decimal HealthCeiling, decimal JhtEmployer, decimal JhtEmployee,
    decimal JpEmployer, decimal JpEmployee, decimal JpCeiling, decimal Jkk, decimal Jkm);

/// <summary>Other dated values of PPh 21.</summary>
/// <param name="Self">Yearly non-taxable income (PTKP) of the employee.</param>
/// <param name="Dependant">The same for a spouse and for each dependant.</param>
/// <param name="NoTaxIdSurcharge">How much higher the tax is without NPWP or NIK, in percent of the tax (article 21 paragraph 5a).</param>
public sealed record Pph21Rules(decimal Self, decimal Dependant, decimal NoTaxIdSurcharge);

/// <summary>
/// Monthly payroll under Indonesian rules: BPJS contributions, PPh 21 with average effective rates (TER, PP 58/2023) and the
/// year-end recalculation with article 17 rates. Rates come from effective-dated settings and must be confirmed by a tax consultant.
/// </summary>
public sealed class PayrollCalculator(ITaxTables tables, ParameterService parameters) : IPayrollCalculator
{
    public async Task<PayrollResult> CalculateAsync(PayrollInput i, CancellationToken ct = default)
    {
        Task<decimal> P(string name, decimal fallback) => parameters.GetDecimalAsync("id.bpjs." + name, fallback, i.Date, ct);
        var rates = new BpjsRates(await P("health-employer", 4), await P("health-employee", 1), await P("health-ceiling", 12_000_000), await P("jht-employer", 3.7m), await P("jht-employee", 2),
            await P("jp-employer", 2), await P("jp-employee", 1), await P("jp-ceiling", 10_547_400), await P("jkk", 0.24m), await P("jkm", 0.3m));
        var rules = new Pph21Rules(await parameters.GetDecimalAsync("id.ptkp.self", 54_000_000, i.Date, ct), await parameters.GetDecimalAsync("id.ptkp.dependant", 4_500_000, i.Date, ct), await parameters.GetDecimalAsync("id.pph21.no-tax-id-surcharge", 20, i.Date, ct));
        return Calculate(i, rates, rules, await tables.GetAsync("TER-" + TerCategory(i.TaxStatus), i.Date, ct), await tables.GetAsync("PPH17-OP", i.Date, ct));
    }

    public static string TerCategory(string status) => status switch
    {
        "TK/0" or "TK/1" or "K/0" => "A",
        "TK/2" or "TK/3" or "K/1" or "K/2" => "B",
        "K/3" => "C",
        _ => throw new ValidationException($"Unknown tax status '{status}'.")
    };

    /// <summary>Annual non-taxable income (PTKP).</summary>
    public static decimal Ptkp(string status, Pph21Rules r) => r.Self + (status.StartsWith("K/") ? r.Dependant : 0) + (status[^1] - '0') * r.Dependant;

    public static PayrollResult Calculate(PayrollInput i, BpjsRates r, Pph21Rules rules, IReadOnlyList<TaxBracket> ter, IReadOnlyList<TaxBracket> article17)
    {
        static decimal Pct(decimal amount, decimal rate) => Money.Round(amount * rate / 100, 0);
        var wage = i.BaseSalary + i.Allowance;
        decimal health = Math.Min(wage, r.HealthCeiling), pension = Math.Min(wage, r.JpCeiling);
        decimal healthEmployer = Pct(health, r.HealthEmployer), accident = Pct(wage, r.Jkk), death = Pct(wage, r.Jkm);
        var deductible = Pct(wage, r.JhtEmployee) + Pct(pension, r.JpEmployee);
        var employee = Pct(health, r.HealthEmployee) + deductible;
        var employer = healthEmployer + accident + death + Pct(wage, r.JhtEmployer) + Pct(pension, r.JpEmployer);
        var gross = wage + i.Overtime + i.OtherIncome - i.OtherDeduction;
        // Health, accident and death premiums paid by the employer are taxable income; JHT and JP are not.
        var taxable = gross + healthEmployer + accident + death;
        var factor = i.HasTaxId ? 1 : 1 + rules.NoTaxIdSurcharge / 100;
        var tax = i.IsFinalMonth ? FinalMonthTax(i, taxable, deductible, rules, factor, article17) : Money.Round(taxable * ter.First(b => b.UpTo is null || taxable <= b.UpTo).Rate / 100 * factor, 0);
        return new PayrollResult(gross, taxable, employee, employer, deductible, tax, gross - employee - tax);
    }

    private static decimal FinalMonthTax(PayrollInput i, decimal taxable, decimal deductible, Pph21Rules rules, decimal factor, IReadOnlyList<TaxBracket> brackets)
    {
        var year = i.YearToDateGross + taxable;
        var occupational = Math.Min(year * 0.05m, 500_000m * i.MonthsWorked);
        var net = year - occupational - i.YearToDatePension - deductible;
        var pkp = Math.Max(0, Math.Floor((net - Ptkp(i.TaxStatus, rules)) / 1000) * 1000);
        return Money.Round(Progressive(pkp, brackets) * factor, 0) - i.YearToDateTax;
    }

    public static decimal Progressive(decimal income, IReadOnlyList<TaxBracket> brackets)
    {
        decimal tax = 0, lower = 0;
        foreach (var b in brackets)
        {
            var upper = b.UpTo ?? decimal.MaxValue;
            if (income <= lower) break;
            tax += (Math.Min(income, upper) - lower) * b.Rate / 100;
            lower = upper;
        }
        return tax;
    }
}
