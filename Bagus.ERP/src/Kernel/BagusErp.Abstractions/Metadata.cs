using System.Collections.Frozen;
using System.Reflection;
using System.Text.Json;

namespace BagusErp.Abstractions;

/// <summary>Registers an entity: table, REST API, permissions, list and form are derived from it.</summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class ErpTypeAttribute(string key, string title) : Attribute
{
    public string Key { get; } = key;
    public string Title { get; } = title;
    /// <summary>Document number prefix.</summary>
    public string Prefix { get; init; } = "DOC";
    /// <summary>Only the system writes this type.</summary>
    public bool ReadOnly { get; init; }
    public string Icon { get; init; } = "Article";
    /// <summary>Hide from the generated menu.</summary>
    public bool Hidden { get; init; }
}

[AttributeUsage(AttributeTargets.Property)]
public sealed class FieldAttribute(string label) : Attribute
{
    public string Label { get; } = label;
    public int Order { get; init; }
    public bool List { get; init; }
    public bool Required { get; init; }
    public bool ReadOnly { get; init; }
    public bool Multiline { get; init; }
    public bool Hidden { get; init; }
    /// <summary>Key of the referenced type.</summary>
    public string? Ref { get; init; }
    /// <summary>The reference stores the code instead of the id.</summary>
    public bool RefByCode { get; init; }
    /// <summary>Permission needed to see or write this field.</summary>
    public string? Permission { get; init; }
}

public enum FieldKind { Text, Bool, Integer, Decimal, Date, DateTime, Reference, Choice }

public sealed class FieldDescriptor
{
    public FieldDescriptor(PropertyInfo property, FieldAttribute meta)
    {
        Property = property;
        Meta = meta;
        Name = JsonNamingPolicy.CamelCase.ConvertName(property.Name);
        var t = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
        Kind = meta.Ref is not null ? FieldKind.Reference
            : t.IsEnum ? FieldKind.Choice
            : t == typeof(bool) ? FieldKind.Bool
            : t == typeof(int) ? FieldKind.Integer
            : t == typeof(decimal) ? FieldKind.Decimal
            : t == typeof(DateOnly) ? FieldKind.Date
            : t == typeof(DateTime) ? FieldKind.DateTime
            : FieldKind.Text;
        Choices = t.IsEnum ? Enum.GetNames(t) : [];
    }

    public PropertyInfo Property { get; }
    public FieldAttribute Meta { get; }
    public string Name { get; }
    public FieldKind Kind { get; }
    public string[] Choices { get; }
}

public sealed class ErpTypeDescriptor
{
    public ErpTypeDescriptor(Type clrType, ErpTypeAttribute meta, string module)
    {
        ClrType = clrType;
        Meta = meta;
        Module = module;
        Fields = Describe(clrType);
        LinesProperty = clrType.GetProperty("Lines");
        if (LinesProperty is not null)
        {
            LineType = LinesProperty.PropertyType.GetGenericArguments()[0];
            LineFields = Describe(LineType);
        }
    }

    public string Key => Meta.Key;
    public string Module { get; }
    public Type ClrType { get; }
    public ErpTypeAttribute Meta { get; }
    public bool IsDocument => typeof(Document).IsAssignableFrom(ClrType);
    public FieldDescriptor[] Fields { get; }
    public PropertyInfo? LinesProperty { get; }
    public Type? LineType { get; }
    public FieldDescriptor[] LineFields { get; } = [];
    public string Permission(string action) => $"{Module}.{Key}.{action}";

    private static FieldDescriptor[] Describe(Type type) =>
        [.. type.GetProperties()
            .Select(p => (p, a: p.GetCustomAttribute<FieldAttribute>()))
            .Where(x => x.a is not null)
            .Select(x => new FieldDescriptor(x.p, x.a!))
            .OrderBy(f => f.Meta.Order)];
}

public sealed class TypeRegistry
{
    private readonly FrozenDictionary<string, ErpTypeDescriptor> _byKey;
    private readonly FrozenDictionary<Type, ErpTypeDescriptor> _byType;

    public TypeRegistry(IEnumerable<(Assembly Assembly, string Module)> sources)
    {
        var all = sources.SelectMany(s => s.Assembly.GetTypes()
            .Select(t => (t, a: t.GetCustomAttribute<ErpTypeAttribute>()))
            .Where(x => x.a is not null && !x.t.IsAbstract)
            .Select(x => new ErpTypeDescriptor(x.t, x.a!, s.Module))).ToArray();
        All = all;
        _byKey = all.ToFrozenDictionary(d => d.Key, StringComparer.OrdinalIgnoreCase);
        _byType = all.ToFrozenDictionary(d => d.ClrType);
    }

    public IReadOnlyList<ErpTypeDescriptor> All { get; }
    public ErpTypeDescriptor? Find(string key) => _byKey.GetValueOrDefault(key);
    public ErpTypeDescriptor Get(string key) => Find(key) ?? throw new NotFoundException($"Unknown type '{key}'.");
    public ErpTypeDescriptor Get(Type type) => _byType[type];
}
