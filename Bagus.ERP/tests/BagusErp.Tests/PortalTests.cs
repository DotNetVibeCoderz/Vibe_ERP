using BagusErp.Abstractions;
using BagusErp.Composition;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Platform;
using Microsoft.EntityFrameworkCore;

namespace BagusErp.Tests;

/// <summary>The customer and supplier portal, and the knowledge base.</summary>
public class PortalTests(ErpFixture erp) : IClassFixture<ErpFixture>
{
    private async Task<ErpContext> PortalUserAsync(string name, Guid partner)
    {
        var id = SequentialId.Next();
        await erp.As(erp.Admin, async sp => { var db = sp.GetRequiredService<ErpDbContext>(); db.Add(new User { Id = id, UserName = name, DisplayName = name, PartnerId = partner, DefaultCompanyId = erp.Admin.CompanyId }); await db.SaveChangesAsync(); return true; });
        var c = erp.User(name, null, [], PortalService.Use);
        c.UserId = id;
        return c;
    }

    [Fact]
    public async Task A_customer_sees_only_their_own_documents_orders_from_the_shop_and_pays_by_link()
    {
        var mine = await erp.MasterAsync("partners", new { code = "PT-MINE", name = "Pelanggan portal" });
        var other = await erp.MasterAsync("partners", new { code = "PT-OTHER", name = "Pelanggan lain" });
        var lamp = await erp.MasterAsync("items", new { code = "PT-LAMP", name = "Lampu", salesPrice = 100_000, inShop = true, type = "Service" });
        var hidden = await erp.MasterAsync("items", new { code = "PT-HIDDEN", name = "Rahasia", salesPrice = 5, type = "Service" });
        async Task<Guid> Invoice(Guid partner) => await erp.PostAsync("sales-invoices", await erp.DraftAsync("sales-invoices", new { partnerId = partner, lines = new[] { new { itemId = lamp, qty = 1 } } }));
        var invoice = await Invoice(mine);
        var notMine = await Invoice(other);
        var me = await PortalUserAsync("portal1", mine);

        var view = await erp.As(me, sp => sp.GetRequiredService<PortalService>().OverviewAsync());
        Assert.Equal(("Pelanggan portal", invoice), (view.Partner, view.Invoices.Single().Id));
        Assert.Equal("%PDF-", System.Text.Encoding.ASCII.GetString((await erp.As(me, sp => sp.GetRequiredService<PortalService>().PdfAsync("sales-invoices", invoice))).Data, 0, 5));
        await Assert.ThrowsAsync<NotFoundException>(() => erp.As(me, sp => sp.GetRequiredService<PortalService>().PdfAsync("sales-invoices", notMine)));
        await Assert.ThrowsAsync<ForbiddenException>(() => erp.As(me, sp => sp.GetRequiredService<BagusErp.Kernel.Documents.EntityService>().GetAsync("sales-invoices", invoice)));

        var link = await erp.As(me, sp => sp.GetRequiredService<PortalService>().PayAsync(invoice));
        Assert.Contains("/api/v1/pay/", link);
        Assert.Equal(link, await erp.As(me, sp => sp.GetRequiredService<PortalService>().PayAsync(invoice))); // the same link again

        var shop = await erp.As(me, sp => sp.GetRequiredService<PortalService>().ShopAsync());
        Assert.Equal(["PT-LAMP"], shop.Where(i => i.Code.StartsWith("PT-")).Select(i => i.Code));
        await Assert.ThrowsAsync<ValidationException>(() => erp.As(me, sp => sp.GetRequiredService<PortalService>().OrderAsync([(hidden, 1)], null)));
        var order = await erp.As(me, sp => sp.GetRequiredService<PortalService>().OrderAsync([(lamp, 3)], "Kirim Senin"));
        Assert.StartsWith("SO-", order);
        var ticket = await erp.As(me, sp => sp.GetRequiredService<PortalService>().TicketAsync("Lampu mati", "Satu dari tiga"));
        view = await erp.As(me, sp => sp.GetRequiredService<PortalService>().OverviewAsync());
        Assert.Equal((1, 1), (view.Orders.Count, view.Tickets.Count));
    }

    [Fact]
    public async Task Articles_are_searched_and_their_text_cannot_carry_markup()
    {
        await erp.MasterAsync("articles", new { code = "KB-1", name = "Cara retur barang", category = "Penjualan", published = true, body = "# Retur\n\n- Buka pengiriman\n- Pilih **Retur penjualan**\n\n<script>alert(1)</script>" });
        await erp.MasterAsync("articles", new { code = "KB-2", name = "Draf", published = false, body = "retur rahasia" });
        var found = await erp.Run<KnowledgeService, List<ArticleView>>(k => k.SearchAsync("retur", false));
        var a = Assert.Single(found);
        Assert.Contains("<li>Pilih <b>Retur penjualan</b></li>", a.Html);
        Assert.Contains("&lt;script&gt;", a.Html);
    }
}
