using System.Collections;
using System.Text.Json;
using BagusErp.Abstractions;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Documents;
using BagusErp.Kernel.Metadata;
using BagusErp.Kernel.Platform;
using Microsoft.EntityFrameworkCore;

namespace BagusErp.Kernel.Reporting;

public sealed record ReportFilter(string Field, string Op, string Value);
public sealed record ReportMeasure(string Field, string Function, string? Label = null);
public sealed record ReportFormula(string Name, string Expression);

/// <param name="Source">Type key, or "key.lines" for one row per line.</param>
public sealed record ReportSpec(string Source, string[] Columns, ReportFilter[] Filters, string[] GroupBy, ReportMeasure[] Measures, ReportFormula[] Formulas, string? Sort = null, bool Desc = false);

public sealed record WidgetSpec(Guid ReportId, string Title, ChartKind Chart, string? Part = null);

/// <summary>Runs user-designed reports over the registered types, with the same permissions as the screens.</summary>
public sealed class ReportEngine(ErpDbContext db, ErpContext ctx, TypeRegistry types, EntityService entities)
{
    private const int MaxRows = 20_000;

    public IEnumerable<(string Key, string Title)> Sources() => types.All.Where(t => ctx.Can(t.Permission("read")))
        .SelectMany(t => t.LinesProperty is null ? [(t.Key, t.Meta.Title)] : new[] { (t.Key, t.Meta.Title), (t.Key + ".lines", t.Meta.Title + " · lines") });

    public FieldDescriptor[] FieldsOf(string source)
    {
        var type = types.Get(source.Replace(".lines", ""));
        return source.EndsWith(".lines") ? [.. type.Fields, .. type.LineFields.Where(f => !f.Meta.Hidden && type.Fields.All(h => h.Name != f.Name))] : type.Fields;
    }

    public async Task<TableModel> RunAsync(string title, ReportSpec spec, DateOnly? from = null, DateOnly? to = null, CancellationToken ct = default)
    {
        var type = types.Get(spec.Source.Replace(".lines", ""));
        ctx.Require(type.Permission("read"));
        var fields = FieldsOf(spec.Source).Where(f => f.Meta.Permission is null || ctx.Can(f.Meta.Permission)).ToDictionary(f => f.Name, StringComparer.OrdinalIgnoreCase);
        var rows = await LoadAsync(type, spec.Source.EndsWith(".lines"), fields.Values, from, to, ct);

        foreach (var f in spec.Formulas)
            foreach (var r in rows) r[f.Name] = Expressions.Evaluate(f.Expression, r);
        foreach (var f in spec.Filters) rows = rows.Where(r => Passes(r, f)).ToList();

        TableColumn Column(string name) => fields.TryGetValue(name, out var d) ? new(name, d.Meta.Label, d.Kind is FieldKind.Decimal or FieldKind.Integer)
            : spec.Formulas.Any(x => x.Name == name) ? new(name, name, true) : throw new ValidationException($"Unknown field '{name}'.");

        TableColumn[] columns; List<object?[]> data;
        if (spec.GroupBy.Length > 0 || spec.Measures.Length > 0)
        {
            columns = [.. spec.GroupBy.Select(Column), .. spec.Measures.Select(m => new TableColumn($"{m.Function}_{m.Field}", m.Label ?? (m.Function == "count" ? "Count" : $"{m.Function} {Column(m.Field).Label}"), true))];
            data = rows.GroupBy(r => new GroupKey([.. spec.GroupBy.Select(g => r.GetValueOrDefault(g))]))
                .Select(g => (object?[])[.. g.Key.Values, .. spec.Measures.Select(m => (object?)Measure(g, m))]).ToList();
        }
        else
        {
            columns = [.. spec.Columns.Select(Column)];
            data = rows.Select(r => spec.Columns.Select(c => r.GetValueOrDefault(c)).ToArray()).ToList();
        }
        if (spec.Sort is { Length: > 0 } sort && Array.FindIndex(columns, c => c.Name.Equals(sort, StringComparison.OrdinalIgnoreCase)) is >= 0 and var i)
            data = [.. spec.Desc ? data.OrderByDescending(r => r[i], Comparer<object?>.Create(Compare)) : data.OrderBy(r => r[i], Comparer<object?>.Create(Compare))];
        return new TableModel(title, columns, data);
    }

