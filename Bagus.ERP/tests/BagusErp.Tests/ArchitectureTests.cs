using System.Reflection;
using BagusErp.Abstractions;
using BagusErp.Composition;

namespace BagusErp.Tests;

public class ArchitectureTests
{
    public static TheoryData<string> Modules => [.. ErpModules.BuiltIn.Where(m => m is not CoreModule).Select(m => m.GetType().Assembly.GetName().Name!)];

    /// <summary>Modules may use another module's Contracts, never its implementation.</summary>
    [Theory, MemberData(nameof(Modules))]
    public void Modules_only_reference_contracts(string module)
    {
        var implementations = Modules.Select(m => (string)m.Data).Where(m => m != module).ToHashSet();
        Assert.Empty(Assembly.Load(module).GetReferencedAssemblies().Where(r => implementations.Contains(r.Name!)).Select(r => r.Name));
    }

    [Theory]
    [InlineData("Finance"), InlineData("Inventory"), InlineData("Sales"), InlineData("Purchasing"), InlineData("Manufacturing"), InlineData("Hr"), InlineData("Crm")]
    public void Contracts_depend_on_no_module_or_kernel(string module) =>
        Assert.Empty(Assembly.Load($"BagusErp.{module}.Contracts").GetReferencedAssemblies().Where(r => r.Name!.StartsWith("BagusErp.") && r.Name != "BagusErp.Abstractions").Select(r => r.Name));

    [Fact]
    public void Abstractions_depend_on_nothing_else() => Assert.DoesNotContain(typeof(IErpModule).Assembly.GetReferencedAssemblies(), r => r.Name!.StartsWith("BagusErp."));

    [Fact]
    public void References_point_to_registered_types()
    {
        var types = new TypeRegistry(ErpModules.BuiltIn.Select(m => (m.GetType().Assembly, m.Manifest.Id)).Append((typeof(Kernel.KernelSetup).Assembly, "platform")));
        var broken = types.All.SelectMany(t => t.Fields.Concat(t.LineFields).Where(f => f.Meta.Ref is not null && types.Find(f.Meta.Ref) is null).Select(f => $"{t.Key}.{f.Name}"));
        Assert.Empty(broken);
    }

    [Fact]
    public void Money_is_never_floating_point()
    {
        var types = ErpModules.BuiltIn.Select(m => m.GetType().Assembly).Distinct().SelectMany(a => a.GetTypes()).Where(t => typeof(Entity).IsAssignableFrom(t) || typeof(DocumentLine).IsAssignableFrom(t));
        Assert.Empty(types.SelectMany(t => t.GetProperties()).Where(p => p.PropertyType == typeof(double) || p.PropertyType == typeof(float)).Select(p => $"{p.DeclaringType}.{p.Name}"));
    }
}
