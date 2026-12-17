using System.Text.Json.Nodes;
using BagusErp.Abstractions;
using BagusErp.Finance.Contracts;
using BagusErp.Finance.Domain;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Documents;
using BagusErp.Kernel.Email;
using Microsoft.EntityFrameworkCore;

namespace BagusErp.Tests;

/// <summary>Recurring documents, and revenue and cost spread over months.</summary>
public class RecurringTests(ErpFixture erp) : IClassFixture<ErpFixture>
{
    private static DateOnly Today => ErpFixture.Today;
    private Task<int> TickAsync() => erp.As(erp.Admin, async sp => { var n = 0; foreach (var j in sp.GetServices<IScheduledJob>()) n += await j.RunAsync(DateTime.UtcNow, CancellationToken.None); return n; });
    private Task<List<JournalEntry>> JournalsAsync(string type, Guid id) => erp.As(erp.Admin, sp => sp.GetRequiredService<ErpDbContext>().Set<JournalEntry>().AsNoTracking().Where(j => j.SourceType == type && j.SourceId == id && j.ReversalOfId == null).OrderBy(j => j.Date).ToListAsync());

    [Fact]
    public async Task A_recurring_invoice_is_made_on_its_day_until_the_end_and_stops_when_it_cannot()
    {
        var template = await erp.DraftAsync("sales-invoices", new { partnerId = erp.Customer, reference = "Langganan", lines = new[] { new { description = "Langganan bulanan", qty = 1, unitPrice = 250_000 } } });
        var schedule = await erp.MasterAsync("recurring-documents", new { code = "SUB-1", name = "Langganan", typeKey = "sales-invoices", templateId = template, nextDate = Today.AddMonths(-2), until = Today.AddDays(1), post = true });
        Assert.Equal(1, await TickAsync()); // one copy per run; the next run catches up
        Assert.Equal(1, await TickAsync());
        Assert.Equal(1, await TickAsync());
        Assert.Equal(0, await TickAsync());
        var s = await erp.GetAsync("recurring-documents", schedule);
        Assert.False((bool)s["active"]!); // the next date is after the end
        var made = await erp.As(erp.Admin, sp => sp.GetRequiredService<ErpDbContext>().Set<BagusErp.Sales.Domain.SalesInvoice>().AsNoTracking().Where(i => i.Reference == "Langganan" && i.Id != template).OrderBy(i => i.Date).ToListAsync());
        Assert.Equal([Today.AddMonths(-2), Today.AddMonths(-1), Today], made.Select(i => i.Date));
        Assert.All(made, i => Assert.Equal((DocumentStatus.Posted, 250_000m), (i.Status, i.Subtotal)));
        Assert.Equal(s["lastDocumentNo"]!.ToString(), made[^1].DocNo);

        // A copy that cannot be made stops the schedule and says why.
        var vendorOnly = await erp.MasterAsync("partners", new { code = "OLD", name = "Lama", isCustomer = true });
        var broken = await erp.DraftAsync("sales-invoices", new { partnerId = vendorOnly, lines = new[] { new { description = "Sewa", qty = 1, unitPrice = 100 } } });
        var bad = await erp.MasterAsync("recurring-documents", new { code = "SUB-2", name = "Rusak", typeKey = "sales-invoices", templateId = broken, nextDate = Today, post = true });
        await erp.Run<EntityService, JsonObject>(e => e.SaveAsync("partners", vendorOnly, new JsonObject { ["active"] = false }, null));
        Assert.Equal(0, await TickAsync());
        var b = await erp.GetAsync("recurring-documents", bad);
        Assert.False((bool)b["active"]!);
        Assert.Contains("customer", b["problem"]!.ToString());
        Assert.Equal(Today.ToString("yyyy-MM-dd"), b["nextDate"]!.ToString()); // nothing was skipped
    }

    [Fact]
    public async Task Revenue_paid_in_advance_counts_month_by_month_and_goes_back_with_the_invoice()
    {
        var day = new DateOnly(Today.Year, Today.Month, 1);
        var invoice = await erp.PostAsync("sales-invoices", await erp.DraftAsync("sales-invoices", new { partnerId = erp.Customer, date = day, lines = new[] { new { description = "Langganan setahun", qty = 1, unitPrice = 1_000_000, deferMonths = 12 }, new { description = "Pemasangan", qty = 1, unitPrice = 50_000, deferMonths = 0 } } }));
        var journals = await JournalsAsync("sales-invoices", invoice);
        Assert.Equal(13, journals.Count);
        var parts = journals.Skip(1).Select(j => j.Lines.Sum(l => l.Debit)).ToList();
        Assert.Equal(1_000_000m, parts.Sum());
        Assert.Equal(day.AddMonths(12).AddDays(-1), journals[^1].Date);
        Assert.All(parts, p => Assert.InRange(p, 83_333m, 83_334m));
        Assert.Equal(0, await erp.BalanceAsync(AccountKeys.DeferredRevenue)); // every part is booked, the last one in a year
        await Assert.ThrowsAsync<BusinessRuleException>(() => erp.ConvertAsync("sales-invoices", invoice, "credit-notes").ContinueWith(async t => await erp.PostAsync("credit-notes", await t)).Unwrap());

        await erp.ActAsync("sales-invoices", invoice, DocumentAction.Cancel, "salah");
        Assert.Equal(13, await erp.As(erp.Admin, sp => sp.GetRequiredService<ErpDbContext>().Set<JournalEntry>().CountAsync(j => j.SourceType == "sales-invoices" && j.SourceId == invoice && j.ReversalOfId != null)));
        Assert.Equal(0, await erp.BalanceAsync(AccountKeys.ServiceRevenue));

        // Rent paid for a quarter.
        var rent = await erp.PostAsync("purchase-invoices", await erp.DraftAsync("purchase-invoices", new { partnerId = erp.Vendor, date = day, lines = new[] { new { description = "Sewa gudang", qty = 1, unitPrice = 3_000_000, deferMonths = 3 } } }));
        var r = await JournalsAsync("purchase-invoices", rent);
        Assert.Equal([3_000_000m, 1_000_000m, 1_000_000m, 1_000_000m], r.Select(j => j.Lines.Sum(l => l.Debit) - j.Lines.Where(l => l.Description == "Rounding").Sum(l => l.Debit)));
        Assert.Equal(0, await erp.BalanceAsync(AccountKeys.PrepaidExpense));
        Assert.Equal(0, await erp.OutOfBalanceAsync());
    }
}
