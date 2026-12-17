using System.Text;
using System.Text.Json.Nodes;
using BagusErp.Abstractions;
using BagusErp.Ai;
using BagusErp.Kernel.Documents;
using BagusErp.Kernel.Platform;
using Microsoft.Extensions.AI;

namespace BagusErp.Tests;

public sealed class DocumentAiFixture : ErpFixture
{
    public FakeModel Model { get; } = new();
    protected override void Configure(IServiceCollection services) => services.AddSingleton<IChatClient>(Model);

    /// <summary>A one-page PDF with the lines in Helvetica, enough for a text reader.</summary>
    public static byte[] Pdf(params string[] lines)
    {
        static string Esc(string s) => s.Replace("\\", "\\\\").Replace("(", "\\(").Replace(")", "\\)");
        var content = "BT /F1 11 Tf 50 780 Td 14 TL " + string.Concat(lines.Select(l => $"({Esc(l)}) Tj T* ")) + "ET";
        var objects = new[]
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 5 0 R >> >> /Contents 4 0 R >>",
            $"<< /Length {Encoding.ASCII.GetByteCount(content)} >>\nstream\n{content}\nendstream",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>"
        };
        var sb = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        for (var i = 0; i < objects.Length; i++) { offsets.Add(Encoding.ASCII.GetByteCount(sb.ToString())); sb.Append($"{i + 1} 0 obj\n{objects[i]}\nendobj\n"); }
        var xref = Encoding.ASCII.GetByteCount(sb.ToString());
        sb.Append($"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
        foreach (var o in offsets) sb.Append($"{o:D10} 00000 n \n");
        sb.Append($"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF");
        return Encoding.ASCII.GetBytes(sb.ToString());
    }
}

/// <summary>Questions about documents, and reading supplier invoices.</summary>
public class DocumentAiTests(DocumentAiFixture erp) : IClassFixture<DocumentAiFixture>
{
    private Task<DocumentAnswer> Ask(string q, ErpContext? who = null) => erp.As(who ?? erp.Admin, sp => sp.GetRequiredService<DocumentQaService>().AskAsync(q));

    [Fact]
    public async Task Answers_come_from_readable_documents_and_name_them()
    {
        var policy = await erp.MasterAsync("documents", new { code = "DOC-CUTI", name = "Peraturan perusahaan", folder = "HR" });
        await erp.Run<CollaborationService, Attachment>(s => s.AttachAsync("documents", policy, "peraturan.pdf", "application/pdf", new MemoryStream(DocumentAiFixture.Pdf("Pasal 7 Cuti tahunan", "Setiap karyawan mendapat 12 hari cuti tahunan setelah bekerja 12 bulan.")), 0));
        var article = await erp.MasterAsync("articles", new { code = "KB-RETUR-AI", name = "Retur barang", published = true, body = "Retur dicatat dari pengiriman. Tanya admin@contoh.id bila ragu." });
        await erp.MasterAsync("articles", new { code = "KB-DRAF-AI", name = "Draf cuti bersama", published = false, body = "cuti bersama rahasia" });

        erp.Model.Reply = "Karyawan mendapat 12 hari cuti tahunan [1].";
        var a = await Ask("Berapa hari cuti tahunan karyawan?");
        var s = Assert.Single(a.Sources);
        Assert.Equal(("documents", policy), (s.Type, s.Id));
        Assert.Contains("12 hari cuti tahunan", erp.Model.Seen);
        Assert.DoesNotContain("rahasia", erp.Model.Seen);

        erp.Model.Reply = "Lewat pengiriman [1].";
        await Ask("Bagaimana cara retur barang?");
        Assert.Contains("[email]", erp.Model.Seen);
        Assert.DoesNotContain("admin@contoh.id", erp.Model.Seen);

        erp.Model.Reply = "should not be asked";
        Assert.Empty((await Ask("xyzzy plugh")).Sources);

        // Someone who may read articles but not stored documents gets no piece of the policy.
        var reader = erp.User("kb-reader", null, [], "ai.assistant.use", "platform.articles.read");
        erp.Model.Reply = "Tidak ada.";
        Assert.DoesNotContain((await Ask("Berapa hari cuti tahunan karyawan?", reader)).Sources, x => x.Type == "documents");

        // An article taken back leaves the index.
        var body = await erp.GetAsync("articles", article);
        body["published"] = false;
        foreach (var k in new[] { "id", "createdAt", "createdBy", "updatedAt", "updatedBy" }) body.Remove(k);
        await erp.Run<EntityService, JsonObject>(e => e.SaveAsync("articles", article, body));
        Assert.Empty((await Ask("Bagaimana cara retur barang?")).Sources);
    }