    private sealed record GroupKey(object?[] Values)
    {
        public bool Equals(GroupKey? o) => o is not null && Values.SequenceEqual(o.Values);
        public override int GetHashCode() { var h = new HashCode(); foreach (var v in Values) h.Add(v); return h.ToHashCode(); }
    }

    private static int Compare(object? a, object? b) => a is null ? (b is null ? 0 : -1) : b is null ? 1 : a.GetType() == b.GetType() && a is IComparable c ? c.CompareTo(b) : string.CompareOrdinal(a.ToString(), b.ToString());

    private static decimal Measure(IEnumerable<Dictionary<string, object?>> rows, ReportMeasure m)
    {
        if (m.Function == "count") return rows.Count();
        var v = rows.Select(r => Expressions.ToNumber(r.GetValueOrDefault(m.Field)));
        return m.Function switch { "sum" => v.Sum(), "avg" => Money.Round(v.Average()), "min" => v.Min(), "max" => v.Max(), _ => throw new ValidationException($"Unknown function '{m.Function}'.") };
    }

    private static bool Passes(Dictionary<string, object?> row, ReportFilter f)
    {
        var v = row.TryGetValue(f.Field, out var x) ? x : throw new ValidationException($"Unknown field '{f.Field}'.");
        if (f.Op == "contains") return v?.ToString()?.Contains(f.Value, StringComparison.OrdinalIgnoreCase) == true;
        var c = v switch
        {
            null => string.IsNullOrEmpty(f.Value) ? 0 : -1,
            decimal or int => Expressions.ToNumber(v).CompareTo(Expressions.ToNumber(f.Value)),
            bool b => b.CompareTo(f.Value.Equals("true", StringComparison.OrdinalIgnoreCase)),
            DateOnly d => string.CompareOrdinal(d.ToString("yyyy-MM-dd"), f.Value),
            _ => string.Compare(v.ToString(), f.Value, StringComparison.OrdinalIgnoreCase)
        };
        return f.Op switch { "=" => c == 0, "!=" => c != 0, ">" => c > 0, ">=" => c >= 0, "<" => c < 0, "<=" => c <= 0, _ => throw new ValidationException($"Unknown operator '{f.Op}'.") };
    }

    private async Task<List<Dictionary<string, object?>>> LoadAsync(ErpTypeDescriptor type, bool lines, IEnumerable<FieldDescriptor> fields, DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        var header = fields.Where(type.Fields.Contains).ToArray();
        var found = await entities.ProjectAsync(type, header, new ListQuery { Take = MaxRows + 1, From = from, To = to }, ct);
        if (found.Items.Count > MaxRows) throw new BusinessRuleException($"The report reads more than {MaxRows:N0} records. Narrow the period.");
        var rows = found.Items.Select(r => new Dictionary<string, object?>(r, StringComparer.OrdinalIgnoreCase)).ToList();
        if (lines)
        {
            var lineFields = fields.Except(header).ToArray();
            var result = new List<Dictionary<string, object?>>();
            foreach (var chunk in rows.Chunk(200))
            {
                var byId = chunk.ToDictionary(r => (Guid)r["id"]!);
                foreach (var e in await LoadManyAsync(type, [.. byId.Keys], ct))
                    foreach (var l in ((IEnumerable)type.LinesProperty!.GetValue(e)!).Cast<DocumentLine>())
                    {
                        var row = new Dictionary<string, object?>(byId[e.Id], StringComparer.OrdinalIgnoreCase);
                        foreach (var f in lineFields) row[f.Name] = f.Property.GetValue(l);
                        result.Add(row);
                    }
            }
            rows = result;
        }
        foreach (var f in fields)
        {
            if (f.Meta.Ref is { } key && !f.Meta.RefByCode)
            {
                var map = await entities.ResolveAsync(key, [.. rows.Select(r => r[f.Name]).OfType<Guid>().Distinct()], ct);
                foreach (var r in rows) r[f.Name] = r[f.Name] is Guid id && map.TryGetValue(id, out var x) ? x.Name : null;
            }
            else if (f.Kind == FieldKind.Choice) foreach (var r in rows) r[f.Name] = r[f.Name]?.ToString();
        }
        return rows;
    }

