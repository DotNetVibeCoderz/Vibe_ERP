using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using BagusErp.Abstractions;
using BagusErp.Kernel.Documents;
using BagusErp.Kernel.Localization;
using BagusErp.Kernel.Metadata;
using BagusErp.Kernel.Security;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.EntityFrameworkCore;
using MudBlazor;

namespace BagusErp.Web.Services;

/// <summary>
/// One per browser tab. Each operation gets its own DI scope and freshly resolved rights, so a circuit that stays open for hours holds no
/// DbContext and notices revoked access.
/// </summary>
public sealed class Ui(ErpScopeFactory scopes, AuthService auth, AuthenticationStateProvider state, TranslationStore texts, ISnackbar snackbar, NavigationManager nav, ILogger<Ui> log)
{
    private readonly Dictionary<Guid, LookupItem> _names = [];
    private Localizer _l = new(texts, new ErpContext());
    public ErpContext Ctx { get; private set; } = new();
    public bool Ready { get; private set; }

    public async Task<bool> InitAsync()
    {
        if (await ResolveAsync() is null) return false;
        Ready = true;
        return true;
    }

    private async Task<ErpContext?> ResolveAsync()
    {
        var found = await auth.ResolveAsync((await state.GetAuthenticationStateAsync()).User, "web");
        if (found is null) { nav.NavigateTo("/login", true); return null; }
        Ctx = found;
        _l = new Localizer(texts, found);
        return found;
    }

    public string T(string text) => _l[text];
    public string T(string text, params object[] args) => _l[text, args];
    public string Error(Exception e) => _l.Error(e);
    public bool Can(string permission) => Ctx.Can(permission);
    /// <summary>A customer or supplier in the portal: may use it and reads nothing of the inside.</summary>
    public bool Outside => Can(BagusErp.Composition.PortalService.Use) && !Can("sales.sales-invoices.read") && !Can("purchasing.purchase-orders.read");
    public void Notify(string text, Severity severity = Severity.Success) => snackbar.Add(text, severity);

    public async Task<T> Run<T>(Func<IServiceProvider, Task<T>> work)
    {
        var ctx = await ResolveAsync() ?? throw new ForbiddenException("Sign in first.");
        await using var scope = scopes.Create(ctx);
        return await work(scope.ServiceProvider);
    }

    /// <summary>Runs the work and shows a message when it fails. Returns false on failure.</summary>
    public async Task<bool> Try(Func<IServiceProvider, Task> work, string? success = null)
    {
        try
        {
            await Run(async sp => { await work(sp); return true; });
            if (success is not null) Notify(T(success));
            return true;
        }
        catch (Exception e) when (e is ErpException or DbUpdateConcurrencyException)
        {
            Notify(e is ErpException ? Error(e) : T("The record was changed by someone else. Reload and try again."), Severity.Error);
            return false;
        }
        catch (Exception e)
        {
            log.LogError(e, "UI operation failed");
            Notify(Error(e), Severity.Error);
            return false;
        }
    }

    // Reference names: loaded in batches per page instead of one query per cell.
    public LookupItem? Name(Guid id) => _names.GetValueOrDefault(id);
    public void Remember(LookupItem x) => _names[x.Id] = x;

    public async Task LoadNamesAsync(IServiceProvider sp, IEnumerable<(string Type, Guid Id)> ids)
    {
        foreach (var g in ids.Where(x => x.Id != Guid.Empty && !_names.ContainsKey(x.Id)).Distinct().GroupBy(x => x.Type))
            foreach (var (_, item) in await sp.GetRequiredService<EntityService>().ResolveAsync(g.Key, [.. g.Select(x => x.Id)])) _names[item.Id] = item;
    }

    public static IEnumerable<(string, Guid)> Refs(FieldDescriptor[] fields, JsonObject o) =>
        fields.Where(f => f.Meta is { Ref: not null, RefByCode: false }).Select(f => (f.Meta.Ref!, J.Id(o[f.Name]) ?? Guid.Empty));

    public string Show(FieldDescriptor f, object? v) => v switch
    {
        null or "" => "",
        Guid id => Name(id) is { } n ? (n.Code == n.Name ? n.Code : $"{n.Code} · {n.Name}") : "…",
        Enum e => T(e.ToString()),
        bool b => b ? "✓" : "",
        _ => Cell(v)
    };

    public string Cell(object? v) => v switch
    {
        null => "", decimal d => Number(d), int i => i.ToString("N0"), DateOnly d => d.ToString("dd MMM yyyy"), DateTime d => Time(d), bool b => b ? "✓" : "", Enum e => T(e.ToString()), _ => T(v.ToString()!)
    };

    public static string Number(decimal d) => d.ToString(decimal.Truncate(d) == d ? "N0" : "#,##0.####", CultureInfo.CurrentCulture);
    /// <summary>Times are stored in UTC and shown in the company's time zone.</summary>
    public string Time(DateTime utc) => ErpClock.Show(utc, Ctx.TimeZone);
    public static string Short(decimal v)
    {
        var id = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "id";
        var a = Math.Abs(v);
        return a >= 1_000_000_000 ? (v / 1_000_000_000).ToString("N2") + (id ? " M" : " B") : a >= 1_000_000 ? (v / 1_000_000).ToString("N1") + (id ? " jt" : " M") : v.ToString(decimal.Truncate(v) == v ? "N0" : "N2");
    }
}

/// <summary>Tolerant reads from JSON records.</summary>
public static class J
{
    public static string? Str(JsonNode? n) => n?.ToString();
    public static Guid? Id(JsonNode? n) => Guid.TryParse(n?.ToString().Trim('\"'), out var g) && g != Guid.Empty ? g : null;
    public static decimal? Dec(JsonNode? n) => decimal.TryParse(n?.ToString(), NumberStyles.Number | NumberStyles.AllowExponent, CultureInfo.InvariantCulture, out var d) ? d : null;
    public static bool Bool(JsonNode? n) => bool.TryParse(n?.ToString(), out var b) && b;
    public static DateTime? Date(JsonNode? n) => DateOnly.TryParse(n?.ToString(), CultureInfo.InvariantCulture, out var d) ? d.ToDateTime(default) : null;
    /// <summary>Defaults of a new record, limited to the fields a client may send.</summary>
    public static JsonObject Empty(Type type, FieldDescriptor[] fields)
    {
        var o = JsonSerializer.SerializeToNode(Activator.CreateInstance(type), type, RecordBinder.Json)!.AsObject();
        foreach (var name in o.Select(x => x.Key).Where(k => fields.All(f => f.Name != k)).ToArray()) o.Remove(name);
        return o;
    }
}

public static class Icon
{
    private static readonly ConcurrentDictionary<string, string> Cache = [];
    public static string Get(string name) => Cache.GetOrAdd(name, n => (string?)typeof(Icons.Material.Outlined).GetField(n, BindingFlags.Public | BindingFlags.Static)?.GetValue(null) ?? Icons.Material.Outlined.Article);
}

public abstract class ErpPage : ComponentBase
{
    [Inject] protected Ui Ui { get; set; } = null!;
    [Inject] protected NavigationManager Nav { get; set; } = null!;
    protected string T(string text) => Ui.T(text);
    protected string T(string text, params object[] args) => Ui.T(text, args);
    protected DateOnly Today => Ui.Ctx.Today;
}
