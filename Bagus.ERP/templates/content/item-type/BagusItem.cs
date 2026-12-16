using BagusErp.Abstractions;

namespace BagusModule;

/// <summary>Found by its attribute; it needs no registration. The permission names are bagusmodule.bagusmodule-bagusitem.read, .create and so on.</summary>
[ErpType("bagusmodule-bagusitem", "BagusItem", Icon = "Category")]
public sealed class BagusItem : MasterEntity
{
    [Field("Description", Order = 1, Multiline = true)] public string? Description { get; set; }
    [Field("Amount", Order = 2, List = true)] public decimal Amount { get; set; }
    [Field("Partner", Order = 3, List = true, Ref = "partners")] public Guid? PartnerId { get; set; }
}
