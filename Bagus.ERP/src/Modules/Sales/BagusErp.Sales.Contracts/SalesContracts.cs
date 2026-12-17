namespace BagusErp.Sales.Contracts;

public sealed record OpenDemand(Guid ItemId, decimal Qty, DateOnly Due, string DocNo);
public sealed record SalesSummary(decimal Total, int Invoices, IReadOnlyList<(DateOnly Month, decimal Total)> Monthly, IReadOnlyList<(string Name, decimal Total)> TopCustomers, IReadOnlyList<(string Name, decimal Total)> TopItems);

public sealed record TaxInvoiceLine(string Code, string Name, string Uom, bool IsStock, decimal Qty, decimal Price, decimal Discount, decimal Net, decimal TaxBase, decimal Tax, decimal LuxuryTax = 0);
public sealed record TaxInvoice(string DocNo, DateOnly Date, Guid PartnerId, string? TaxCode, IReadOnlyList<TaxInvoiceLine> Lines);

public interface ISalesQueries
{
    /// <summary>Ordered but undelivered quantities, for MRP.</summary>
    Task<IReadOnlyList<OpenDemand>> OpenDemandAsync(CancellationToken ct = default);
    Task<SalesSummary> SummaryAsync(DateOnly from, DateOnly to, CancellationToken ct = default);
    /// <summary>Posted invoices that carry tax, for e-Faktur export.</summary>
    Task<IReadOnlyList<TaxInvoice>> TaxInvoicesAsync(DateOnly from, DateOnly to, CancellationToken ct = default);
}
