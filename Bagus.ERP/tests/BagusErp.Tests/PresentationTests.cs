using System.Text;
using System.Text.Json.Nodes;
using BagusErp.Abstractions;
using BagusErp.Kernel.Documents;
using BagusErp.Kernel.Metadata;
using BagusErp.Kernel.Platform;
using BagusErp.Kernel.Reporting;

namespace BagusErp.Tests;

/// <summary>Print templates, document PDFs and saved list views.</summary>
public class PresentationTests(ErpFixture erp) : IClassFixture<ErpFixture>
{
    private async Task<Guid> OrderAsync(string? notes = null) => await erp.DraftAsync("sales-orders", new { partnerId = erp.Customer, warehouseId = erp.Warehouse, notes, lines = new[] { new { itemId = erp.Item, qty = 2, unitPrice = 150_000 } } });
    private Task<string?> HtmlAsync(Guid id, string content) => erp.Run<PrintService, string?>(async s => await s.HtmlAsync("sales-orders", id, content, PaperSize.A4));

    [Fact]
    public async Task The_standard_layout_of_a_document_is_a_pdf()
    {
        var file = await erp.Run<PrintService, ExportFile>(async s => await s.PdfAsync("sales-orders", await OrderAsync()));
        Assert.Equal("%PDF-", Encoding.ASCII.GetString(file.Data, 0, 5));
        Assert.EndsWith(".pdf", file.FileName);
    }

    [Fact]
    public async Task The_starter_template_fills_for_every_document_type()
    {
        var html = await HtmlAsync(await OrderAsync(), await erp.Run<PrintService, string>(s => Task.FromResult(s.Starter("sales-orders"))));
        Assert.Contains("<th>No</th>", html);
        Assert.DoesNotContain("{{", html);
        await erp.As(erp.Admin, sp =>
        {
            foreach (var t in sp.GetRequiredService<TypeRegistry>().All.Where(t => t.IsDocument)) PrintService.Parse(sp.GetRequiredService<PrintService>().Starter(t.Key));
            return Task.FromResult(true);
        });
    }

    [Fact]
    public async Task Values_in_a_template_cannot_carry_markup_or_scripts()
    {
        var html = await HtmlAsync(await OrderAsync("<img src=x onerror=alert(1)>"), "<p>{{ doc.notes }}</p>");
        Assert.Contains("&lt;img src=x", html);
        Assert.DoesNotContain("<img", html);
        Assert.Contains("default-src 'none'", html);
    }

    [Fact]
    public async Task A_wrong_or_endless_template_is_refused()
    {
        await Assert.ThrowsAsync<ValidationException>(() => erp.MasterAsync("print-templates", new { code = "BAD", name = "Bad", typeKey = "sales-orders", content = "{{ for x in }}" }));
        await Assert.ThrowsAsync<ValidationException>(() => erp.MasterAsync("print-templates", new { code = "BAD2", name = "Bad", typeKey = "nothing", content = "x" }));
        var id = await OrderAsync();
        await Assert.ThrowsAsync<ValidationException>(() => HtmlAsync(id, "{{ while true }}x{{ end }}"));
    }

    [Fact]
    public async Task One_template_per_type_is_the_standard_one()
    {
        var first = await erp.MasterAsync("print-templates", new { code = "SO1", name = "Satu", typeKey = "sales-orders", isDefault = true, content = "satu {{ doc.docNo }}" });
        await erp.MasterAsync("print-templates", new { code = "SO2", name = "Dua", typeKey = "sales-orders", isDefault = true, content = "dua {{ words raw.total }}" });
        var id = await OrderAsync();
        Assert.Contains("dua ", await erp.Run<PrintService, string?>(async s => await s.HtmlAsync("sales-orders", id)));
        Assert.Contains("satu ", await erp.Run<PrintService, string?>(async s => await s.HtmlAsync("sales-orders", id, first)));
        Assert.False((bool)(await erp.GetAsync("print-templates", first))["isDefault"]!);
    }

    [Theory]
    [InlineData(0, "nol", "zero")]
    [InlineData(11, "sebelas", "eleven")]
    [InlineData(1_150, "seribu seratus lima puluh", "one thousand one hundred fifty")]
    [InlineData(21_000_015, "dua puluh satu juta lima belas", "twenty-one million fifteen")]
    [InlineData(100.05, "seratus koma nol lima", "one hundred and 5/100")]
    [InlineData(2.5, "dua koma lima", "two and 50/100")]
    public void Amounts_are_written_out(double amount, string id, string en)
    {
        Assert.Equal(id, AmountInWords.Of((decimal)amount, "id"));
        Assert.Equal(en, AmountInWords.Of((decimal)amount, "en"));
    }

    [Fact]
    public async Task Views_are_private_unless_shared()
    {
        var mine = new ViewState("sinar", "Posted", new() { ["total"] = ">=1000" }, "total", true, null, "date");
        await erp.Run<ViewService, Guid>(s => s.SaveAsync("sales-orders", "Besar", mine, false, true));
        var again = await erp.Run<ViewService, Guid>(s => s.SaveAsync("sales-orders", "Besar", mine with { Desc = false }, false, true));
        var shared = await erp.Run<ViewService, Guid>(s => s.SaveAsync("sales-orders", "Semua", new(), true, true));
        var list = await erp.Run<ViewService, List<ViewInfo>>(s => s.ListAsync("sales-orders"));
        Assert.Equal(["Besar", "Semua"], list.Select(v => v.Name));
        Assert.Equal((again, false, true, ">=1000"), (list[0].Id, list[0].State.Desc, list[0].IsDefault, list[0].State.Filters!["total"]));
        Assert.False(list[1].IsDefault);

        var clerk = erp.User("viewer", null, [], "sales.sales-orders.read");
        Assert.Equal(["Semua"], (await erp.As(clerk, sp => sp.GetRequiredService<ViewService>().ListAsync("sales-orders"))).Select(v => v.Name));
        await Assert.ThrowsAsync<ForbiddenException>(() => erp.As(clerk, async sp => { await sp.GetRequiredService<ViewService>().DeleteAsync("sales-orders", shared); return true; }));
        await Assert.ThrowsAsync<ForbiddenException>(() => erp.As(clerk, sp => sp.GetRequiredService<ViewService>().SaveAsync("sales-orders", "X", new(), true, false)));
        await Assert.ThrowsAsync<NotFoundException>(() => erp.As(clerk, async sp => { await sp.GetRequiredService<ViewService>().DeleteAsync("sales-orders", again); return true; }));
    }
}
