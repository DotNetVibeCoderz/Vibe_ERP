using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BagusErp.Client;

namespace BagusErp.VisualStudio;

/// <summary>A connected installation. The secret is kept encrypted for the Windows user, never in plain text.</summary>
public sealed record Site(string Id, string Name, string Url, bool Client, string User);

/// <summary>Sites of this Windows user, in %LOCALAPPDATA%\BagusErp\visualstudio-sites.json. Secrets are protected with DPAPI.</summary>
public sealed class SiteStore
{
    private sealed record Stored(string Id, string Name, string Url, bool Client, string User, string Secret);
    private sealed record State(List<Stored> Sites, string? Active);

    private readonly string _file;
    private readonly HttpClient _http;
    private readonly Lock _gate = new();
    public event Action? Changed;

    public SiteStore() : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BagusErp", "visualstudio-sites.json")) { }
    /// <param name="http">For tests; normally one shared client.</param>
    public SiteStore(string file, HttpClient? http = null) => (_file, _http) = (file, http ?? Http);

    private State Load() => File.Exists(_file) ? JsonSerializer.Deserialize<State>(File.ReadAllText(_file)) ?? new([], null) : new([], null);
    private void Save(State s)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
        File.WriteAllText(_file, JsonSerializer.Serialize(s, new JsonSerializerOptions { WriteIndented = true }));
        Changed?.Invoke();
    }

    public IReadOnlyList<Site> All { get { lock (_gate) return [.. Load().Sites.Select(s => new Site(s.Id, s.Name, s.Url, s.Client, s.User))]; } }
    public Site? Active { get { lock (_gate) { var s = Load(); var a = s.Sites.Find(x => x.Id == s.Active) ?? s.Sites.FirstOrDefault(); return a is null ? null : new(a.Id, a.Name, a.Url, a.Client, a.User); } } }

    /// <summary>Signs in once before anything is stored, so a wrong address or secret is reported at once.</summary>
    public async Task<Site> AddAsync(string url, bool client, string user, string secret, CancellationToken ct)
    {
        var uri = new Uri(url.Trim().TrimEnd('/'));
        if (uri.Scheme != Uri.UriSchemeHttps && !uri.IsLoopback) throw new InvalidOperationException(Texts.Get("Use https for a site that is not on this computer. The secret would otherwise travel readable."));
        var site = new Site(Guid.NewGuid().ToString("N")[..10], uri.Authority, uri.ToString().TrimEnd('/'), client, user);
        using (var c = Connect(site, secret, _http)) await c.JsonAsync(HttpMethod.Get, "meta/me", null, ct);
        lock (_gate)
        {
            var s = Load();
            s.Sites.Add(new(site.Id, site.Name, site.Url, client, user, Protect(secret)));
            Save(s with { Active = site.Id });
        }
        return site;
    }

    public void Remove(string id) { lock (_gate) { var s = Load(); s.Sites.RemoveAll(x => x.Id == id); Save(s with { Active = s.Active == id ? null : s.Active }); } }
    public void Use(string id) { lock (_gate) Save(Load() with { Active = id }); }

    /// <summary>A client for the site in use. Dispose it after the work.</summary>
    public BagusClient Client(Site? site = null)
    {
        site ??= Active ?? throw new InvalidOperationException(Texts.Get("Connect a site first: Extensions > Bagus ERP > Add site."));
        string secret;
        lock (_gate) secret = Unprotect(Load().Sites.Single(x => x.Id == site.Id).Secret);
        return Connect(site, secret, _http);
    }

    /// <summary>One connection pool for all sites. Texts from the ERP come in the language of Visual Studio.</summary>
    private static readonly HttpClient Http = CreateHttp();
    private static HttpClient CreateHttp()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromMinutes(2) };
        http.DefaultRequestHeaders.AcceptLanguage.ParseAdd(Texts.Indonesian ? "id" : "en");
        return http;
    }

    private static BagusClient Connect(Site s, string secret, HttpClient http) =>
        new(new BagusOptions { BaseUrl = new Uri(s.Url), ClientId = s.Client ? s.User : null, ClientSecret = s.Client ? secret : null, UserName = s.Client ? null : s.User, Password = s.Client ? null : secret, MaxRetries = 1 }, http);

    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("BagusErp.VisualStudio");
    private static string Protect(string secret) => Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(secret), Entropy, DataProtectionScope.CurrentUser));
    private static string Unprotect(string data) => Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(data), Entropy, DataProtectionScope.CurrentUser));
}
