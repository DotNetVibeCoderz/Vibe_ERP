using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using BagusErp.Abstractions;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Metadata;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BagusErp.Kernel.Documents;

public sealed record ListQuery
{
    public string? Search { get; init; }
    /// <summary>Field name → value. Text matches on "contains", everything else on equality.</summary>
    public IReadOnlyDictionary<string, string>? Filters { get; init; }
    public DateOnly? From { get; init; }
    public DateOnly? To { get; init; }
    public string? Sort { get; init; }
    public bool Desc { get; init; }
    public int Skip { get; init; }
    public int Take { get; init; } = 50;
    /// <summary>Id of the last row of the previous page. Newest first; cannot be combined with Sort.</summary>
    public Guid? Cursor { get; init; }
    public bool WithTotal { get; init; }
}

public sealed record ListResult(List<Dictionary<string, object?>> Items, int? Total, Guid? NextCursor);
public sealed record LookupItem(Guid Id, string Code, string Name);

/// <summary>Generic list, read and write for every registered type.</summary>
public sealed class EntityService(ErpDbContext db, ErpContext ctx, TypeRegistry types, RecordBinder binder, NumberingService numbers, IServiceProvider sp)
{
    private static readonly MethodInfo ProjectMethod = typeof(EntityService).GetMethod(nameof(ProjectCoreAsync), BindingFlags.NonPublic | BindingFlags.Instance)!;
    private static readonly MethodInfo LookupAllMethod = typeof(EntityService).GetMethod(nameof(LookupAllCoreAsync), BindingFlags.NonPublic | BindingFlags.Instance)!;
    private static readonly MethodInfo LookupMethod = typeof(EntityService).GetMethod(nameof(LookupCoreAsync), BindingFlags.NonPublic | BindingFlags.Instance)!;

    public Task<ListResult> ListAsync(string key, ListQuery q, CancellationToken ct = default)
    {
        var type = types.Get(key);
        return ProjectAsync(type, [.. type.Fields.Where(f => f.Meta.List)], q with { Take = Math.Clamp(q.Take, 1, 500) }, ct);
    }

    public Task<ListResult> ProjectAsync(ErpTypeDescriptor type, FieldDescriptor[] fields, ListQuery q, CancellationToken ct = default)
    {
        ctx.Require(type.Permission("read"));
        fields = [.. fields.Where(f => f.Meta.Permission is null || ctx.Can(f.Meta.Permission))];
        return (Task<ListResult>)ProjectMethod.MakeGenericMethod(type.ClrType).Invoke(this, [type, fields, q, ct])!;
    }

