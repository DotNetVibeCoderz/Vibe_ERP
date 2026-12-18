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
    /// <summary>
    /// Field name → condition. Text matches on "contains"; "=x" is exact and "=" alone means empty. Numbers and dates also take "&gt;5", "&gt;=5",
    /// "&lt;5", "&lt;=5" and ranges such as "1..5", "5.." or "..5". A reference takes an id or part of a code or name.
    /// Join conditions on one field with " &amp;&amp; ".
    /// </summary>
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
/// <summary>One group of a list. <paramref name="Filter"/> is the condition that selects exactly its rows.</summary>
public sealed record ListGroup(object? Value, string Filter, int Count);
public sealed record LookupItem(Guid Id, string Code, string Name);

/// <summary>Generic list, read and write for every registered type.</summary>
public sealed class EntityService(ErpDbContext db, ErpContext ctx, TypeRegistry types, RecordBinder binder, NumberingService numbers, IServiceProvider sp)
{
    private static readonly MethodInfo ProjectMethod = typeof(EntityService).GetMethod(nameof(ProjectCoreAsync), BindingFlags.NonPublic | BindingFlags.Instance)!;
    private static readonly MethodInfo GroupMethod = typeof(EntityService).GetMethod(nameof(GroupCoreAsync), BindingFlags.NonPublic | BindingFlags.Instance)!;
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
        var query = await FilterAsync<T>(type, q, e, ct);
        int? total = q.WithTotal ? await query.CountAsync(ct) : null;