    [Fact]
    public async Task A_supplier_invoice_becomes_a_checked_draft()
    {
        var vendor = await erp.MasterAsync("partners", new { code = "V-READ", name = "CV Sumber Kertas", isVendor = true, taxId = "01.234.567.8-901.000" });
        var paper = await erp.MasterAsync("items", new { code = "KRT-A4", name = "Kertas A4 80 gram", type = "Stock" });
        erp.Model.Reply = """
            Here it is:
            ```json
            {"supplier":"CV Sumber Kertas","taxId":"012345678901000","number":"INV/0042","date":"2026-12-01","dueDate":"2026-12-31",
             "lines":[{"description":"Kertas A4 80 gram","code":"KRT-A4","qty":10,"unitPrice":55000,"amount":550000},{"description":"Ongkos kirim","code":null,"qty":1,"unitPrice":20000,"amount":2000}],"subtotal":600000,"tax":66000}
            ```
            """;
        var read = await erp.As(erp.Admin, sp => sp.GetRequiredService<InvoiceReader>().ReadAsync("faktur.pdf", DocumentAiFixture.Pdf("CV Sumber Kertas", "Faktur INV/0042", "Kertas A4 80 gram 10 x 55.000")));
        Assert.Contains("Kertas A4 80 gram 10 x 55.000", erp.Model.Seen);
        Assert.Equal((vendor, "INV/0042", new DateOnly(2026, 12, 1)), (read.PartnerId!.Value, read.Number, read.Date!.Value));
        Assert.Equal(paper, read.Lines[0].ItemId);
        Assert.Null(read.Lines[1].ItemId);
        Assert.Contains(read.Warnings, w => w.Format.StartsWith("Choose the item for line", StringComparison.Ordinal) && w.Args[0] == "2");
        Assert.Contains(read.Warnings, w => w.Text.Contains("570,000", StringComparison.Ordinal));
        Assert.Contains(read.Warnings, w => w.Format.StartsWith("Line {0}: {1} × {2} is not the amount", StringComparison.Ordinal) && w.Args[0] == "2");

        read.Draft.Data["lines"]!.AsArray().RemoveAt(1);
        var made = await erp.As(erp.Admin, sp => sp.GetRequiredService<InvoiceReader>().ConfirmAsync(read.Draft.Data));
        var saved = await erp.GetAsync("purchase-invoices", (Guid)made["id"]!);
        Assert.Equal(("Draft", "INV/0042", vendor.ToString()), (saved["status"]!.ToString(), saved["reference"]!.ToString(), saved["partnerId"]!.ToString()));

        await Assert.ThrowsAsync<BagusErp.Abstractions.ValidationException>(() => erp.As(erp.Admin, sp => sp.GetRequiredService<InvoiceReader>().ReadAsync("scan.pdf", DocumentAiFixture.Pdf())));
        await Assert.ThrowsAsync<BagusErp.Abstractions.ValidationException>(() => erp.As(erp.Admin, sp => sp.GetRequiredService<InvoiceReader>().ReadAsync("faktur.docx", [1, 2, 3])));
        var clerk = erp.User("ai-only", null, [], "ai.assistant.use");
        await Assert.ThrowsAsync<ForbiddenException>(() => erp.As(clerk, sp => sp.GetRequiredService<InvoiceReader>().ReadAsync("faktur.pdf", [1])));
    }
}
