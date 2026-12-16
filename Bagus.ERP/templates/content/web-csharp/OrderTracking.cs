using System.Text.Json.Nodes;
using BagusErp.Client;

namespace BagusWeb;

public sealed record OrderStatus(string Number, string Date, string Status);

public sealed class OrderTracking(BagusClient erp)
{
    /// <summary>Null when the number and the customer code do not belong together. Do not tell visitors which of the two was wrong.</summary>
    public async Task<OrderStatus?> FindAsync(string number, string customer, CancellationToken ct = default)
    {
        var order = await FirstAsync("sales-orders", "docNo", number.Trim(), ct);
        var partner = await FirstAsync("partners", "code", customer.Trim(), ct);
        return order is null || partner is null || (string?)order["partnerId"] != (string?)partner["id"] ? null : new((string)order["docNo"]!, (string)order["date"]!, (string)order["status"]!);
    }

    private async Task<JsonObject?> FirstAsync(string type, string field, string value, CancellationToken ct)
    {
        if (value.Length == 0) return null;
        var page = await erp.ListAsync(type, new() { Take = 5, Filters = new Dictionary<string, string> { [field] = "=" + value } }, ct);
        return page.Items.FirstOrDefault(x => string.Equals((string?)x[field], value, StringComparison.OrdinalIgnoreCase));
    }
}