    private Task<List<AuditableEntity>> LoadManyAsync(ErpTypeDescriptor type, Guid[] ids, CancellationToken ct) =>
        (Task<List<AuditableEntity>>)typeof(ReportEngine).GetMethod(nameof(LoadManyCoreAsync), System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .MakeGenericMethod(type.ClrType).Invoke(this, [ids, ct])!;

    private async Task<List<AuditableEntity>> LoadManyCoreAsync<T>(Guid[] ids, CancellationToken ct) where T : AuditableEntity =>
        [.. await db.Set<T>().AsNoTracking().Where(x => ids.Contains(x.Id)).ToListAsync(ct)];

    // Saved definitions

    public Task<List<ReportDefinition>> SavedAsync(CancellationToken ct = default) => db.Set<ReportDefinition>().AsNoTracking().OrderBy(r => r.Name).ToListAsync(ct);

    public async Task<Guid> SaveAsync(Guid? id, string name, ReportSpec spec, CancellationToken ct = default)
    {
        ctx.Require("platform.reports.update");
        if (string.IsNullOrWhiteSpace(name)) throw new ValidationException("Name is required.");
        types.Get(spec.Source.Replace(".lines", ""));
        var r = id is null ? null : await db.Set<ReportDefinition>().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (r is null) db.Add(r = new ReportDefinition());
        (r.Name, r.Spec) = (name.Trim(), JsonSerializer.Serialize(spec, RecordBinder.Json));
        await db.SaveChangesAsync(ct);
        return r.Id;
    }

    /// <summary>Saved reports whose data source the caller may read.</summary>
    public async Task<HashSet<Guid>> ReadableAsync(CancellationToken ct = default) => [.. (await db.Set<ReportDefinition>().AsNoTracking().ToListAsync(ct))
        .Where(r => ctx.Can(types.Get(JsonSerializer.Deserialize<ReportSpec>(r.Spec, RecordBinder.Json)!.Source.Replace(".lines", "")).Permission("read"))).Select(r => r.Id)];

    public async Task<TableModel> RunSavedAsync(Guid id, DateOnly? from, DateOnly? to, CancellationToken ct = default)
    {
        var r = await db.Set<ReportDefinition>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Report was not found.");
        return await RunAsync(r.Name, JsonSerializer.Deserialize<ReportSpec>(r.Spec, RecordBinder.Json)!, from, to, ct);
    }
}

/// <summary>Built-in and user-built dashboards behind one model.</summary>
public sealed class DashboardService(ErpDbContext db, ErpContext ctx, IEnumerable<IDashboardProvider> providers, ReportEngine reports, ErpCache cache, UiRegistry ui)
{
    public async Task<List<(string Key, string Title)>> ListAsync(CancellationToken ct = default)
    {
        var list = providers.Where(p => ctx.Can(p.Permission)).OrderBy(p => p.Order).Select(p => (p.Key, p.Title)).ToList();
        var saved = await db.Set<DashboardDefinition>().AsNoTracking().OrderBy(d => d.Name).ToListAsync(ct);
        if (saved.Count == 0) return list;
        // A saved dashboard is listed when the caller may read the data of at least one widget.
        var readable = await reports.ReadableAsync(ct);
        var parts = ui.Parts(ctx).Select(p => p.Key).ToHashSet();
        list.AddRange(saved.Where(d => Widgets(d).Any(w => w.Part is { } part ? parts.Contains(part) : readable.Contains(w.ReportId))).Select(d => (d.Id.ToString(), d.Name)));
        return list;
    }

