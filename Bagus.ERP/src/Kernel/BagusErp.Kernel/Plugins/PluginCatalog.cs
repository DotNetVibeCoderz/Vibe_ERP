using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using BagusErp.Abstractions;
using BagusErp.Kernel.Extending;
using Microsoft.Extensions.Configuration;

namespace BagusErp.Kernel.Plugins;

/// <param name="ZipSha256">Hash of the download, checked before it is opened.</param>
/// <param name="DllSha256">Hash of the plugin library, the value for Plugins:Trusted.</param>
public sealed record CatalogEntry(string Name, string Version, string Description, string? Author, string? License, string Url, string ZipSha256, string DllSha256);
public enum CatalogState { Available, Installed, Different, Staged }
public sealed record CatalogItem(CatalogEntry Entry, CatalogState State, bool Trusted);

/// <summary>
/// Plugins offered by a catalogue file (Plugins:Catalog, an https address or a local file), by default the one of the Bagus ERP release.
/// Installing downloads the zip, checks its hash against the catalogue and stages it like an upload: the same switch
/// (Plugins:AllowUpload) and the same trust list apply, so a catalogue can only offer, never force, a plugin.
/// </summary>
public sealed class PluginCatalog(PluginStore store, ErpContext ctx, IConfiguration config, IHttpClientFactory? http = null)
{
    public const string DefaultCatalog = "https://github.com/DotNetVibeCoderz/Vibe_ERP/releases/latest/download/plugins.json";
    private const int MaxCatalog = 1_000_000;
    private string Source => config["Plugins:Catalog"] is { Length: > 0 } c ? c : DefaultCatalog;

    private HttpClient Client()
    {
        var c = http?.CreateClient("plugins") ?? new HttpClient();
        c.Timeout = TimeSpan.FromSeconds(60);
        return c;
    }

    public async Task<List<CatalogEntry>> EntriesAsync(CancellationToken ct = default)
    {
        string json;
        if (Uri.TryCreate(Source, UriKind.Absolute, out var url) && url.Scheme is "http" or "https")
        {
            if (url.Scheme != "https" && !url.IsLoopback) throw new BusinessRuleException("The plugin catalogue must be an https address.");
            using var c = Client();
            using var response = await c.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!response.IsSuccessStatusCode) throw new BusinessRuleException($"The plugin catalogue answered {(int)response.StatusCode}.");
            if (response.Content.Headers.ContentLength > MaxCatalog) throw new BusinessRuleException("The plugin catalogue is too large.");
            json = await response.Content.ReadAsStringAsync(ct);
        }
        else json = await File.ReadAllTextAsync(Source, ct);
        if (json.Length > MaxCatalog) throw new BusinessRuleException("The plugin catalogue is too large.");
        try { return JsonSerializer.Deserialize<List<CatalogEntry>>(json, JsonSerializerOptions.Web)?.Where(e => e.Name is { Length: > 0 } && e.Url is { Length: > 0 }).ToList() ?? []; }
        catch (JsonException) { throw new BusinessRuleException("The plugin catalogue is not valid JSON."); }
    }

    public async Task<List<CatalogItem>> ListAsync(CancellationToken ct = default)
    {
        ctx.Require(DevelopmentService.Read);
        var installed = store.List().ToDictionary(p => p.Name, StringComparer.OrdinalIgnoreCase);
        var trusted = config.GetSection("Plugins:Trusted").Get<string[]>() ?? [];
        return [.. (await EntriesAsync(ct)).Select(e => new CatalogItem(e,
            !installed.TryGetValue(e.Name, out var p) ? CatalogState.Available
            : p.Staged ? CatalogState.Staged
            : string.Equals(p.Sha256, e.DllSha256, StringComparison.OrdinalIgnoreCase) ? CatalogState.Installed : CatalogState.Different,
            trusted.Contains(e.DllSha256, StringComparer.OrdinalIgnoreCase)))];
    }

    public async Task<PluginInfo> InstallAsync(string name, CancellationToken ct = default)
    {
        ctx.Require(PluginStore.Permission);
        if (!store.Enabled) throw new BusinessRuleException("Installing plugins over the network is off. Set Plugins:AllowUpload to turn it on.");
        var entry = (await EntriesAsync(ct)).FirstOrDefault(e => e.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? throw new NotFoundException($"'{name}' is not in the catalogue.");
        byte[] zip;
        if (Uri.TryCreate(entry.Url, UriKind.Absolute, out var url) && url.Scheme is "http" or "https")
        {
            if (url.Scheme != "https" && !url.IsLoopback) throw new BusinessRuleException("A plugin must be downloaded over https.");
            using var c = Client();
            zip = await c.GetByteArrayAsync(url, ct);
        }
        else zip = await File.ReadAllBytesAsync(entry.Url, ct);
        if (!Convert.ToHexStringLower(SHA256.HashData(zip)).Equals(entry.ZipSha256, StringComparison.OrdinalIgnoreCase))
            throw new BusinessRuleException("The downloaded plugin does not match the catalogue. Nothing was installed.");
        return await store.StageAsync(entry.Name, new MemoryStream(zip), ct);
    }
}
