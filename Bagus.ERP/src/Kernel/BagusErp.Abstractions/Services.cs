namespace BagusErp.Abstractions;

public static class Money
{
    public static decimal Round(decimal value, int decimals = 2) => Math.Round(value, decimals, MidpointRounding.AwayFromZero);
    /// <summary>Decimals used for amounts in a currency. Rupiah and yen have no minor unit in practice.</summary>
    public static int Decimals(string currency) => currency is "IDR" or "JPY" or "KRW" or "VND" ? 0 : 2;
    public static decimal RoundFor(decimal value, string currency) => Round(value, Decimals(currency));
}

/// <param name="Tax">Everything the customer pays on top of the price, luxury tax included.</param>
/// <param name="Luxury">The part of it that is luxury goods tax (PPnBM), which a buyer cannot reclaim.</param>
public sealed record TaxResult(decimal Base, decimal Tax, decimal Luxury = 0);

/// <summary>Calculates tax with the rule that was in force on the transaction date.</summary>
public interface ITaxCalculator
{
    Task<TaxResult> CalculateAsync(string taxCode, decimal amount, DateOnly date, string currency, CancellationToken ct = default);
}

public sealed record FileRef(string Key);
public sealed record FileMeta(Guid TenantId, string FileName, string ContentType);

public interface IFileStorage
{
    Task<FileRef> SaveAsync(Stream data, FileMeta meta, CancellationToken ct);
    Task<Stream> OpenReadAsync(FileRef file, CancellationToken ct);
    Task DeleteAsync(FileRef file, CancellationToken ct);
    Task<Uri?> GetTemporaryUrlAsync(FileRef file, TimeSpan ttl, CancellationToken ct);
}

/// <summary>Checks uploaded files. Returns the name of the threat, or null when the file is clean. Throws when it cannot tell.</summary>
public interface IFileScanner
{
    Task<string?> ScanAsync(Stream data, CancellationToken ct);
}

public sealed record EmailAttachment(string FileName, string ContentType, byte[] Data);
public sealed record EmailMessage(IReadOnlyList<string> To, string Subject, string Text, IReadOnlyList<EmailAttachment>? Attachments = null);

/// <summary>Registered only when email is configured.</summary>
public interface IEmailSender
{
    Task SendAsync(EmailMessage message, CancellationToken ct);
}

/// <summary>Event written to the outbox in the same transaction as the change that caused it.</summary>
public sealed record ErpEvent(Guid Id, Guid TenantId, Guid CompanyId, string Type, string Payload, DateTime OccurredAt, int Depth = 0);

public interface IEventHandler
{
    bool Handles(string eventType);
    /// <summary>Delivery is at-least-once: implementations must be idempotent.</summary>
    Task HandleAsync(ErpEvent e, CancellationToken ct);
}

public sealed record DocumentEvent(string DocumentType, Guid Id, string DocNo, DateOnly Date, string Status, decimal Amount, string By);

/// <summary>Published when master data is created, updated or deactivated on its own. An import does not publish one event per row.</summary>
public sealed record RecordEvent(string RecordType, Guid Id, string Code, string Name, string By);

/// <summary>Business rules of one document type. Runs inside the transition's transaction.</summary>
public interface IDocumentHandler
{
    Task BeforeSaveAsync(Document doc, CancellationToken ct);
    Task ValidateAsync(Document doc, CancellationToken ct);
    Task PostAsync(Document doc, CancellationToken ct);
    Task CancelAsync(Document doc, CancellationToken ct);
}

public abstract class DocumentHandler<T> : IDocumentHandler where T : Document
{
    /// <summary>Computes derived values. Called on every draft save.</summary>
    protected virtual Task BeforeSaveAsync(T doc, CancellationToken ct) => Task.CompletedTask;
    /// <summary>Checks business rules. Called on submit.</summary>
    protected virtual Task ValidateAsync(T doc, CancellationToken ct) => Task.CompletedTask;
    protected virtual Task PostAsync(T doc, CancellationToken ct) => Task.CompletedTask;
    /// <summary>Reverses the effects of a posted document.</summary>
    protected virtual Task CancelAsync(T doc, CancellationToken ct) => Task.CompletedTask;

    Task IDocumentHandler.BeforeSaveAsync(Document d, CancellationToken ct) => BeforeSaveAsync((T)d, ct);
    Task IDocumentHandler.ValidateAsync(Document d, CancellationToken ct) => ValidateAsync((T)d, ct);
    Task IDocumentHandler.PostAsync(Document d, CancellationToken ct) => PostAsync((T)d, ct);
    Task IDocumentHandler.CancelAsync(Document d, CancellationToken ct) => CancelAsync((T)d, ct);
}

/// <summary>Creates a draft of one type from a document of another, e.g. sales order → delivery.</summary>
public sealed record DocumentConversion(string From, string To, string Label, Func<IServiceProvider, Document, CancellationToken, Task<Document>> Convert);

/// <summary>Extra checks for a master data type, registered with AddRecordRule.</summary>
public interface IRecordRule
{
    Task CheckAsync(AuditableEntity record, CancellationToken ct);
}

public sealed record Kpi(string Label, decimal Value, string Format = "N0", decimal? Change = null, string? Href = null);
public enum ChartKind { Column, Bar, Line, Area, Pie }
public sealed record ChartSeries(string Name, decimal[] Values);
public sealed record ChartModel(string Title, ChartKind Kind, string[] Categories, ChartSeries[] Series, string? Href = null);
public sealed record TableColumn(string Name, string Label, bool Numeric = false);
public sealed record TableModel(string Title, TableColumn[] Columns, IReadOnlyList<object?[]> Rows);
public sealed record DashboardModel(string Title, DateOnly From, DateOnly To, Kpi[] Kpis, ChartModel[] Charts, TableModel[] Tables)
{
    /// <summary>Web parts of a designed dashboard. They are drawn on screen only, not in exports.</summary>
    public DashboardPart[] Parts { get; init; } = [];
}
public sealed record DashboardPart(string Key, string Title);

/// <summary>Built-in dashboard. Rendering and PDF/Excel export are shared by all dashboards.</summary>
public interface IDashboardProvider
{
    string Key { get; }
    string Title { get; }
    string Permission { get; }
    int Order { get; }
    Task<DashboardModel> BuildAsync(DateOnly from, DateOnly to, CancellationToken ct);
}

/// <summary>Built-in report with from/to dates.</summary>
public interface IReportProvider
{
    string Key { get; }
    string Title { get; }
    string Permission { get; }
    Task<TableModel> BuildAsync(DateOnly from, DateOnly to, CancellationToken ct);
}