    private static WidgetSpec[] Widgets(DashboardDefinition d) => JsonSerializer.Deserialize<WidgetSpec[]>(d.Widgets, RecordBinder.Json)!;

    /// <summary>Dashboards may be up to a minute old when a cache is configured. The key includes the caller's rights.</summary>
    public Task<DashboardModel> BuildAsync(string key, DateOnly from, DateOnly to, CancellationToken ct = default) =>
        cache.GetAsync(ctx, $"dashboard:{key}:{from:yyyyMMdd}:{to:yyyyMMdd}:{ctx.CompanyId:N}:{ctx.BranchId:N}:{string.Join(',', ctx.RoleIds.Order())}:{System.Globalization.CultureInfo.CurrentCulture.Name}", [], TimeSpan.FromMinutes(1), () => ComputeAsync(key, from, to, ct), ct);

    private async Task<DashboardModel> ComputeAsync(string key, DateOnly from, DateOnly to, CancellationToken ct)
    {
        if (to < from) throw new ValidationException("The end date is before the start date.");
        if (providers.FirstOrDefault(p => p.Key == key) is { } p) { ctx.Require(p.Permission); return await p.BuildAsync(from, to, ct); }
        var d = Guid.TryParse(key, out var id) ? await db.Set<DashboardDefinition>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct) : null;
        if (d is null) throw new NotFoundException("Dashboard was not found.");
        var kpis = new List<Kpi>(); var charts = new List<ChartModel>(); var tables = new List<TableModel>();
        var readable = await reports.ReadableAsync(ct);
        var parts = ui.Parts(ctx).Select(p => p.Key).ToHashSet();
        foreach (var w in Widgets(d).Where(w => w.Part is null && readable.Contains(w.ReportId)))
        {
            var t = await reports.RunSavedAsync(w.ReportId, from, to, ct);
            t = t with { Title = w.Title };
            var measures = t.Columns.Select((c, i) => (c, i)).Where(x => x.c.Numeric).ToArray();
            if (measures.Length == 0) { tables.Add(t); continue; }
            if (t.Columns.Length == measures.Length) { kpis.AddRange(measures.Select(m => new Kpi(w.Title, t.Rows.Sum(r => Expressions.ToNumber(r[m.i]))))); continue; }
            var top = t.Rows.Take(12).ToArray();
            charts.Add(new ChartModel(w.Title, w.Chart, [.. top.Select(r => r[0]?.ToString() ?? "–")], [.. measures.Select(m => new ChartSeries(m.c.Label, [.. top.Select(r => Expressions.ToNumber(r[m.i]))]))]));
        }
        return new DashboardModel(d.Name, from, to, [.. kpis], [.. charts], [.. tables]) { Parts = [.. Widgets(d).Where(w => w.Part is not null && parts.Contains(w.Part)).Select(w => new DashboardPart(w.Part!, w.Title))] };
    }

    public async Task<Guid> SaveAsync(Guid? id, string name, WidgetSpec[] widgets, CancellationToken ct = default)
    {
        ctx.Require("platform.reports.update");
        if (string.IsNullOrWhiteSpace(name) || widgets.Length == 0) throw new ValidationException("Give a name and at least one widget.");
        foreach (var w in widgets) if (w.Part is { } part && ui.Parts(ctx).All(p => p.Key != part)) throw new ValidationException($"Unknown web part '{part}'.");
        var d = id is null ? null : await db.Set<DashboardDefinition>().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (d is null) db.Add(d = new DashboardDefinition());
        (d.Name, d.Widgets) = (name.Trim(), JsonSerializer.Serialize(widgets, RecordBinder.Json));
        await db.SaveChangesAsync(ct);
        return d.Id;
    }
}
