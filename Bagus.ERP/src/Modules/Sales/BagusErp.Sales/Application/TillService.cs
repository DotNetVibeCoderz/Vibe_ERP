using System.Globalization;
using BagusErp.Abstractions;
using BagusErp.Finance.Contracts;
using BagusErp.Inventory.Contracts;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Documents;
using BagusErp.Kernel.Localization;
using BagusErp.Kernel.Platform;
using Microsoft.EntityFrameworkCore;

namespace BagusErp.Sales.Application;

/// <param name="TaxRate">Tax as a share of the price on the day the catalog was made.</param>
public sealed record TillItem(Guid Id, string Code, string Name, string? Barcode, decimal Price, decimal TaxRate);
public sealed record TillChoice(Guid Id, string Name);
public sealed record TillCatalog(Guid CompanyId, string Company, string? Address, string? TaxId, string Cashier, DateOnly Today, string Language, TillItem[] Items, TillChoice[] Warehouses, TillChoice[] Accounts, Dictionary<string, string> Texts);

/// <summary>Everything the offline till needs to sell without a connection.</summary>
public sealed class TillService(ErpDbContext db, ErpContext ctx, IItemCatalog items, IFinanceQueries finance, ITaxCalculator tax, EntityService entities, Localizer l)
{
    private const int MaxItems = 5000;

    /// <summary>Texts of wwwroot/till. The page has no translations of its own.</summary>
    public static readonly string[] Texts =
    [
        "Point of sale", "Online", "Offline. Sales are kept on this device and sent later.", "Scan a barcode or type a name", "Choose items to start the sale.", "Subtotal", "Tax", "Total", "Cash received", "Take payment", "Change", "Next customer",
        "Print receipt", "Warehouse", "Cash account", "Waiting to be sent", "Sent", "Refused by the server", "Try again", "Delete", "Sales on this device", "Nothing is waiting.", "Sign in again to send the sales that are waiting.", "Sign in",
        "Delete this sale? It was paid but is not in the books.", "Update items and prices", "Items updated", "Less", "More", "Close", "Open this page once with a connection to load items and prices.", "Back to Bagus ERP", "Nothing found", "Receipt", "Cashier", "Thank you"
    ];

    public async Task<TillCatalog> CatalogAsync(CancellationToken ct = default)
    {
        ctx.Require("sales.pos.sell");
        var id = ctx.CompanyId;
        var company = await db.Set<Company>().AsNoTracking().FirstAsync(c => c.Id == id, ct);
        var rates = new Dictionary<string, decimal>();
        var sold = (await items.SearchAsync(null, MaxItems, ct)).Where(i => i.IsStock && i.SalesPrice > 0).ToArray();
        foreach (var code in sold.Select(i => i.TaxCode).OfType<string>().Where(c => c.Length > 0).Distinct()) rates[code] = (await tax.CalculateAsync(code, 1_000_000_000, ctx.Today, company.Currency, ct)).Tax / 1_000_000_000;
        return new(company.Id, company.Name, company.Address, company.TaxId, ctx.DisplayName, ctx.Today, CultureInfo.CurrentUICulture.TwoLetterISOLanguageName,
            [.. sold.Select(i => new TillItem(i.Id, i.Code, i.Name, i.Barcode, i.SalesPrice, i.TaxCode is { Length: > 0 } c ? rates[c] : 0))],
            [.. (await entities.LookupAsync("warehouses", null, 200, ct)).Select(w => new TillChoice(w.Id, w.Name))],
            [.. (await finance.CashAccountsAsync(ct)).Select(a => new TillChoice(a.Id, a.Name))], Texts.ToDictionary(t => t, t => l[t].Value));
    }
}
