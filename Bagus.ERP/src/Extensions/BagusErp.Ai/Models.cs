using System.ClientModel;
using Anthropic;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using OpenAI;

namespace BagusErp.Ai;

/// <summary>One model the assistant may use, as set in Ai:Models (or Ai:Model for a single one).</summary>
public sealed class AiModelOptions
{
    /// <summary>Short name kept in chat sessions; defaults to the model id.</summary>
    public string Key { get; set; } = "";
    /// <summary>Name shown in the model picker.</summary>
    public string Name { get; set; } = "";
    /// <summary>OpenAI (any OpenAI-compatible endpoint: OpenAI, Azure OpenAI v1, Ollama, DeepSeek, Gemini, OpenRouter, Hugging Face) or Anthropic.</summary>
    public string Provider { get; set; } = "OpenAI";
    public string Endpoint { get; set; } = "";
    public string ApiKey { get; set; } = "";
    public string Model { get; set; } = "";
    /// <summary>The model reads pictures. Pictures are refused for a model that does not.</summary>
    public bool Vision { get; set; } = true;
    /// <summary>Upper limit of the answer, in tokens; empty leaves the provider's default (Anthropic needs one: 8192).</summary>
    public int? MaxOutputTokens { get; set; }
    /// <summary>Extra headers sent with every request, such as anthropic-workspace-id for an Anthropic key that is not scoped to a workspace.</summary>
    public Dictionary<string, string> Headers { get; set; } = [];

    public bool IsAnthropic => Provider.Equals("Anthropic", StringComparison.OrdinalIgnoreCase) || Provider.Equals("Claude", StringComparison.OrdinalIgnoreCase);
}

public sealed record AiModelInfo(string Key, string Name, string Provider, bool Vision);

/// <summary>
/// The models of the installation. The first one is the default and also answers the other AI features (documents, invoices, workflow
/// steps). Each client is made once and shared; the function loop runs at most six rounds.
/// </summary>
public sealed class AiModels
{
    private readonly List<AiModelOptions> _options;
    private readonly Dictionary<string, Lazy<IChatClient>> _clients = new(StringComparer.OrdinalIgnoreCase);

    public AiModels(IConfiguration config, IServiceProvider sp)
    {
        _options = Read(config);
        foreach (var o in _options) _clients[o.Key] = new(() => Build(o));
        // Tests and hosts may register their own IChatClient without configuration: it becomes the only model.
        if (_options.Count == 0 && sp.GetService(typeof(IChatClient)) is IChatClient given)
        {
            _options.Add(new AiModelOptions { Key = "default", Name = "Default", Model = "default" });
            _clients["default"] = new(() => given);
        }
    }

    public IReadOnlyList<AiModelInfo> All => [.. _options.Select(o => new AiModelInfo(o.Key, o.Name, o.IsAnthropic ? "Anthropic" : "OpenAI", o.Vision))];
    public bool Any => _options.Count > 0;
    public string? DefaultKey => _options.FirstOrDefault()?.Key;

    /// <summary>The model with the key, or the default one when the key is empty or no longer configured.</summary>
    public AiModelOptions? Find(string? key) => _options.FirstOrDefault(o => o.Key.Equals(key ?? "", StringComparison.OrdinalIgnoreCase)) ?? _options.FirstOrDefault();

    public IChatClient? Client(string? key) => Find(key) is { } o ? _clients[o.Key].Value : null;

    /// <summary>Ai:Models, then Ai:Model as the single model of older settings. Entries without a model id are left out.</summary>
    public static List<AiModelOptions> Read(IConfiguration config)
    {
        var list = config.GetSection("Ai:Models").Get<List<AiModelOptions>>() ?? [];
        if (config["Ai:Model"] is { Length: > 0 } single && (config["Ai:ApiKey"] is { Length: > 0 } || config["Ai:Endpoint"] is { Length: > 0 }) && !list.Any(m => m.Model == single && m.Endpoint == (config["Ai:Endpoint"] ?? "")))
            list.Insert(0, new AiModelOptions { Model = single, Endpoint = config["Ai:Endpoint"] ?? "", ApiKey = config["Ai:ApiKey"] ?? "", Provider = config["Ai:Provider"] is { Length: > 0 } p ? p : "OpenAI", Vision = config.GetValue("Ai:Vision", true) });
        list = [.. list.Where(m => m.Model.Length > 0 && (m.ApiKey.Length > 0 || m.Endpoint.Length > 0))];
        foreach (var m in list)
        {
            if (m.Key.Length == 0) m.Key = m.Model;
            if (m.Name.Length == 0) m.Name = m.Model;
        }
        return [.. list.DistinctBy(m => m.Key, StringComparer.OrdinalIgnoreCase)];
    }

    private static IChatClient Build(AiModelOptions o)
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(180) };
        foreach (var (name, value) in o.Headers) http.DefaultRequestHeaders.TryAddWithoutValidation(name, value);
        IChatClient inner = o.IsAnthropic
            ? new AnthropicClient { HttpClient = http, ApiKey = o.ApiKey, BaseUrl = o.Endpoint.Length > 0 ? o.Endpoint.TrimEnd('/') : "https://api.anthropic.com" }.AsIChatClient(o.Model, o.MaxOutputTokens ?? 8192)
            : new OpenAIClient(new ApiKeyCredential(o.ApiKey.Length > 0 ? o.ApiKey : "none"), new OpenAIClientOptions { Endpoint = o.Endpoint.Length > 0 ? new Uri(o.Endpoint) : null, NetworkTimeout = TimeSpan.FromSeconds(180), Transport = new System.ClientModel.Primitives.HttpClientPipelineTransport(http) }).GetChatClient(o.Model).AsIChatClient();
        return inner.AsBuilder().UseFunctionInvocation(configure: f => f.MaximumIterationsPerRequest = 6).Build();
    }
}
