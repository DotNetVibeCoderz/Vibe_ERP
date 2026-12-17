using System.Text.Json.Nodes;
using BagusErp.Kernel.Metadata;
using System.Text.Json;

namespace BagusErp.Kernel.Extending;

/// <summary>A workflow to start from. <see cref="Fields"/> are the values of the record, with the design as an object in steps.</summary>
public sealed record WorkflowTemplate(string Key, string Title, string Description, JsonObject Fields);

public static class WorkflowTemplates
{
    public static IReadOnlyList<WorkflowTemplate> All { get; } = Read();

    private static WorkflowTemplate[] Read()
    {
        using var s = typeof(WorkflowTemplates).Assembly.GetManifestResourceStream("workflow-templates.json")!;
        return JsonSerializer.Deserialize<WorkflowTemplate[]>(s, RecordBinder.Json)!;
    }
}
