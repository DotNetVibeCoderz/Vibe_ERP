namespace BagusErp.Purchasing.Contracts;

public sealed record OpenSupply(Guid ItemId, decimal Qty, DateOnly Due, string DocNo);

public interface IPurchasingQueries
{
    /// <summary>Ordered but unreceived quantities, for MRP.</summary>
    Task<IReadOnlyList<OpenSupply>> OpenSupplyAsync(CancellationToken ct = default);
}
