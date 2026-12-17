using BagusErp.Abstractions;
using BagusErp.Crm.Domain;
using BagusErp.Finance.Domain;
using BagusErp.Inventory.Domain;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Documents;
using BagusErp.Kernel.Platform;
using BagusErp.Kernel.Reporting;
using BagusErp.Kernel.Security;
using BagusErp.Purchasing.Domain;
using BagusErp.Sales.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BagusErp.Composition;

public sealed record PortalDoc(Guid Id, string Type, string DocNo, DateOnly Date, DateOnly? Due, string Status, decimal Total, decimal Open);
public sealed record PortalTicket(Guid Id, string Code, string Title, string Status, DateTime At);
public sealed record ShopItem(Guid Id, string Code, string Name, string Uom, decimal Price, string? Category);
public sealed record PortalView(string Partner, bool Customer, bool Supplier, IReadOnlyList<PortalDoc> Orders, IReadOnlyList<PortalDoc> Invoices, IReadOnlyList<PortalDoc> PurchaseOrders, IReadOnlyList<PortalTicket> Tickets);

/// <summary>
/// What a customer or supplier sees in the portal. Each call is about the partner of the signed-in user and needs only portal.use; the queries
/// below never leave that partner.
/// </summary>
public sealed class PortalService(ErpDbContext db, ErpContext ctx, DocumentService documents, ErpScopeFactory scopes)
{
    public const string Use = "portal.use";

    private async Task<Partner> PartnerAsync(CancellationToken ct)
    {
        ctx.Require(Use);
        var me = ctx.UserId;
        var id = await db.Set<User>().Where(u => u.Id == me).Select(u => u.PartnerId).FirstOrDefaultAsync(ct) ?? throw new ForbiddenException("Your user is not linked to a customer or supplier.");
        return await db.Set<Partner>().AsNoTracking().FirstAsync(p => p.Id == id, ct);
    }

    public async Task<PortalView> OverviewAsync(CancellationToken ct = default)
    {
        var p = await PartnerAsync(ct);
        var orders = await db.Set<SalesOrder>().AsNoTracking().Where(o => o.PartnerId == p.Id && o.Status != DocumentStatus.Draft).OrderByDescending(o => o.Date).Take(50)
            .Select(o => new PortalDoc(o.Id, "sales-orders", o.DocNo, o.Date, o.DueDate, o.Status.ToString(), o.Total, 0)).ToListAsync(ct);
        var open = await db.Set<OpenItem>().AsNoTracking().Where(i => i.PartnerId == p.Id && i.DocType == "sales-invoices").GroupBy(i => i.DocId).Select(g => new { g.Key, Open = g.Sum(i => i.Amount - i.Paid) }).ToDictionaryAsync(x => x.Key, x => x.Open, ct);
        var invoices = (await db.Set<SalesInvoice>().AsNoTracking().Where(i => i.PartnerId == p.Id && i.Status == DocumentStatus.Posted).OrderByDescending(i => i.Date).Take(50).ToListAsync(ct))
            .Select(i => new PortalDoc(i.Id, "sales-invoices", i.DocNo, i.Date, i.DueDate, i.Status.ToString(), i.Total, open.GetValueOrDefault(i.Id))).ToList();
        var pos = await db.Set<PurchaseOrder>().AsNoTracking().Where(o => o.PartnerId == p.Id && o.Status != DocumentStatus.Draft).OrderByDescending(o => o.Date).Take(50)
            .Select(o => new PortalDoc(o.Id, "purchase-orders", o.DocNo, o.Date, o.DueDate, o.SupplierConfirmedOn == null ? o.Status.ToString() : "Confirmed", o.Total, 0)).ToListAsync(ct);
        var tickets = await db.Set<Ticket>().AsNoTracking().Where(t => t.PartnerId == p.Id).OrderByDescending(t => t.CreatedAt).Take(50).Select(t => new PortalTicket(t.Id, t.Code, t.Name, t.Status.ToString(), t.CreatedAt)).ToListAsync(ct);
        return new(p.Name, p.IsCustomer, p.IsVendor, orders, invoices, pos, tickets);
    }

    /// <summary>A document of the partner as PDF, in the standard layout and with no field a portal user may not see.</summary>
    public async Task<ExportFile> PdfAsync(string type, Guid id, CancellationToken ct = default)
    {
        var p = await PartnerAsync(ct);
        var mine = type switch
        {
            "sales-orders" => await db.Set<SalesOrder>().AnyAsync(x => x.Id == id && x.PartnerId == p.Id, ct),
            "sales-invoices" => await db.Set<SalesInvoice>().AnyAsync(x => x.Id == id && x.PartnerId == p.Id, ct),
            "purchase-orders" => await db.Set<PurchaseOrder>().AnyAsync(x => x.Id == id && x.PartnerId == p.Id, ct),
            _ => false
        };
        if (!mine) throw new NotFoundException("Record was not found.");
        var reader = new ErpContext { TenantId = ctx.TenantId, CompanyId = ctx.CompanyId, UserId = ctx.UserId, UserName = ctx.UserName, DisplayName = ctx.DisplayName, Permissions = [type.Split('-')[0] switch { "purchase" => "purchasing", _ => "sales" } + $".{type}.read"] };
        await using var scope = scopes.Create(reader);
        return await scope.ServiceProvider.GetRequiredService<PrintService>().PdfAsync(type, id, ct);
    }

