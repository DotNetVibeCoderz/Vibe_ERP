namespace BagusErp.Hr.Contracts;

/// <param name="TaxStatus">Indonesian PTKP status, e.g. TK/0 or K/2.</param>
/// <param name="HasTaxId">The employee has an NPWP or a NIK, which serves as one. Without it the tax is higher.</param>
/// <param name="YearToDateGross">Taxable gross already paid this year, excluding this month.</param>
/// <param name="YearToDateTax">PPh 21 already withheld this year.</param>
/// <param name="YearToDatePension">Deductible pension contributions already paid this year.</param>
/// <param name="OtherIncome">Taxable pay beyond salary and overtime, such as THR and taxable pay components. It is not part of the BPJS wage.</param>
public sealed record PayrollInput(decimal BaseSalary, decimal Allowance, decimal Overtime, decimal OtherDeduction, string TaxStatus, DateOnly Date,
    bool IsFinalMonth, int MonthsWorked, decimal YearToDateGross, decimal YearToDateTax, decimal YearToDatePension, bool HasTaxId = true, decimal OtherIncome = 0);

public sealed record PayrollResult(decimal Gross, decimal TaxableGross, decimal EmployeeBpjs, decimal EmployerBpjs, decimal DeductiblePension, decimal IncomeTax, decimal NetPay);

/// <summary>Statutory payroll rules, supplied by a localization package.</summary>
public interface IPayrollCalculator
{
    Task<PayrollResult> CalculateAsync(PayrollInput input, CancellationToken ct = default);
}
