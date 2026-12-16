using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using BagusErp.Abstractions;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Platform;
using Microsoft.EntityFrameworkCore;

namespace BagusErp.Kernel.Metadata;

/// <summary>Entity Designer: user-defined entities and custom fields on built-in types.</summary>
public sealed partial class DynamicEntityService(ErpDbContext db, ErpContext ctx, TypeRegistry types)
{
    [GeneratedRegex("^[a-z][a-z0-9-]{1,48}$")] private static partial Regex KeyPattern();
    [GeneratedRegex("^[a-zA-Z][a-zA-Z0-9_]{0,48}$")] private static partial Regex NamePattern();

    public Task<List<EntityDefinition>> DefinitionsAsync(CancellationToken ct = default) => db.Set<EntityDefinition>().AsNoTracking().OrderBy(d => d.Title).ToListAsync(ct);

    public static DynamicField[] FieldsOf(EntityDefinition d) => JsonSerializer.Deserialize<DynamicField[]>(d.Fields, RecordBinder.Json)!;

    private static void CheckField(DynamicField f)
    {
        if (!NamePattern().IsMatch(f.Name)) throw new ValidationException($"'{f.Name}' is not a valid field name. Use letters, digits and underscores.");
        if (f.Kind is FieldKind.Reference or FieldKind.DateTime) throw new ValidationException($"Field '{f.Name}' has an unsupported type.");
        if (f.Kind == FieldKind.Choice && f.Choices is not { Length: > 0 }) throw new ValidationException($"Field '{f.Name}' needs choices.");
    }

    public async Task SaveDefinitionAsync(string key, string title, DynamicField[] fields, string? validation, string? message, CancellationToken ct = default)
    {
        ctx.Require("platform.designer.update");
        if (!KeyPattern().IsMatch(key) || types.Find(key) is not null) throw new ValidationException($"'{key}' cannot be used as a key.");
        if (string.IsNullOrWhiteSpace(title) || fields.Length == 0) throw new ValidationException("Give a title and at least one field.");
        foreach (var f in fields) CheckField(f);
        if (fields.Select(f => f.Name.ToLowerInvariant()).Distinct().Count() != fields.Length) throw new ValidationException("Field names must be unique.");
        var sample = fields.ToDictionary(f => f.Name, f => f.Kind is FieldKind.Decimal or FieldKind.Integer ? 1m : f.Kind == FieldKind.Bool ? true : (object?)"x", StringComparer.OrdinalIgnoreCase);
        foreach (var f in fields.Where(f => !string.IsNullOrEmpty(f.Formula))) Expressions.Evaluate(f.Formula!, sample);
        if (!string.IsNullOrWhiteSpace(validation)) Expressions.Evaluate(validation, sample);
        var d = await db.Set<EntityDefinition>().FirstOrDefaultAsync(x => x.Key == key, ct);
        if (d is null) db.Add(d = new EntityDefinition { Key = key });
        (d.Title, d.Fields, d.Validation, d.ValidationMessage) = (title.Trim(), JsonSerializer.Serialize(fields, RecordBinder.Json), validation, message);
        await db.SaveChangesAsync(ct);
    }

    public async Task AddCustomFieldAsync(string typeKey, DynamicField field, CancellationToken ct = default)
    {
        ctx.Require("platform.designer.update");
        var type = types.Get(typeKey);
        CheckField(field);
        if (type.Fields.Any(f => f.Name.Equals(field.Name, StringComparison.OrdinalIgnoreCase)) ||
            (await db.Set<CustomField>().AsNoTracking().Where(f => f.TypeKey == typeKey).Select(f => f.Definition).ToListAsync(ct))
                .Any(d => JsonSerializer.Deserialize<DynamicField>(d, RecordBinder.Json)!.Name.Equals(field.Name, StringComparison.OrdinalIgnoreCase)))
            throw new ConflictException($"Field '{field.Name}' already exists.");
        db.Add(new CustomField { TypeKey = typeKey, Definition = JsonSerializer.Serialize(field, RecordBinder.Json) });
        await db.SaveChangesAsync(ct);
    }

    public async Task<EntityDefinition> DefinitionAsync(string key, CancellationToken ct = default) =>
        await db.Set<EntityDefinition>().AsNoTracking().FirstOrDefaultAsync(d => d.Key == key, ct) ?? throw new NotFoundException($"Unknown type '{key}'.");

    public async Task<List<JsonObject>> ListAsync(string key, int skip = 0, int take = 200, CancellationToken ct = default)
    {
        ctx.Require($"custom.{key}.read");
        await DefinitionAsync(key, ct);
        return [.. (await db.Set<DynamicRecord>().AsNoTracking().Where(r => r.EntityKey == key).OrderByDescending(r => r.Id).Skip(skip).Take(Math.Clamp(take, 1, 500)).ToListAsync(ct)).Select(ToJson)];
    }

    private static JsonObject ToJson(DynamicRecord r)
    {
        var o = JsonNode.Parse(r.Data)!.AsObject();
        o["id"] = r.Id;
        o["version"] = r.Version;
        return o;
    }

    public async Task<JsonObject> SaveAsync(string key, Guid? id, JsonObject input, CancellationToken ct = default)
    {
        ctx.Require($"custom.{key}.{(id is null ? "create" : "update")}");
        var d = await DefinitionAsync(key, ct);
        var fields = FieldsOf(d);
        var copy = input.DeepClone().AsObject();
        copy.Remove("id");
        copy.Remove("version");
        foreach (var f in fields.Where(f => !string.IsNullOrEmpty(f.Formula))) copy.Remove(f.Name);
        var data = RecordBinder.Normalize(fields, copy);
        if (!string.IsNullOrWhiteSpace(d.Validation) && !Expressions.EvaluateBool(d.Validation, RecordBinder.Variables(fields, data)))
            throw new ValidationException(string.IsNullOrWhiteSpace(d.ValidationMessage) ? "The record does not meet the validation rule." : d.ValidationMessage);
        var r = id is null ? null : await db.Set<DynamicRecord>().FirstOrDefaultAsync(x => x.Id == id && x.EntityKey == key, ct) ?? throw new NotFoundException("Record was not found.");
        if (r is null) db.Add(r = new DynamicRecord { EntityKey = key });
        r.Data = data.ToJsonString();
        await db.SaveChangesAsync(ct);
        return ToJson(r);
    }

    public async Task DeleteAsync(string key, Guid id, CancellationToken ct = default)
    {
        ctx.Require($"custom.{key}.delete");
        var r = await db.Set<DynamicRecord>().FirstOrDefaultAsync(x => x.Id == id && x.EntityKey == key, ct) ?? throw new NotFoundException("Record was not found.");
        db.Remove(r);
        await db.SaveChangesAsync(ct);
    }
}