    /// <summary>A payment link for what is still open on an invoice of the partner.</summary>
    public async Task<string> PayAsync(Guid invoiceId, CancellationToken ct = default)
    {
        var p = await PartnerAsync(ct);
        var item = await db.Set<OpenItem>().AsNoTracking().Where(i => i.PartnerId == p.Id && i.DocType == "sales-invoices" && i.DocId == invoiceId && i.Active).OrderBy(i => i.DueDate).FirstOrDefaultAsync(ct) ?? throw new BusinessRuleException("This invoice has nothing left to pay.");
        if (await db.Set<PaymentRequest>().AsNoTracking().FirstOrDefaultAsync(r => r.OpenItemId == item.Id && r.Status == DocumentStatus.Posted && r.Paid == 0, ct) is { Link: { } existing }) return existing;
        var bank = await db.Set<Account>().AsNoTracking().Where(a => a.Active && a.IsCash && a.SystemKey == "bank").Select(a => a.Id).FirstOrDefaultAsync(ct);
        if (bank == Guid.Empty) bank = await db.Set<Account>().AsNoTracking().Where(a => a.Active && a.IsCash).OrderBy(a => a.Code).Select(a => a.Id).FirstAsync(ct);
        var r = new PaymentRequest { Date = ctx.Today, OpenItemId = item.Id, AccountId = bank };
        await documents.InsertAsync(r, ct);
        await documents.SubmitAndPostAsync(r, ct);
        return r.Link!;
    }

    public async Task<string> TicketAsync(string title, string description, CancellationToken ct = default)
    {
        var p = await PartnerAsync(ct);
        if (string.IsNullOrWhiteSpace(title) || title.Length > 200) throw new ValidationException("Give the ticket a title.");
        var t = new Ticket { Code = $"WEB-{SequentialId.Next():N}"[..16].ToUpperInvariant(), Name = title.Trim(), Description = description, PartnerId = p.Id, Source = "portal" };
        db.Add(t);
        await db.SaveChangesAsync(ct);
        return t.Code;
    }

    public async Task<List<ShopItem>> ShopAsync(CancellationToken ct = default)
    {
        await PartnerAsync(ct);
        return await db.Set<Item>().AsNoTracking().Where(i => i.Active && i.InShop && i.SalesPrice > 0).OrderBy(i => i.Category).ThenBy(i => i.Name).Take(1000)
            .Select(i => new ShopItem(i.Id, i.Code, i.Name, i.Uom, i.SalesPrice, i.Category)).ToListAsync(ct);
    }

    /// <summary>An order from the shop: a submitted sales order, priced like any other order of this customer.</summary>
    public async Task<string> OrderAsync(IReadOnlyList<(Guid ItemId, decimal Qty)> lines, string? note, CancellationToken ct = default)
    {
        var p = await PartnerAsync(ct);
        if (!p.IsCustomer) throw new ForbiddenException("Only customers order in the shop.");
        var ids = lines.Select(l => l.ItemId).ToArray();
        var allowed = await db.Set<Item>().Where(i => ids.Contains(i.Id) && i.Active && i.InShop).Select(i => i.Id).ToListAsync(ct);
        if (lines.Count == 0 || lines.Any(l => l.Qty <= 0 || !allowed.Contains(l.ItemId))) throw new ValidationException("The order has an item that is not in the shop, or no quantity.");
        var warehouse = await db.Set<Warehouse>().AsNoTracking().Where(w => w.Active).OrderBy(w => w.Code).Select(w => (Guid?)w.Id).FirstOrDefaultAsync(ct);
        var o = new SalesOrder { Date = ctx.Today, PartnerId = p.Id, WarehouseId = warehouse, Reference = "Web shop", Notes = note, Lines = [.. lines.Select((l, i) => new TradeLine { LineNo = i + 1, ItemId = l.ItemId, Qty = l.Qty })] };
        await documents.InsertAsync(o, ct);
        await documents.ApplyAsync(o, DocumentAction.Submit, null, ct);
        return o.DocNo;
    }

    /// <summary>The supplier confirms a purchase order, with the day they will deliver.</summary>
    public async Task ConfirmAsync(Guid purchaseOrderId, DateOnly deliverOn, CancellationToken ct = default)
    {
        var p = await PartnerAsync(ct);
        var o = await db.Set<PurchaseOrder>().FirstOrDefaultAsync(x => x.Id == purchaseOrderId && x.PartnerId == p.Id && x.Status == DocumentStatus.Posted, ct) ?? throw new NotFoundException("Record was not found.");
        (o.SupplierConfirmedOn, o.DueDate) = (ctx.Today, deliverOn);
        await db.SaveChangesAsync(ct);
    }
}
