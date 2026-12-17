using System.ClientModel;
using Anthropic;
using Microsoft.Extensions.AI;
using OpenAI;

namespace BagusAppGen.Ai;

public static class ChatClients
{
    private const int MaxOutput = 32_000;

    public static IChatClient Create(Provider provider, ProviderSettings s, string model, string claudeWorkspace = "")
    {
        if (!s.Ready(provider) || model.Length == 0) throw new InvalidOperationException("Fill in the model and the API key in Settings first.");
        if (provider == Provider.Claude)
        {
            var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
            if (claudeWorkspace.Length > 0) http.DefaultRequestHeaders.Add("anthropic-workspace-id", claudeWorkspace);
            return new AnthropicClient { HttpClient = http, ApiKey = s.ApiKey, BaseUrl = s.Endpoint.Length > 0 ? s.Endpoint.TrimEnd('/') : "https://api.anthropic.com" }.AsIChatClient(model, MaxOutput);
        }
        // The others, Azure's v1 endpoint included, speak the OpenAI protocol. Ollama ignores the key, but the client wants one.
        var endpoint = new Uri(provider == Provider.AzureOpenAI ? Azure(s.Endpoint) : s.Endpoint);
        return new OpenAIClient(new ApiKeyCredential(s.ApiKey.Length > 0 ? s.ApiKey : "none"), new OpenAIClientOptions { Endpoint = endpoint, NetworkTimeout = TimeSpan.FromMinutes(10) }).GetChatClient(model).AsIChatClient();
    }

    internal static string Azure(string endpoint)
    {
        var e = endpoint.TrimEnd('/');
        return e.EndsWith("/openai/v1", StringComparison.OrdinalIgnoreCase) ? e + "/" : e + "/openai/v1/";
    }

    public static ChatOptions Options(Provider provider, string model, double temperature, IList<AITool> tools) => new()
    {
        Tools = tools,
        // Current Claude models and the reasoning models of OpenAI refuse a temperature.
        Temperature = provider == Provider.Claude || model.StartsWith("gpt-5", StringComparison.OrdinalIgnoreCase) || (model.Length > 1 && model[0] == 'o' && char.IsDigit(model[1])) ? null : (float)temperature
    };
}
