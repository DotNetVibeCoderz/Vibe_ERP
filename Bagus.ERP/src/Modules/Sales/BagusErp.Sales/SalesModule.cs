using BagusErp.Abstractions;
using BagusErp.Kernel;
using BagusErp.Kernel.Reporting;
using BagusErp.Sales.Application;
using BagusErp.Sales.Contracts;
using BagusErp.Sales.Domain;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;

namespace BagusErp.Sales;

public sealed class SalesModule : IErpModule
{
    public ModuleManifest Manifest { get; } = new("sales", "Sales", "1.2.0", "finance", "inventory") { Icon = "ShoppingCart", Order = 20 };

    public void ConfigureServices(IServiceCollection s, IConfiguration config)
    {
        s.AddDocumentHandler<Quotation, QuotationHandler>().AddDocumentHandler<SalesOrder, SalesOrderHandler>().AddDocumentHandler<Delivery, DeliveryHandler>().AddDocumentHandler<SalesInvoice, SalesInvoiceHandler>()
            .AddDocumentHandler<SalesReturn, SalesReturnHandler>().AddDocumentHandler<CreditNote, CreditNoteHandler>().AddDocumentHandler<CommissionRun, CommissionRunHandler>().AddDocumentHandler<CashierShift, CashierShiftHandler>().AddDocumentHandler<SalesContract, SalesContractHandler>().AddDocumentHandler<Rental, RentalHandler>().AddScoped<RentalService>();
        s.AddConversion<SalesContract, SalesOrder>("sales-contracts", "sales-orders", "Order from the contract", l => l.Qty - l.FulfilledQty, (c, o) => { o.ContractId = c.Id; Seller(c, o); });
        s.AddConversion<Quotation, SalesOrder>("quotations", "sales-orders", "Create sales order", l => l.Qty - l.FulfilledQty, Seller);
        s.AddConversion<SalesOrder, Delivery>("sales-orders", "deliveries", "Create delivery", l => l.Qty - l.FulfilledQty, Seller);
        s.AddConversion<SalesOrder, SalesInvoice>("sales-orders", "sales-invoices", "Create invoice", l => l.Qty - l.InvoicedQty, Seller);
        s.AddConversion<Delivery, SalesInvoice>("deliveries", "sales-invoices", "Create invoice", l => l.Qty - l.ReturnedQty - l.InvoicedQty, Seller);
        s.AddConversion<Delivery, SalesReturn>("deliveries", "sales-returns", "Return goods", l => l.Qty - l.ReturnedQty, (d, r) => r.DeliveryId = d.Id);
        s.AddConversion<SalesInvoice, CreditNote>("sales-invoices", "credit-notes", "Create credit note", l => l.Qty - l.ReturnedQty, (i, c) => { c.InvoiceId = i.Id; Seller(i, c); });
        s.AddScoped<IDropShipping, DropShipping>();
        s.AddScoped<TillService>().AddScoped<CommissionQueries>().AddScoped<PosService>().AddScoped<SalesQueries>().AddScoped<ISalesQueries>(sp => sp.GetRequiredService<SalesQueries>());
        s.AddReport<SalesQueries>("open-orders", "Orders to deliver", "sales.reports.read", (r, _, _, c) => r.OpenOrdersAsync(c));
        s.AddReport<SalesQueries>("pick-list", "Pick list", "sales.deliveries.read", (r, _, _, c) => r.PickListAsync(c));
        s.AddReport<CommissionQueries>("sales-targets", "Sales against targets", "sales.reports.read", (r, _, t, c) => r.TargetsAsync(t, c));
        s.AddReport<CommissionQueries>("sales-commission", "Sales per salesperson", "sales.reports.read", (r, f, t, c) => r.ReportAsync(f, t, c));
        s.AddDashboard<SalesQueries>("sales", "Sales", "sales.reports.read", 30, (r, f, t, c) => r.DashboardAsync(f, t, c));
    }

    private static void Seller(ISold from, ISold to) => to.SalesPersonId = from.SalesPersonId;

    public void MapEndpoints(IEndpointRouteBuilder r)
    {
        r.MapPost("/pos/checkout", (PosService s, PosSale sale, CancellationToken ct) => s.CheckoutAsync(sale, ct)).WithTags("Point of sale").WithSummary("Sell, deliver and collect payment in one step");
        r.MapPost("/rentals/{id:guid}/return", async (RentalService s, Guid id, DateOnly returned, CancellationToken ct) => new { Invoice = await s.ReturnAsync(id, returned, ct) }).WithTags("Rentals").WithSummary("Take rented items back and draft the invoice");
        r.MapGet("/pos/catalog", (TillService s, CancellationToken ct) => s.CatalogAsync(ct)).WithTags("Point of sale").WithSummary("Items, prices and tax for a till that must work without a connection");
    }

    public void ContributeUi(IUiRegistry ui) => ui.AddMenu(new("sales", "Point of sale", "/pos", "PointOfSale", "sales.pos.sell", 5));
}
