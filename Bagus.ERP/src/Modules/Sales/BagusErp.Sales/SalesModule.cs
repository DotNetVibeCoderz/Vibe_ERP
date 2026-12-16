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
    public ModuleManifest Manifest { get; } = new("sales", "Sales", "0.2.0", "finance", "inventory") { Icon = "ShoppingCart", Order = 20 };

    public void ConfigureServices(IServiceCollection s, IConfiguration config)
    {
        s.AddDocumentHandler<Quotation, QuotationHandler>().AddDocumentHandler<SalesOrder, SalesOrderHandler>().AddDocumentHandler<Delivery, DeliveryHandler>().AddDocumentHandler<SalesInvoice, SalesInvoiceHandler>()
            .AddDocumentHandler<SalesReturn, SalesReturnHandler>().AddDocumentHandler<CreditNote, CreditNoteHandler>();
        s.AddConversion<Quotation, SalesOrder>("quotations", "sales-orders", "Create sales order", l => l.Qty - l.FulfilledQty);
        s.AddConversion<SalesOrder, Delivery>("sales-orders", "deliveries", "Create delivery", l => l.Qty - l.FulfilledQty);
        s.AddConversion<SalesOrder, SalesInvoice>("sales-orders", "sales-invoices", "Create invoice", l => l.Qty - l.InvoicedQty);
        s.AddConversion<Delivery, SalesInvoice>("deliveries", "sales-invoices", "Create invoice", l => l.Qty - l.ReturnedQty - l.InvoicedQty);
        s.AddConversion<Delivery, SalesReturn>("deliveries", "sales-returns", "Return goods", l => l.Qty - l.ReturnedQty, (d, r) => r.DeliveryId = d.Id);
        s.AddConversion<SalesInvoice, CreditNote>("sales-invoices", "credit-notes", "Create credit note", l => l.Qty - l.ReturnedQty, (i, c) => c.InvoiceId = i.Id);
        s.AddScoped<PosService>().AddScoped<SalesQueries>().AddScoped<ISalesQueries>(sp => sp.GetRequiredService<SalesQueries>());
        s.AddReport<SalesQueries>("open-orders", "Orders to deliver", "sales.reports.read", (r, _, _, c) => r.OpenOrdersAsync(c));
        s.AddDashboard<SalesQueries>("sales", "Sales", "sales.reports.read", 30, (r, f, t, c) => r.DashboardAsync(f, t, c));
    }

    public void MapEndpoints(IEndpointRouteBuilder r) =>
        r.MapPost("/pos/checkout", (PosService s, PosSale sale, CancellationToken ct) => s.CheckoutAsync(sale, ct)).WithTags("Point of sale").WithSummary("Sell, deliver and collect payment in one step");

    public void ContributeUi(IUiRegistry ui) => ui.AddMenu(new("sales", "Point of sale", "/pos", "PointOfSale", "sales.pos.sell", 5));
}
