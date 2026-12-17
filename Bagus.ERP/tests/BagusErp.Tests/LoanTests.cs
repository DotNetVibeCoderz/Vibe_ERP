using BagusErp.Abstractions;
using BagusErp.Finance.Application;
using BagusErp.Finance.Contracts;
using BagusErp.Finance.Domain;
using BagusErp.Kernel.Api;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Reporting;
using Microsoft.EntityFrameworkCore;

namespace BagusErp.Tests;

/// <summary>Loans, bank guarantees and shareholders.</summary>
public class LoanTests(ErpFixture erp) : IClassFixture<ErpFixture>
{
    private Task<Guid> AccountAsync(string code) => erp.As(erp.Admin, sp => sp.GetRequiredService<ErpDbContext>().Set<Account>().Where(a => a.Code == code).Select(a => a.Id).FirstAsync());

    [Theory]
    [InlineData(LoanMethod.Annuity)]
    [InlineData(LoanMethod.EqualPrincipal)]
    public void The_schedule_pays_back_exactly_the_amount(LoanMethod method)
    {
        var lines = LoanHandler.Schedule(new Loan { Date = new DateOnly(2026, 1, 15), Principal = 120_000_000, RatePct = 10, Months = 12, Method = method }, 0);
        Assert.Equal(120_000_000m, lines.Sum(l => l.Principal));
        Assert.Equal(1_000_000m, lines[0].Interest); // 10% a year of 120 million, for one month
        Assert.Equal(new DateOnly(2026, 2, 15), lines[0].Due);
        if (method == LoanMethod.Annuity) { Assert.Single(lines.SkipLast(1).Select(l => l.Principal + l.Interest).Distinct()); Assert.InRange(Math.Abs(lines[^1].Principal + lines[^1].Interest - lines[0].Principal - lines[0].Interest), 0, 12); }
        else Assert.All(lines, l => Assert.Equal(10_000_000m, l.Principal));
    }

    [Fact]
    public async Task A_loan_is_received_and_paid_back_instalment_by_instalment()
    {
        var (bank, bca) = (await erp.MasterAsync("partners", new { code = "BANK-L", name = "Bank Pemberi Pinjaman", isVendor = true }), await AccountAsync("1120"));
        var loan = await erp.PostAsync("loans", await erp.DraftAsync("loans", new { lenderId = bank, principal = 12_000_000, ratePct = 12, months = 3, bankAccountId = bca }));
        Assert.Equal(-12_000_000, await erp.BalanceAsync(AccountKeys.LoanPayable));
        await erp.Run<LoanService, string>(s => s.RepayAsync(loan, bca));
        var d = await erp.GetAsync("loans", loan);
        Assert.Equal(12_000_000m - (decimal)d["lines"]![0]!["principal"]!, (decimal)d["outstanding"]!);
        Assert.Equal(120_000, await erp.BalanceAsync(AccountKeys.InterestExpense));
        await erp.Run<LoanService, string>(s => s.RepayAsync(loan, bca));
        await erp.Run<LoanService, string>(s => s.RepayAsync(loan, bca));
        Assert.Equal(0, await erp.BalanceAsync(AccountKeys.LoanPayable));
        await Assert.ThrowsAsync<BusinessRuleException>(() => erp.Run<LoanService, string>(s => s.RepayAsync(loan, bca)));
        await Assert.ThrowsAsync<BusinessRuleException>(() => erp.ActAsync("loans", loan, DocumentAction.Cancel, "salah"));
        Assert.Equal(0, await erp.OutOfBalanceAsync());

        await erp.MasterAsync("shareholders", new { code = "SH-1", name = "Budi", shares = 600, nominal = 1_000_000 });
        await erp.MasterAsync("shareholders", new { code = "SH-2", name = "Sari", shares = 400, nominal = 1_000_000 });
        var register = await erp.Run<ReportRunner, TableModel>(r => r.RunAsync("shareholders", ErpFixture.Today, ErpFixture.Today));
        Assert.Equal([60m, 40m], register.Rows.Select(r => (decimal)r[2]!));
        await erp.MasterAsync("bank-guarantees", new { code = "BG-1", name = "Jaminan tender", bankId = bank, amount = 50_000_000, until = ErpFixture.Today.AddDays(20) });
        Assert.Equal(20m, (decimal)(await erp.Run<ReportRunner, TableModel>(r => r.RunAsync("bank-guarantees", ErpFixture.Today, ErpFixture.Today))).Rows.Single()[4]!);
    }
}
