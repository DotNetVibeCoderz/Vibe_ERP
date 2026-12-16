using System.Text.Json;
using BagusErp.Abstractions;
using BagusErp.Kernel.Metadata;
using Microsoft.Extensions.Logging;

namespace BagusModule;

/// <summary>Register it in ConfigureServices: services.AddScoped&lt;IEventHandler, BagusItem&gt;(). Events may arrive twice, so make changes idempotent.</summary>
public sealed class BagusItem(ILogger<BagusItem> log) : IEventHandler
{
    public bool Handles(string eventType) => eventType == "sales-invoices.posted";

    public Task HandleAsync(ErpEvent e, CancellationToken ct)
    {
        var doc = JsonSerializer.Deserialize<DocumentEvent>(e.Payload, RecordBinder.Json)!;
        log.LogInformation("{DocNo} of {Amount} was posted by {By}", doc.DocNo, doc.Amount, doc.By);
        return Task.CompletedTask;
    }
}
