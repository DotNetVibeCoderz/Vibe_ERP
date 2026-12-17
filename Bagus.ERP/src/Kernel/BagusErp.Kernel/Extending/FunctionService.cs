using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Schema;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using BagusErp.Abstractions;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Metadata;
using ValidationException = BagusErp.Abstractions.ValidationException;

namespace BagusErp.Kernel.Extending;

public sealed record FunctionInfo(string Key, string Title, string Description, string Permission, bool ReadOnly, JsonNode Input, JsonNode Output);

/// <summary>The one way to call a function: REST, workflows and the assistant all come through here.</summary>
public sealed class FunctionService(ErpDbContext db, ErpContext ctx, IEnumerable<IErpFunction> functions)
{
    // Unknown names are refused, so a typing error in an input does not go unnoticed.
    private static readonly JsonSerializerOptions Strict = new(RecordBinder.Json) { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, TypeInfoResolver = new DefaultJsonTypeInfoResolver() };

    public IEnumerable<IErpFunction> Available => functions.Where(f => ctx.Can(f.Permission)).OrderBy(f => f.Key);
    public IErpFunction? Find(string key) => functions.FirstOrDefault(f => f.Key == key);
    public FunctionInfo[] List() => [.. Available.Select(f => new FunctionInfo(f.Key, f.Title, f.Description, f.Permission, f.ReadOnly, Schema(f.InputType), Schema(f.OutputType)))];

    public static JsonNode Schema(Type type) => Strict.GetJsonSchemaAsNode(type, new() { TreatNullObliviousAsNonNullable = true });

    public async Task<object?> InvokeAsync(string key, JsonObject? input, CancellationToken ct = default)
    {
        var f = Find(key) ?? throw new NotFoundException($"Unknown function '{key}'.");
        ctx.Require(f.Permission);
        object value;
        try { value = (input ?? []).Deserialize(f.InputType, Strict)!; }
        catch (JsonException e) { throw new ValidationException($"The input of {key} is not valid: {e.Message.Split(". Path:")[0]}"); }
        var errors = new List<ValidationResult>();
        if (!Validator.TryValidateObject(value, new(value), errors, true)) throw new ValidationException(errors[0].ErrorMessage ?? "The input is not valid.");
        return f.ReadOnly || f.External ? await f.InvokeAsync(value, ct) : await db.InTransactionAsync(() => f.InvokeAsync(value, ct), ct);
    }

    public static JsonNode? ToJson(object? result) => JsonSerializer.SerializeToNode(result, RecordBinder.Json);
}
