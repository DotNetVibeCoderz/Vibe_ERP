using BagusErp.Abstractions;

namespace BagusModule;

public sealed record BagusItemInput(decimal Amount);
public sealed record BagusItemResult(decimal Value);

/// <summary>Register it in ConfigureServices: services.AddFunction&lt;BagusItem&gt;(). Then call POST /api/v1/functions/bagusmodule-bagusitem.</summary>
public sealed class BagusItem : ErpFunction<BagusItemInput, BagusItemResult>
{
    public override string Key => "bagusmodule-bagusitem";
    public override string Title => "BagusItem";
    public override string Permission => "bagusmodule.bagusitem.use";
    /// <summary>Set this to false when the function changes data or calls an outside service.</summary>
    public override bool ReadOnly => true;

    protected override Task<BagusItemResult> RunAsync(BagusItemInput input, CancellationToken ct) => Task.FromResult(new BagusItemResult(input.Amount));
}