        if (q.Cursor is { } cursor) query = query.Where(x => x.Id < cursor).OrderByDescending(x => x.Id);
        else if (q.Sort is { } sort)
        {
            var f = Column(type, sort);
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

    /// <summary>A field the caller may see. Sorting or grouping by a hidden field would reveal its values.</summary>
    private FieldDescriptor Column(ErpTypeDescriptor type, string name)
    {
        var f = Array.Find(type.Fields, x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? throw new ValidationException($"Unknown field '{name}'.");
        if (f.Meta.Permission is { } p) ctx.Require(p);
        return f;
    }

    private async Task<IQueryable<T>> FilterAsync<T>(ErpTypeDescriptor type, ListQuery q, ParameterExpression e, CancellationToken ct) where T : AuditableEntity
    {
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
            if (string.IsNullOrWhiteSpace(value)) continue;
            var f = Column(type, name);
            foreach (var part in value.Split(" && ", StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                query = query.Where(Expression.Lambda<Func<T, bool>>(await MatchAsync(Expression.Property(e, f.Property), f, part, ct), e));
        }
        if (type.IsDocument && (q.From ?? q.To) is not null)
        {
            var date = Expression.Property(e, nameof(Document.Date));
            if (q.From is { } from) query = query.Where(Expression.Lambda<Func<T, bool>>(Expression.GreaterThanOrEqual(date, Expression.Constant(from)), e));
            if (q.To is { } to) query = query.Where(Expression.Lambda<Func<T, bool>>(Expression.LessThanOrEqual(date, Expression.Constant(to)), e));
        }
        return query;
    }

    private static Expression Box(Expression x) => Expression.Convert(x, typeof(object));

    private static Expression Contains(Expression text, Expression term) =>
        Expression.AndAlso(Expression.NotEqual(text, Expression.Constant(null, typeof(string))),
            Expression.Call(Expression.Call(text, nameof(string.ToLower), null), nameof(string.Contains), null, term));

    private async Task<Expression> MatchAsync(Expression member, FieldDescriptor f, string value, CancellationToken ct)
    {
        var t = Nullable.GetUnderlyingType(member.Type) ?? member.Type;
        var nullable = !member.Type.IsValueType || t != member.Type;
        var none = Expression.Constant(null, nullable ? member.Type : typeof(object));
        if (value == "=") return !nullable ? Expression.Constant(false) : t == typeof(string) ? Expression.OrElse(Expression.Equal(member, none), Expression.Equal(member, Expression.Constant(""))) : Expression.Equal(member, none);
        if (t == typeof(string)) return value[0] == '=' ? Expression.Equal(member, Expression.Constant(value[1..])) : Contains(member, Expression.Constant(value.ToLowerInvariant()));
        if (f.Kind == FieldKind.Reference && !Guid.TryParse(value.TrimStart('='), out _))
        {
            var ids = (await LookupAsync(f.Meta.Ref!, value, 500, ct)).Select(x => x.Id).ToArray();
            var inside = Expression.Call(typeof(Enumerable), nameof(Enumerable.Contains), [typeof(Guid)], Expression.Constant(ids), nullable ? Expression.Property(member, "Value") : member);
            return nullable ? Expression.AndAlso(Expression.NotEqual(member, none), inside) : inside;
        }

        object Parse(string text, bool end = false) =>
            t.IsEnum ? Enum.Parse(t, text, true)
            : t == typeof(Guid) ? Guid.Parse(text)
            : t == typeof(DateOnly) ? DateOnly.Parse(text, CultureInfo.InvariantCulture)
            : t == typeof(DateTime) ? ErpClock.ToUtc(DateOnly.Parse(text, CultureInfo.InvariantCulture).AddDays(end ? 1 : 0).ToDateTime(default), ctx.TimeZone) // whole days of the company
            : Convert.ChangeType(text, t, CultureInfo.InvariantCulture);
        Expression Compare(ExpressionType op, object v) => Expression.MakeBinary(op, member, Expression.Constant(v, member.Type));
        try
        {
            var day = t == typeof(DateTime);
            Expression From(string x) => Compare(ExpressionType.GreaterThanOrEqual, Parse(x));
            Expression To(string x) => Compare(day ? ExpressionType.LessThan : ExpressionType.LessThanOrEqual, Parse(x, true));
            if (f.Kind is FieldKind.Integer or FieldKind.Decimal or FieldKind.Date or FieldKind.DateTime)
            {
                if (value.Split("..") is [var low, var high] && (low.Length | high.Length) > 0) return low.Length == 0 ? To(high) : high.Length == 0 ? From(low) : Expression.AndAlso(From(low), To(high));
                if (value.StartsWith(">=")) return From(value[2..]);
                if (value.StartsWith("<=")) return To(value[2..]);
                if (value[0] == '>') return Compare(day ? ExpressionType.GreaterThanOrEqual : ExpressionType.GreaterThan, Parse(value[1..], true));
                if (value[0] == '<') return Compare(ExpressionType.LessThan, Parse(value[1..]));
            }
            value = value.TrimStart('=');
            return day ? Expression.AndAlso(From(value), To(value)) : Compare(ExpressionType.Equal, Parse(value));
        }
        catch (Exception e) when (e is FormatException or ArgumentException or InvalidCastException or OverflowException) { throw new ValidationException($"Filter value '{value}' is not valid for '{f.Meta.Label}'."); }
    }

    /// <summary>Counts the rows per value of one field; dates are grouped per month. At most 500 groups, in order of value.</summary>
    public Task<List<ListGroup>> GroupAsync(string key, string by, ListQuery q, CancellationToken ct = default)
    {
        var type = types.Get(key);
        ctx.Require(type.Permission("read"));
        var f = Column(type, by);
        if (f.Kind == FieldKind.DateTime) throw new ValidationException($"A list cannot be grouped by '{f.Meta.Label}'.");
        var value = f.Kind == FieldKind.Date ? typeof(int?) : f.Property.PropertyType;
        return (Task<List<ListGroup>>)GroupMethod.MakeGenericMethod(type.ClrType, value).Invoke(this, [type, f, q, ct])!;
    }

    private async Task<List<ListGroup>> GroupCoreAsync<T, TValue>(ErpTypeDescriptor type, FieldDescriptor f, ListQuery q, CancellationToken ct) where T : AuditableEntity
    {
        var e = Expression.Parameter(typeof(T), "e");
        var query = await FilterAsync<T>(type, q, e, ct);
        Expression member = Expression.Property(e, f.Property);
        if (f.Kind == FieldKind.Date)
        {
            var optional = member.Type != typeof(DateOnly);
            var date = optional ? Expression.Property(member, "Value") : member;
            Expression month = Expression.Convert(Expression.Add(Expression.Multiply(Expression.Property(date, "Year"), Expression.Constant(100)), Expression.Property(date, "Month")), typeof(int?));
            member = optional ? Expression.Condition(Expression.Equal(member, Expression.Constant(null, member.Type)), Expression.Constant(null, typeof(int?)), month) : month;
        }
        var rows = await query.GroupBy(Expression.Lambda<Func<T, TValue>>(member, e)).Select(g => new { g.Key, Count = g.Count() }).OrderBy(g => g.Key).Take(500).ToListAsync(ct);
        return [.. rows.Select(r =>
        {
            if (r.Key is null or "") return new ListGroup(null, "=", r.Count);
            if (f.Kind != FieldKind.Date) return new ListGroup(r.Key, "=" + Convert.ToString(r.Key, CultureInfo.InvariantCulture), r.Count);
            var first = new DateOnly((int)(object)r.Key / 100, (int)(object)r.Key % 100, 1);
            return new ListGroup(first, $"{first:yyyy-MM-dd}..{first.AddMonths(1).AddDays(-1):yyyy-MM-dd}", r.Count);
        }).GroupBy(g => g.Filter).Select(g => g.First() with { Count = g.Sum(x => x.Count) })]; // null and "" are one group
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
                input["code"] = await numbers.NextAsync(type.Key, type.Meta.Prefix, ctx.Today, ct);
            await WriteAsync(type, entity, input, id is null, ct);
            Publish(type, entity, id is null ? "created" : "updated");
            await SaveUniqueAsync(ct);
        }, ct);
        return binder.ToJson(type, entity);
    }

    private void Publish(ErpTypeDescriptor type, AuditableEntity e, string verb) =>
        db.Publish($"{type.Key}.{verb}", new RecordEvent(type.Key, e.Id, (e as MasterEntity)?.Code ?? "", (e as MasterEntity)?.Name ?? "", ctx.UserName));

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
        e.Message.Contains("UNIQUE", StringComparison.OrdinalIgnoreCase) || e.Message.Contains("duplicate key", StringComparison.OrdinalIgnoreCase)
        || e.Message.Contains("Duplicate entry", StringComparison.OrdinalIgnoreCase); // MySQL and MariaDB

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
        var entity = (MasterEntity)await LoadAsync(type, id, ct);
        entity.Active = false;
        Publish(type, entity, "deactivated");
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
