using System.Collections.Concurrent;
using BagusErp.Abstractions;
using BagusErp.Finance.Application;
using BagusErp.Finance.Contracts;
using BagusErp.Finance.Domain;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Platform;
using Microsoft.EntityFrameworkCore;

namespace BagusErp.Tests;

public sealed class OutboxMailFixture : ErpFixture
{
    public ConcurrentQueue<EmailMessage> Sent { get; } = [];
    private sealed class Fake(OutboxMailFixture f) : IEmailSender { public Task SendAsync(EmailMessage m, CancellationToken ct) { f.Sent.Enqueue(m); return Task.CompletedTask; } }
    protected override void Configure(IServiceCollection services) => services.AddSingleton<IEmailSender>(new Fake(this));
}

/// <summary>Instalments and payment reminders.</summary>
public class InstalmentTests(OutboxMailFixture erp) : IClassFixture<OutboxMailFixture>
{
    private static DateOnly Today => ErpFixture.Today;
    private Task<List<OpenItem>> ItemsAsync(Guid invoice) => erp.As(erp.Admin, sp => sp.GetRequiredService<ErpDbContext>().Set<OpenItem>().AsNoTracking().Where(i => i.DocId == invoice).OrderBy(i => i.DueDate).ToListAsync());

    [Fact]
    public async Task An_invoice_with_a_term_is_due_in_parts_and_a_credit_takes_the_last_part_first()
    {
        var term = await erp.MasterAsync("payment-terms", new { code = "DP30", name = "30% sekarang, 70% 60 hari", lines = new[] { new { percent = 30, days = 0 }, new { percent = 70, days = 60 } } });
        await Assert.ThrowsAsync<ValidationException>(() => erp.MasterAsync("payment-terms", new { code = "BAD", name = "Kurang", lines = new[] { new { percent = 30, days = 0 } } }));
        var customer = await erp.MasterAsync("partners", new { code = "C-TERM", name = "Termin", paymentTermId = term });
        var invoice = await erp.PostAsync("sales-invoices", await erp.DraftAsync("sales-invoices", new { partnerId = customer, date = Today, lines = new[] { new { description = "Proyek", qty = 1, unitPrice = 1_000_001 } } }));
        var items = await ItemsAsync(invoice);
        Assert.Equal([(Today, 300_000m), (Today.AddDays(60), 700_001m)], items.Select(i => (i.DueDate, i.Amount)));
        Assert.Equal(Today.AddDays(60).ToString("yyyy-MM-dd"), (await erp.GetAsync("sales-invoices", invoice))["dueDate"]!.ToString());

        var credit = await erp.ConvertAsync("sales-invoices", invoice, "credit-notes");
        var d = await erp.GetAsync("credit-notes", credit);
        d["lines"]![0]!["unitPrice"] = 800_000;
        await erp.Run<BagusErp.Kernel.Documents.DocumentService, System.Text.Json.Nodes.JsonObject>(s => s.UpdateAsync("credit-notes", credit, d, (int)d["version"]!));
        await erp.PostAsync("credit-notes", credit);
        items = await ItemsAsync(invoice);
        Assert.Equal([99_999m, 700_001m], items.Select(i => i.Paid)); // the last part first
        Assert.Equal(items[0].Id, await erp.Run<ISubledger, Guid?>(s => s.FindAsync("sales-invoices", invoice)));
        await erp.ActAsync("credit-notes", credit, DocumentAction.Cancel, "salah");
        Assert.All(await ItemsAsync(invoice), i => Assert.Equal(0, i.Paid));
        await erp.ActAsync("sales-invoices", invoice, DocumentAction.Cancel, "salah");
        Assert.All(await ItemsAsync(invoice), i => Assert.False(i.Active));
    }

    [Fact]
    public async Task Late_invoices_are_reminded_once_per_level()
    {
        await erp.Run<ParameterService>(p => p.SetAsync(ReminderService.Days, "3, 14", null, null));
        var late = await erp.MasterAsync("partners", new { code = "C-LATE", name = "Telat", email = "telat@pelanggan.example" });
        var quiet = await erp.MasterAsync("partners", new { code = "C-QUIET", name = "Jangan", email = "jangan@pelanggan.example", sendReminders = false });
        Task<Guid> Invoice(Guid partner, int daysLate) => erp.DraftAsync("sales-invoices", new { partnerId = partner, date = Today.AddDays(-daysLate - 30), dueDate = Today.AddDays(-daysLate), lines = new[] { new { description = "Jasa", qty = 1, unitPrice = 100_000 } } }).ContinueWith(t => erp.PostAsync("sales-invoices", t.Result)).Unwrap();
        var first = await Invoice(late, 20);
        await Invoice(late, 5);
        await Invoice(late, 1);
        await Invoice(quiet, 20);
        erp.Sent.Clear();
        Assert.Equal(1, await erp.Run<ReminderService, int>(s => s.SendAsync()));
        var mail = Assert.Single(erp.Sent);
        Assert.Equal(["telat@pelanggan.example"], mail.To);
        Assert.Equal(2, mail.Text.Split('\n').Count(l => l.StartsWith("- ")));
        Assert.Equal(0, await erp.Run<ReminderService, int>(s => s.SendAsync()));
        Assert.Equal(2, (await ItemsAsync(first)).Single().ReminderLevel);
    }
}