    private async Task<ListResult> ProjectCoreAsync<T>(ErpTypeDescriptor type, FieldDescriptor[] fields, ListQuery q, CancellationToken ct) where T : AuditableEntity
    {
        var e = Expression.Parameter(typeof(T), "e");
        IQueryable<T> query = db.Set<T>().AsNoTracking();
        if (!string.IsNullOrWhiteSpace(q.Search))
        {
            var term = Expression.Constant(q.Search.Trim().ToLowerInvariant());
            var any = type.Fields.Where(f => f.Kind == FieldKind.Text && (f.Meta.List || f.Meta.Order < 0) && f.Meta.Permission is null)
                .Select(f => Contains(Expression.Property(e, f.Property), term)).Aggregate((Expression?)null, (a, b) => a is null ? b : Expression.OrElse(a, b));
            if (any is not null) query = query.Where(Expression.Lambda<Func<T, bool>>(any, e));
        }
        foreach (var (name, value) in q.Filters ?? new Dictionary<string, string>())
        {
            var f = Array.Find(type.Fields, x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? throw new ValidationException($"Unknown field '{name}'.");
            if (f.Meta.Permission is { } p) ctx.Require(p);
            query = query.Where(Expression.Lambda<Func<T, bool>>(Match(Expression.Property(e, f.Property), f, value), e));
        }
        if (type.IsDocument && (q.From ?? q.To) is not null)
        {
            var date = Expression.Property(e, nameof(Document.Date));
            if (q.From is { } from) query = query.Where(Expression.Lambda<Func<T, bool>>(Expression.GreaterThanOrEqual(date, Expression.Constant(from)), e));
            if (q.To is { } to) query = query.Where(Expression.Lambda<Func<T, bool>>(Expression.LessThanOrEqual(date, Expression.Constant(to)), e));
        }
        int? total = q.WithTotal ? await query.CountAsync(ct) : null;

        if (q.Cursor is { } cursor) query = query.Where(x => x.Id < cursor).OrderByDescending(x => x.Id);
        else if (q.Sort is { } sort)
        {
            var f = Array.Find(type.Fields, x => x.Name.Equals(sort, StringComparison.OrdinalIgnoreCase)) ?? throw new ValidationException($"Unknown field '{sort}'.");
            var selector = Expression.Lambda(Expression.Property(e, f.Property), e);
            query = query.Provider.CreateQuery<T>(Expression.Call(typeof(Queryable), q.Desc ? "OrderByDescending" : "OrderBy", [typeof(T), f.Property.PropertyType], query.Expression, Expression.Quote(selector)));
            query = ((IOrderedQueryable<T>)query).ThenByDescending(x => x.Id);
        }
        else query = type.IsDocument ? query.OrderByDescending(x => x.Id) : query.OrderBy(x => ((MasterEntity)(object)x).Code);

        // Project to arrays so only the needed columns are read and lines are not loaded.
        var cells = new List<Expression> { Box(Expression.Property(e, nameof(Entity.Id))), Expression.Property(e, nameof(AuditableEntity.CustomData)) };
        cells.AddRange(fields.Select(f => Box(Expression.Property(e, f.Property))));
        var rows = await query.Skip(q.Skip).Take(q.Take).Select(Expression.Lambda<Func<T, object?[]>>(Expression.NewArrayInit(typeof(object), cells), e)).ToListAsync(ct);

        var items = rows.Select(r =>
        {
            var d = new Dictionary<string, object?>(fields.Length + 2) { ["id"] = r[0] };
            for (var i = 0; i < fields.Length; i++) d[fields[i].Name] = r[i + 2];
            if (r[1] is string custom) d["custom"] = JsonNode.Parse(custom);
            return d;
        }).ToList();
        return new ListResult(items, total, q.Sort is null && type.IsDocument && rows.Count == q.Take ? (Guid)rows[^1][0]! : null);
    }

    private static Expression Box(Expression x) => Expression.Convert(x, typeof(object));

    private static Expression Contains(Expression text, Expression term) =>
        Expression.AndAlso(Expression.NotEqual(text, Expression.Constant(null, typeof(string))),
            Expression.Call(Expression.Call(text, nameof(string.ToLower), null), nameof(string.Contains), null, term));

    private static Expression Match(Expression member, FieldDescriptor f, string value)
    {
        if (f.Kind == FieldKind.Text) return Contains(member, Expression.Constant(value.ToLowerInvariant()));
        var t = Nullable.GetUnderlyingType(member.Type) ?? member.Type;
        try
        {
            object v = t == typeof(string) ? value
                : t.IsEnum ? Enum.Parse(t, value, true)
                : t == typeof(Guid) ? Guid.Parse(value)
                : t == typeof(DateOnly) ? DateOnly.Parse(value, CultureInfo.InvariantCulture)
                : Convert.ChangeType(value, t, CultureInfo.InvariantCulture);
            return Expression.Equal(member, Expression.Constant(v, member.Type));
        }
        catch (Exception e) when (e is FormatException or ArgumentException or InvalidCastException or OverflowException) { throw new ValidationException($"Filter value '{value}' is not valid for '{f.Meta.Label}'."); }
    }

    public async Task<AuditableEntity> LoadAsync(ErpTypeDescriptor type, Guid id, CancellationToken ct = default) =>
        (AuditableEntity?)await db.FindAsync(type.ClrType, [id], ct) ?? throw new NotFoundException($"{type.Meta.Title} record was not found.");

    public async Task<JsonObject> GetAsync(string key, Guid id, CancellationToken ct = default)
    {
        var type = types.Get(key);
        ctx.Require(type.Permission("read"));
        return binder.ToJson(type, await LoadAsync(type, id, ct));
    }

    /// <summary>Creates or updates a master record. Documents go through <see cref="DocumentService"/>.</summary>
    public async Task<JsonObject> SaveAsync(string key, Guid? id, JsonObject input, int? version = null, CancellationToken ct = default)
    {
        var type = types.Get(key);
        if (type.IsDocument || type.Meta.ReadOnly) throw new BusinessRuleException($"{type.Meta.Title} cannot be edited directly.");
        ctx.Require(type.Permission(id is null ? "create" : "update"));
        var entity = id is null ? (AuditableEntity)Activator.CreateInstance(type.ClrType)! : await LoadAsync(type, id.Value, ct);
        CheckVersion(entity, version);
        await db.InTransactionAsync(async () =>
        {
            if (id is null && type.Meta.Prefix != "DOC" && string.IsNullOrWhiteSpace(input["code"]?.ToString()))
                input["code"] = await numbers.NextAsync(type.Key, type.Meta.Prefix, DateOnly.FromDateTime(DateTime.UtcNow), ct);
            await WriteAsync(type, entity, input, id is null, ct);
            await SaveUniqueAsync(ct);
        }, ct);
        return binder.ToJson(type, entity);
    }

    /// <summary>Binds and validates a record without saving it.</summary>
    internal async Task WriteAsync(ErpTypeDescriptor type, AuditableEntity entity, JsonObject input, bool isNew, CancellationToken ct)
    {
        await binder.ApplyAsync(type, entity, input, ct);
        foreach (var rule in sp.GetKeyedServices<IRecordRule>(type.ClrType)) await rule.CheckAsync(entity, ct);
        if (isNew) db.Add(entity);
    }

    internal async Task SaveUniqueAsync(CancellationToken ct)
    {
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { throw; }
        catch (DbUpdateException e) when (e.InnerException is not null && IsUniqueViolation(e.InnerException)) { throw new ConflictException("A record with the same code already exists."); }
    }

    private static bool IsUniqueViolation(Exception e) =>
        e.Message.Contains("UNIQUE", StringComparison.OrdinalIgnoreCase) || e.Message.Contains("duplicate key", StringComparison.OrdinalIgnoreCase);

    internal static void CheckVersion(AuditableEntity entity, int? version)
    {
        if (version is { } v && v != entity.Version) throw new ConflictException("The record was changed by someone else. Reload and try again.");
    }

    /// <summary>Master data may be referenced by old documents, so deleting only deactivates it.</summary>
    public async Task DeactivateAsync(string key, Guid id, CancellationToken ct = default)
    {
        var type = types.Get(key);
        if (type.IsDocument || type.Meta.ReadOnly) throw new BusinessRuleException("Documents cannot be deleted. Cancel them instead.");
        ctx.Require(type.Permission("delete"));
        ((MasterEntity)await LoadAsync(type, id, ct)).Active = false;
        await db.SaveChangesAsync(ct);
    }

    public Task<List<LookupItem>> LookupAsync(string key, string? search, int take = 20, CancellationToken ct = default) => LookupAsync(key, search, null, take, ct);

    /// <summary>Resolves ids to labels for lists and reports.</summary>
    public async Task<Dictionary<Guid, LookupItem>> ResolveAsync(string key, IReadOnlyCollection<Guid> ids, CancellationToken ct = default) =>
        ids.Count == 0 ? [] : (await LookupAsync(key, null, ids, int.MaxValue, ct)).ToDictionary(x => x.Id);

    /// <summary>Every record of a type, including inactive ones.</summary>
    internal Task<List<LookupItem>> LookupAllAsync(string key, CancellationToken ct) =>
        (Task<List<LookupItem>>)LookupAllMethod.MakeGenericMethod(types.Get(key).ClrType).Invoke(this, [ct])!;

    private Task<List<LookupItem>> LookupAllCoreAsync<T>(CancellationToken ct) where T : MasterEntity =>
        db.Set<T>().AsNoTracking().Select(x => new LookupItem(x.Id, x.Code, x.Name)).ToListAsync(ct);

    private Task<List<LookupItem>> LookupAsync(string key, string? search, IReadOnlyCollection<Guid>? ids, int take, CancellationToken ct)
    {
        if (!ctx.IsSystem && ctx.UserId == Guid.Empty) throw new ForbiddenException("Sign in first.");
        return (Task<List<LookupItem>>)LookupMethod.MakeGenericMethod(types.Get(key).ClrType).Invoke(this, [search, ids, take, ct])!;
    }

    private async Task<List<LookupItem>> LookupCoreAsync<T>(string? search, IReadOnlyCollection<Guid>? ids, int take, CancellationToken ct) where T : AuditableEntity
    {
        var query = db.Set<T>().AsNoTracking();
        if (ids is not null) query = query.Where(x => ids.Contains(x.Id));
        var term = search?.Trim().ToLowerInvariant();
        if (typeof(Document).IsAssignableFrom(typeof(T)))
        {
            if (!string.IsNullOrEmpty(term)) query = query.Where(x => ((Document)(object)x).DocNo.ToLower().Contains(term));
            return await query.OrderByDescending(x => x.Id).Take(take).Select(x => new LookupItem(x.Id, ((Document)(object)x).DocNo, ((Document)(object)x).DocNo)).ToListAsync(ct);
        }
        if (ids is null) query = query.Where(x => ((MasterEntity)(object)x).Active);
        if (!string.IsNullOrEmpty(term)) query = query.Where(x => ((MasterEntity)(object)x).Code.ToLower().Contains(term) || ((MasterEntity)(object)x).Name.ToLower().Contains(term));
        return await query.OrderBy(x => ((MasterEntity)(object)x).Code).Take(take).Select(x => new LookupItem(x.Id, ((MasterEntity)(object)x).Code, ((MasterEntity)(object)x).Name)).ToListAsync(ct);
    }
}
