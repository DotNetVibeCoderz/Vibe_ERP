using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.Extensibility;

namespace BagusErp.VisualStudio;

/// <summary>Bagus ERP for Visual Studio. Runs out of process, so a problem here cannot slow down or crash Visual Studio.</summary>
[VisualStudioContribution]
internal sealed class BagusExtension : Extension
{
    public override ExtensionConfiguration ExtensionConfiguration => new()
    {
        Metadata = new(id: "BagusErp.VisualStudio.7f3c2a51", version: ExtensionAssemblyVersion, publisherName: "Gravicode Studios", displayName: "Bagus ERP",
            description: "Sites, data, functions, workflows, events, plugins and debugging for Bagus ERP. Dibuat oleh Gravicode Studios dipimpin oleh Kang Fadhil.")
        {
            Tags = ["erp", "bagus", "workflow", "plugin"], Icon = "Images\\icon.png", License = "LICENSE.txt",
            // Only APIs that Visual Studio 2026 has from its first version are used.
            InstallationTargetVersion = "[18.0,)", DotnetTargetVersions = ["net10.0"]
        }
    };

    protected override void InitializeServices(IServiceCollection services)
    {
        base.InitializeServices(services);
        services.AddSingleton<SiteStore>();
        services.AddSingleton<Designers>();
    }
}
