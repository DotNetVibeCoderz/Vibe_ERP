using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Builder;
using BagusErp.Abstractions;
using BagusErp.Composition.Seeding;
using BagusErp.Finance.Contracts;
using BagusErp.Inventory.Contracts;
using BagusErp.Kernel.Reporting;
using BagusErp.Sales.Contracts;
using Microsoft.Extensions.Configuration;

namespace BagusErp.Composition;

/// <summary>Cross-module pieces: the executive dashboard, roles and demo data.</summary>
public sealed class CoreModule : IErpModule
{
    public ModuleManifest Manifest { get; } = new("core", "Overview", "0.7.0") { Order = 0 };

    public void ConfigureServices(IServiceCollection s, IConfiguration config)
    {
        s.AddScoped<ExecutiveDashboard>().AddDashboard<ExecutiveDashboard>("executive", "Executive", "core.executive.read", 10, (d, f, t, c) => d.BuildAsync(f, t, c));
        s.AddScoped<PortalService>();
        s.AddScoped<IDataSeeder, ReferenceSeeder>().AddScoped<IDataSeeder, DemoSeeder>();
    }

    public void MapEndpoints(IEndpointRouteBuilder r)
    {
        var g = r.MapGroup("/portal").WithTags("Portal");
        g.MapGet("", (PortalService p, CancellationToken ct) => p.OverviewAsync(ct)).WithSummary("Orders, invoices, purchase orders and tickets of the partner of the user");
        g.MapGet("/documents/{type}/{id:guid}/pdf", async (PortalService p, string type, Guid id, CancellationToken ct) => { var f = await p.PdfAsync(type, id, ct); return Results.File(f.Data, f.ContentType, f.FileName); }).WithSummary("A document of the partner as PDF");
        g.MapPost("/invoices/{id:guid}/pay", async (PortalService p, Guid id, CancellationToken ct) => new { Link = await p.PayAsync(id, ct) }).WithSummary("A payment link for an invoice");
        g.MapPost("/tickets", async (PortalService p, string title, string? description, CancellationToken ct) => new { Ticket = await p.TicketAsync(title, description ?? "", ct) }).WithSummary("Open a ticket");
        g.MapGet("/shop", (PortalService p, CancellationToken ct) => p.ShopAsync(ct)).WithSummary("Items in the web shop with their prices");
        g.MapPost("/purchase-orders/{id:guid}/confirm", async (PortalService p, Guid id, DateOnly deliverOn, CancellationToken ct) => { await p.ConfirmAsync(id, deliverOn, ct); return Results.NoContent(); }).WithSummary("The supplier confirms a purchase order");
    }

    public void ContributeUi(IUiRegistry ui) => ui.AddMenu(new("core", "Portal", "/portal", "Storefront", PortalService.Use, 1));
}

public sealed class ExecutiveDashboard(IFinanceQueries finance, ISalesQueries sales, IStockQueries stock)
{
    public async Task<DashboardModel> BuildAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var (revenue, expense) = await finance.ProfitAsync(from, to, ct);
        var days = to.DayNumber - from.DayNumber + 1;
        var (before, _) = await finance.ProfitAsync(from.AddDays(-days), from.AddDays(-1), ct);
        var summary = await sales.SummaryAsync(from, to, ct);
        var ar = await finance.AgingAsync(OpenItemKind.Receivable, to, ct);
        var ap = await finance.AgingAsync(OpenItemKind.Payable, to, ct);
        var levels = await stock.LevelsAsync(null, ct);
        var low = levels.GroupBy(l => (l.Code, l.Name, l.ReorderPoint)).Select(g => (g.Key, Qty: g.Sum(x => x.Qty))).Where(x => x.Key.ReorderPoint > 0 && x.Qty <= x.Key.ReorderPoint).OrderBy(x => x.Qty / x.Key.ReorderPoint).Take(8);
        return new DashboardModel("Executive", from, to,
            [new("Revenue", revenue, Change: before == 0 ? null : (revenue - before) / before, Href: "/reports/profit-loss"), new("Net profit", revenue - expense, Href: "/reports/profit-loss"),
             new("Cash and bank", await finance.CashBalanceAsync(to, ct), Href: "/reports/cash-flow"), new("Receivables", ar.Sum(r => r.Total), Href: "/reports/ar-aging"),
             new("Payables", ap.Sum(r => r.Total), Href: "/reports/ap-aging"), new("Stock value", levels.Sum(l => l.Value), Href: "/reports/stock-valuation")],
            [new("Net sales per month", ChartKind.Area, [.. summary.Monthly.Select(m => m.Month.ToString("MMM yy"))], [new("Net sales", [.. summary.Monthly.Select(m => m.Total)])], "/dashboards/sales"),
             new("Top customers", ChartKind.Bar, [.. summary.TopCustomers.Take(6).Select(x => x.Name)], [new("Net sales", [.. summary.TopCustomers.Take(6).Select(x => x.Total)])], "/dashboards/sales"),
             new("Top items", ChartKind.Bar, [.. summary.TopItems.Take(6).Select(x => x.Name)], [new("Net sales", [.. summary.TopItems.Take(6).Select(x => x.Total)])], "/dashboards/sales"),
             new("Stock value by warehouse", ChartKind.Pie, [.. levels.GroupBy(l => l.Warehouse).Select(g => g.Key)], [new("Value", [.. levels.GroupBy(l => l.Warehouse).Select(g => g.Sum(x => x.Value))])], "/dashboards/inventory")],
            [new("Items to reorder", [new("Code", "Code"), new("Item", "Item"), new("Qty", "Qty", true), new("Point", "Reorder point", true)], [.. low.Select(x => new object?[] { x.Key.Code, x.Key.Name, x.Qty, x.Key.ReorderPoint })])]);
    }
}
