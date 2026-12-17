using System.Net.Http;
using System.Text.Json;
using Anthropic.Models.Messages;
using Microsoft.Extensions.AI;

namespace BagusAppGen.Ai;

/// <summary>What happens during a turn, for the chat panel.</summary>
public interface IJackView
{
    void Text(string delta);
    /// <summary>A function starts; the returned action ends it with success and a short result.</summary>
    Action<bool, string> Step(string function, string subject);
}

public sealed record Picture(string Name, string MediaType, byte[] Data);

/// <summary>One conversation. The history holds only complete exchanges, so a stopped turn cannot break the next one.</summary>
public sealed class Jack(IJackHost host, Tools tools, Func<IChatClient>? clients = null)
{
    private readonly List<ChatMessage> _history = [];
    public int Turns { get; private set; }
    public long InputTokens { get; private set; }
    public long OutputTokens { get; private set; }

    public static string DefaultPrompt { get; } = new StreamReader(typeof(Jack).Assembly.GetManifestResourceStream("prompt.md")!).ReadToEnd();

    public void Clear() { _history.Clear(); (Turns, InputTokens, OutputTokens) = (0, 0, 0); }

    public async Task AskAsync(string text, IReadOnlyList<Picture> pictures, string language, IJackView view, CancellationToken ct)
    {
        var s = host.Settings;
        using var client = new ChatClientBuilder(clients?.Invoke() ?? ChatClients.Create(s.Provider, s.Providers[s.Provider], s.Model, s.ClaudeWorkspace)).UseFunctionInvocation(configure: f =>
        {
            f.MaximumIterationsPerRequest = 80;
            f.FunctionInvoker = (c, token) => InvokeAsync(c, view, token);
        }).Build();

        host.Workspace.BeginTurn();
        // The state goes into the message, not into the system prompt: a stable beginning is cheaper because providers cache it.
        var state = host.Workspace.Folder is { } folder ? $"Open project: {Path.GetFileName(folder)}{(host.Workspace.Project is { } p ? $" ({p.Kind}, {p.Language})" : "")}." : "No project is open.";
        var parts = new List<AIContent>(pictures.Select(x => new DataContent(x.Data, x.MediaType))) { new TextContent($"{text}\n\n<editor>{state} Preferred language for new projects: {language}.</editor>") };
        var question = new ChatMessage(ChatRole.User, parts);
        var messages = new List<ChatMessage> { new(ChatRole.System, s.SystemPrompt.Length > 0 ? s.SystemPrompt : DefaultPrompt) };
        messages.AddRange(_history);
        messages.Add(question);

        var updates = new List<ChatResponseUpdate>();
        try
        {
            await foreach (var u in client.GetStreamingResponseAsync(messages, Options(s), ct))
            {
                updates.Add(u);
                if (u.Text.Length > 0) view.Text(u.Text);
                foreach (var usage in u.Contents.OfType<UsageContent>()) (InputTokens, OutputTokens) = (InputTokens + (usage.Details.InputTokenCount ?? 0), OutputTokens + (usage.Details.OutputTokenCount ?? 0));
            }
            var end = updates.LastOrDefault(u => u.FinishReason is not null)?.FinishReason;
            if (end == ChatFinishReason.ContentFilter) throw new InvalidOperationException("The model declined this request. Rephrase it, or choose another model.");
            if (end == ChatFinishReason.Length) throw new InvalidOperationException("The answer became too long and was cut off. Ask for a smaller step.");
        }
        finally
        {
            var answers = Complete(updates.ToChatResponse().Messages);
            if (answers.Count > 0) { _history.Add(question); _history.AddRange(answers); Turns++; }
        }
    }

    private ChatOptions Options(Settings s)
    {
        var o = ChatClients.Options(s.Provider, s.Model, s.Temperature, tools.All());
        // A turn can take dozens of requests that repeat the same beginning. Reading it from the cache costs a fraction.
        if (s.Provider == Provider.Claude) o.RawRepresentationFactory = _ => new MessageCreateParams { Model = s.Model, MaxTokens = 32_000, Messages = [], CacheControl = new CacheControlEphemeral() };
        return o;
    }

    /// <summary>The leading part in which every function call has its result.</summary>
    internal static List<ChatMessage> Complete(IList<ChatMessage> messages)
    {
        var result = messages.Where(m => m.Contents.Count > 0).ToList();
        while (result.Count > 0)
        {
            var done = result.SelectMany(m => m.Contents).OfType<FunctionResultContent>().Select(r => r.CallId).ToHashSet();
            if (result.SelectMany(m => m.Contents).OfType<FunctionCallContent>().All(c => done.Contains(c.CallId)) && result[^1].Role != ChatRole.Tool) break;
            result.RemoveAt(result.Count - 1);
        }
        return result;
    }

    private static async ValueTask<object?> InvokeAsync(FunctionInvocationContext c, IJackView view, CancellationToken ct)
    {
        var subject = new[] { "path", "name", "command", "query", "url", "pattern", "expression", "type", "topic", "template", "timeZone" }.Select(k => c.Arguments.TryGetValue(k, out var v) ? v?.ToString() : null).FirstOrDefault(v => !string.IsNullOrEmpty(v)) ?? "";
        var end = view.Step(c.Function.Name, subject);
        try
        {
            var r = await c.Function.InvokeAsync(c.Arguments, ct);
            var text = r is JsonElement { ValueKind: JsonValueKind.String } j ? j.GetString()! : r?.ToString() ?? "";
            end(!(text.StartsWith("Exit code ") && !text.StartsWith("Exit code 0\n")), text);
            return r;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { end(false, "stopped"); throw; }
        catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException or HttpRequestException or FormatException or ArithmeticException or ArgumentException or JsonException or TaskCanceledException or System.Text.RegularExpressions.RegexMatchTimeoutException)
        {
            end(false, e.Message);
            return "Error: " + e.Message;
        }
    }
}
