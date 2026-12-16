using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using BagusErp.Abstractions;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Platform;
using BagusErp.Kernel.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;

namespace BagusErp.Kernel.Localization;

/// <summary>Texts from embedded i18n/{culture}.json files of the kernel and every module. English is the key.</summary>
public sealed class TranslationStore
{
    private readonly FrozenDictionary<string, FrozenDictionary<string, string>> _texts;
    private readonly ConcurrentDictionary<(Guid, string), FrozenDictionary<string, string>> _overrides = [];
    private readonly ErpScopeFactory _scopes;

    public TranslationStore(ModuleCatalog modules, ErpScopeFactory scopes)
    {
        _scopes = scopes;
        var all = new Dictionary<string, Dictionary<string, string>>();
        foreach (var a in modules.Modules.Select(m => m.GetType().Assembly).Prepend(typeof(TranslationStore).Assembly).Distinct())
            foreach (var name in a.GetManifestResourceNames().Where(n => n.StartsWith("i18n.") && n.EndsWith(".json")))
            {
                using var s = a.GetManifestResourceStream(name)!;
                var culture = name["i18n.".Length..^".json".Length];
                if (!all.TryGetValue(culture, out var target)) all[culture] = target = [];
                foreach (var (k, v) in JsonSerializer.Deserialize<Dictionary<string, string>>(s)!) target[k] = v;
            }
        _texts = all.ToFrozenDictionary(x => x.Key, x => x.Value.ToFrozenDictionary());
    }

    public IReadOnlyDictionary<string, string> All(string culture) => _texts.GetValueOrDefault(culture) ?? FrozenDictionary<string, string>.Empty;

    public string? Find(string key, Guid tenant)
    {
        var culture = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        if (tenant != Guid.Empty && _overrides.TryGetValue((tenant, culture), out var own) && own.TryGetValue(key, out var v)) return v;
        return _texts.TryGetValue(culture, out var map) && map.TryGetValue(key, out v) ? v : null;
    }

    /// <summary>Reloads the overrides of a tenant. Called at startup and after an edit.</summary>
    public async Task ReloadAsync(Guid tenant, CancellationToken ct = default)
    {
        await using var scope = _scopes.CreateSystem(tenant);
        var rows = await scope.ServiceProvider.GetRequiredService<ErpDbContext>().Set<Translation>().AsNoTracking().ToListAsync(ct);
        foreach (var g in rows.GroupBy(r => r.Culture)) _overrides[(tenant, g.Key)] = g.ToFrozenDictionary(r => r.Key, r => r.Value);
    }
}

public sealed class Localizer(TranslationStore store, ErpContext ctx) : IStringLocalizer
{
    public LocalizedString this[string name] => store.Find(name, ctx.TenantId) is { } v ? new(name, v) : new(name, name, true);

    public LocalizedString this[string name, params object[] arguments]
    {
        get
        {
            var f = this[name];
            return new(name, string.Format(CultureInfo.CurrentCulture, f.Value, [.. arguments.Select(a => a is Enum e ? this[e.ToString()].Value : a)]), f.ResourceNotFound);
        }
    }

    public string Error(Exception e) => e is ErpException x ? (x.Args.Length == 0 ? this[x.Format] : this[x.Format, x.Args!]) : this["Something went wrong. Try again or contact your administrator."];
    public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures) => store.All(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName).Select(x => new LocalizedString(x.Key, x.Value));
}
