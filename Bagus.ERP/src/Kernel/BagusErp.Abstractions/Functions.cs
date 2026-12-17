namespace BagusErp.Abstractions;

/// <summary>
/// A named piece of business logic with typed input and output. Once registered with AddFunction it is available over REST, as a workflow
/// step and, when it only reads, to the assistant. Derive from <see cref="ErpFunction{TInput,TOutput}"/>.
/// </summary>
public interface IErpFunction
{
    /// <summary>Lower-case letters, digits and dashes, unique in the installation. Start it with the module name.</summary>
    string Key { get; }
    string Title { get; }
    string Description { get; }
    /// <summary>Checked before every call, whatever the channel.</summary>
    string Permission { get; }
    /// <summary>False when the function changes data or calls an outside service. Such functions run in a transaction and never for the assistant.</summary>
    bool ReadOnly { get; }
    /// <summary>True when the function calls an outside service or takes long. A workflow then runs it outside its transaction and can repeat it after an error.</summary>
    bool External => false;
    Type InputType { get; }
    Type OutputType { get; }
    Task<object?> InvokeAsync(object input, CancellationToken ct);
}

public abstract class ErpFunction<TInput, TOutput> : IErpFunction where TInput : notnull
{
    public abstract string Key { get; }
    public abstract string Title { get; }
    public virtual string Description => Title;
    public abstract string Permission { get; }
    public virtual bool ReadOnly => false;
    public virtual bool External => false;
    public Type InputType => typeof(TInput);
    public Type OutputType => typeof(TOutput);
    protected abstract Task<TOutput> RunAsync(TInput input, CancellationToken ct);
    async Task<object?> IErpFunction.InvokeAsync(object input, CancellationToken ct) => await RunAsync((TInput)input, ct);
}

/// <summary>Input of a function that needs none.</summary>
public sealed record Nothing;
