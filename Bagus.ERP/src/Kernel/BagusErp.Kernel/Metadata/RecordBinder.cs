using System.Collections;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using BagusErp.Abstractions;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Platform;
using Microsoft.EntityFrameworkCore;

namespace BagusErp.Kernel.Metadata;

public sealed record DynamicField(string Name, string Label, FieldKind Kind, bool Required = false, string[]? Choices = null, string? Formula = null);

/// <summary>Copies JSON to entities and back. Only writable [Field] properties can be set, so clients cannot touch system columns.</summary>
public sealed class RecordBinder(ErpDbContext db, ErpContext ctx, ErpCache cache)
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
        Converters = { new JsonStringEnumConverter() }
    };

    // Accepted on input but not bound, so a fetched record can be sent back unchanged.
    private static readonly HashSet<string> Ignored = ["id", "version", "lines", "custom", "createdAt", "createdBy", "updatedAt", "updatedBy", "postedAt", "postedBy", "sourceType", "sourceId", "cancelReason", "lineNo"];

    public async Task ApplyAsync(ErpTypeDescriptor type, AuditableEntity target, JsonObject input, CancellationToken ct)
    {
        Set(type.Fields, target, input, "");
        if (type.LinesProperty is not null && input["lines"] is JsonArray lines)
        {
            var list = (IList)type.LinesProperty.GetValue(target)!;
            list.Clear();
            var no = 0;
            foreach (var node in lines)
            {
                if (node is not JsonObject o) throw new ValidationException("Each line must be an object.");
                var line = (DocumentLine)Activator.CreateInstance(type.LineType!)!;
                line.LineNo = ++no;
                Set(type.LineFields, line, o, $"Line {no}: ");
                CheckRequired(type.LineFields, line, $"Line {no}: ");
                list.Add(line);
            }
        }
        await ApplyCustomAsync(type.Key, target, input["custom"] as JsonObject, ct);
        CheckRequired(type.Fields.Where(f => !f.Meta.ReadOnly), target, "");
    }

    private void Set(FieldDescriptor[] fields, object target, JsonObject input, string where)
    {
        foreach (var (name, node) in input)
        {
            var f = Array.Find(fields, x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (f is null)
            {
                if (Ignored.Contains(name)) continue;
                throw new ValidationException($"{where}Unknown field '{name}'.");
            }
            if (f.Meta.ReadOnly || (f.Meta.Permission is { } p && !ctx.Can(p))) continue;
            var t = f.Property.PropertyType;
            var blank = node is null || (t != typeof(string) && node.GetValueKind() == JsonValueKind.String && node.ToString().Length == 0);
            try
            {
                f.Property.SetValue(target, blank ? (t.IsValueType ? Activator.CreateInstance(t) : null) : node!.Deserialize(t, Json));
            }
            catch (Exception e) when (e is JsonException or FormatException) { throw new ValidationException($"{where}Value of '{f.Meta.Label}' is not valid."); }
        }
    }

    private static void CheckRequired(IEnumerable<FieldDescriptor> fields, object target, string where)
    {
        foreach (var f in fields)
        {
            var v = f.Property.GetValue(target);
            if (f.Meta.Required && (v is null or "" || (v is Guid g && g == Guid.Empty))) throw new ValidationException($"{where}'{f.Meta.Label}' is required.");
            if (f.Property.Name == "Qty" && v is <= 0m) throw new ValidationException($"{where}Quantity must be greater than zero.");
        }
    }

    private async Task ApplyCustomAsync(string typeKey, AuditableEntity target, JsonObject? custom, CancellationToken ct)
    {
        if (custom is null && target.Version > 0) return;
        var fields = await CustomFieldsAsync(typeKey, ct);
        if (fields.Count == 0)
        {
            if (custom is { Count: > 0 }) throw new ValidationException("This type has no custom fields.");
            return;
        }
        target.CustomData = Normalize(fields, custom ?? []).ToJsonString();
    }

    public Task<List<DynamicField>> CustomFieldsAsync(string typeKey, CancellationToken ct = default) =>
        cache.GetAsync(ctx, $"custom-fields:{typeKey}", [typeof(CustomField)], TimeSpan.FromMinutes(10), () => LoadCustomFieldsAsync(typeKey, ct), ct);

    private async Task<List<DynamicField>> LoadCustomFieldsAsync(string typeKey, CancellationToken ct) =>
        (await db.Set<CustomField>().AsNoTracking().Where(f => f.TypeKey == typeKey).OrderBy(f => f.Id).Select(f => f.Definition).ToListAsync(ct))
        .Select(d => JsonSerializer.Deserialize<DynamicField>(d, Json)!).ToList();

    /// <summary>Validates values against field definitions and computes formulas.</summary>
    public static JsonObject Normalize(IReadOnlyList<DynamicField> fields, JsonObject input)
    {
        foreach (var (key, _) in input)
            if (fields.All(f => f.Name != key)) throw new ValidationException($"Unknown field '{key}'.");
        var result = new JsonObject();
        foreach (var f in fields.Where(f => string.IsNullOrEmpty(f.Formula)))
        {
            var node = input[f.Name];
            if (node is null || node.ToString().Length == 0)
            {
                if (f.Required) throw new ValidationException($"'{f.Label}' is required.");
                continue;
            }
            try
            {
                if (f.Kind == FieldKind.Choice && f.Choices?.Contains(node.ToString()) != true) throw new ValidationException($"'{node}' is not a choice of '{f.Label}'.");
                result[f.Name] = f.Kind switch
                {
                    FieldKind.Bool => JsonValue.Create(node.GetValueKind() == JsonValueKind.String ? bool.Parse(node.ToString()) : node.Deserialize<bool>(Json)),
                    FieldKind.Integer => JsonValue.Create(node.Deserialize<int>(Json)),
                    FieldKind.Decimal => JsonValue.Create(node.Deserialize<decimal>(Json)),
                    FieldKind.Date => JsonValue.Create(node.Deserialize<DateOnly>(Json).ToString("yyyy-MM-dd")),
                    _ => JsonValue.Create(node.ToString())
                };
            }
            catch (Exception e) when (e is JsonException or FormatException) { throw new ValidationException($"Value of '{f.Label}' is not valid."); }
        }
        foreach (var f in fields.Where(f => !string.IsNullOrEmpty(f.Formula)))
            result[f.Name] = JsonSerializer.SerializeToNode(Expressions.Evaluate(f.Formula!, Variables(fields, result)));
        return result;
    }

    public static Dictionary<string, object?> Variables(IReadOnlyList<DynamicField> fields, JsonObject data)
    {
        var vars = fields.ToDictionary(f => f.Name, _ => (object?)null, StringComparer.OrdinalIgnoreCase);
        foreach (var (k, n) in data)
            vars[k] = n?.GetValueKind() switch
            {
                null or JsonValueKind.Null => null,
                JsonValueKind.Number => decimal.Parse(n.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture),
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                _ => n.ToString()
            };
        return vars;
    }

    public JsonObject ToJson(ErpTypeDescriptor type, AuditableEntity e)
    {
        var o = new JsonObject { ["id"] = e.Id, ["version"] = e.Version };
        Write(type.Fields, e, o);
        o["createdAt"] = e.CreatedAt;
        o["createdBy"] = e.CreatedBy;
        if (e is Document d)
        {
            o["postedAt"] = d.PostedAt;
            o["postedBy"] = d.PostedBy;
            o["sourceType"] = d.SourceType;
            o["sourceId"] = d.SourceId;
            o["cancelReason"] = d.CancelReason;
        }
        if (type.LinesProperty is not null)
        {
            var arr = new JsonArray();
            foreach (var line in ((IEnumerable)type.LinesProperty.GetValue(e)!).Cast<DocumentLine>().OrderBy(l => l.LineNo))
            {
                var l = new JsonObject { ["id"] = line.Id, ["lineNo"] = line.LineNo };
                Write(type.LineFields, line, l);
                arr.Add((JsonNode)l);
            }
            o["lines"] = arr;
        }
        if (e.CustomData is not null) o["custom"] = JsonNode.Parse(e.CustomData);
        return o;
    }

    private void Write(FieldDescriptor[] fields, object source, JsonObject o)
    {
        foreach (var f in fields)
            if (f.Meta.Permission is null || ctx.Can(f.Meta.Permission))
                o[f.Name] = JsonSerializer.SerializeToNode(f.Property.GetValue(source), f.Property.PropertyType, Json);
    }
}
