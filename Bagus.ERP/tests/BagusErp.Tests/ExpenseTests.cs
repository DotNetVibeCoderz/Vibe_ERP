using BagusErp.Abstractions;
using BagusErp.Finance.Contracts;
using BagusErp.Finance.Domain;
using BagusErp.Kernel.Data;
using Microsoft.EntityFrameworkCore;

namespace BagusErp.Tests;

/// <summary>Cash advances and expense claims.</summary>
public class ExpenseTests(ErpFixture erp) : IClassFixture<ErpFixture>
{
    private Task<Guid> AccountAsync(string code) => erp.As(erp.Admin, sp => sp.GetRequiredService<ErpDbContext>().Set<Account>().Where(a => a.Code == code).Select(a => a.Id).FirstAsync());

    [Fact]
    public async Task A_claim_uses_the_advance_first_and_the_rest_is_paid_or_owed()
    {
        var (cash, travel) = (await AccountAsync("1110"), await AccountAsync("6240"));
        var center = await erp.MasterAsync("cost-centers", new { code = "CC-SALES", name = "Penjualan" });
        var budi = await erp.MasterAsync("employees", new { code = "EMP-EXP", name = "Budi", costCenterId = center });
        var advance = await erp.PostAsync("cash-advances", await erp.DraftAsync("cash-advances", new { employeeId = budi, purpose = "Kunjungan Surabaya", amount = 2_000_000, cashAccountId = cash }));
        Assert.Equal(2_000_000, await erp.BalanceAsync(AccountKeys.EmployeeAdvance));

        object Claim(Guid? against, Guid? payFrom, params decimal[] amounts) => new { employeeId = budi, advanceId = against, cashAccountId = payFrom, lines = amounts.Select((a, i) => new { description = $"Biaya {i + 1}", accountId = travel, amount = a }).ToArray() };
        var first = await erp.PostAsync("expense-claims", await erp.DraftAsync("expense-claims", Claim(advance, null, 1_200_000, 300_000)));
        Assert.Equal(1_500_000, (decimal)(await erp.GetAsync("expense-claims", first))["fromAdvance"]!);
        var second = await erp.PostAsync("expense-claims", await erp.DraftAsync("expense-claims", Claim(advance, cash, 900_000)));
        Assert.Equal(500_000, (decimal)(await erp.GetAsync("expense-claims", second))["fromAdvance"]!);
        Assert.Equal(0, await erp.BalanceAsync(AccountKeys.EmployeeAdvance));
        await erp.PostAsync("expense-claims", await erp.DraftAsync("expense-claims", Claim(null, null, 250_000)));
        Assert.Equal(-250_000, await erp.BalanceAsync(AccountKeys.EmployeePayable));
        var costs = await erp.As(erp.Admin, sp => sp.GetRequiredService<ErpDbContext>().Set<JournalEntry>().Where(j => j.SourceType == "expense-claims").SelectMany(j => j.Lines).Where(l => l.AccountId == travel).Select(l => l.CostCenterId).Distinct().ToListAsync());
        Assert.Equal([center], costs);

        await Assert.ThrowsAsync<BusinessRuleException>(() => erp.ActAsync("cash-advances", advance, DocumentAction.Cancel, "salah"));
        await erp.ActAsync("expense-claims", second, DocumentAction.Cancel, "salah");
        Assert.Equal(500_000, await erp.BalanceAsync(AccountKeys.EmployeeAdvance)); // open again
        Assert.Equal(1_500_000, (decimal)(await erp.GetAsync("cash-advances", advance))["settled"]!);
        Assert.Equal(0, await erp.OutOfBalanceAsync());
    }
}
