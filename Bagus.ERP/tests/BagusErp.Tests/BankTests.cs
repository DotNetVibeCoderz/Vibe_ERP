using BagusErp.Abstractions;
using BagusErp.Finance.Contracts;
using BagusErp.Finance.Domain;
using BagusErp.Kernel.Api;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Reporting;
using Microsoft.EntityFrameworkCore;

namespace BagusErp.Tests;

/// <summary>Bank statements with rules, and the list of transfers for the bank.</summary>
public class BankTests(ErpFixture erp) : IClassFixture<ErpFixture>
{
    private static DateOnly Today => ErpFixture.Today;
    private Task<Guid> AccountAsync(string code) => erp.As(erp.Admin, sp => sp.GetRequiredService<ErpDbContext>().Set<Account>().Where(a => a.Code == code).Select(a => a.Id).FirstAsync());

    [Fact]
    public async Task Lines_no_journal_explains_are_booked_by_a_rule_or_stop_the_statement()
    {
        var (bank, fees, interest) = (await AccountAsync("1120"), await AccountAsync("6240"), await AccountAsync("7110"));
        var vendor = await erp.MasterAsync("partners", new { code = "V-BANK", name = "Pemasok Bank", isVendor = true, isCustomer = false, bankName = "BCA", bankAccountNo = "1234567890" });
        var pay = await erp.PostAsync("payments", await erp.DraftAsync("payments", new { direction = "Pay", partnerId = vendor, accountId = bank, amount = 750_000, reference = "Uang muka" }));
        object Statement(params (string Text, decimal Amount)[] lines) => new { accountId = bank, lines = lines.Select(l => new { date = Today, description = l.Text, amount = l.Amount }).ToArray() };
        await Assert.ThrowsAsync<BusinessRuleException>(async () => await erp.PostAsync("bank-statements", await erp.DraftAsync("bank-statements", Statement(("TRF KE PEMASOK", -750_000), ("BIAYA ADM BULANAN", -15_000)))));

        await erp.MasterAsync("bank-rules", new { code = "ADM", name = "Biaya bank", contains = "biaya adm", direction = "Out", accountId = fees });
        await erp.MasterAsync("bank-rules", new { code = "BUNGA", name = "Bunga", contains = "bunga", direction = "In", accountId = interest });
        var before = await erp.BalanceAsync(AccountKeys.Bank);
        var statement = await erp.PostAsync("bank-statements", await erp.DraftAsync("bank-statements", Statement(("TRF KE PEMASOK", -750_000), ("BIAYA ADM BULANAN", -15_000), ("BUNGA JASA GIRO", 4_200))));
        var lines = (await erp.GetAsync("bank-statements", statement))["lines"]!.AsArray();
        Assert.Equal(["JV-", "ADM", "BUNGA"], lines.Select(l => l!["matchedJournal"]!.ToString() is var m && m.StartsWith("JV-") ? "JV-" : m));
        Assert.Equal(-10_800, await erp.BalanceAsync(AccountKeys.Bank) - before);
        await erp.ActAsync("bank-statements", statement, DocumentAction.Cancel, "salah");
        Assert.Equal(0, await erp.BalanceAsync(AccountKeys.Bank) - before);

        var list = await erp.Run<ReportRunner, TableModel>(r => r.RunAsync("bank-transfers", Today, Today));
        var row = list.Rows.Single(r => (string?)r[3] == "Pemasok Bank");
        Assert.Equal(("1234567890", 750_000m), ((string?)row[5], (decimal)row[8]!));
        Assert.Equal(0, await erp.OutOfBalanceAsync());
    }
}
