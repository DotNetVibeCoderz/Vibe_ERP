using Avalonia;
using Avalonia.Headless;
using Microsoft.Extensions.AI;

namespace BagusAppGen.Tests;

public static class HeadlessApp
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}

/// <summary>One UI thread for all window tests.</summary>
public sealed class UiFixture : IDisposable
{
    public HeadlessUnitTestSession Session { get; } = HeadlessUnitTestSession.StartNew(typeof(HeadlessApp));
    public string Folder { get; } = Directory.CreateTempSubdirectory("bagus-appgen-").FullName;
    public Settings NewSettings()
    {
        var s = Settings.Load(Path.Combine(Folder, Guid.NewGuid().ToString("N"), "app.config"));
        (s.Providers[Provider.Claude].ApiKey, s.Theme) = ("only-for-tests", "Light");
        return s;
    }
    /// <summary>Set BAGUS_SHOTS to a folder to keep pictures of the windows.</summary>
    public static void Shot(Avalonia.Controls.Window w, string name)
    {
        var frame = w.CaptureRenderedFrame() ?? throw new InvalidOperationException("Nothing was drawn.");
        if (Environment.GetEnvironmentVariable("BAGUS_SHOTS") is { Length: > 0 } folder) frame.Save(Path.Combine(folder, name + ".png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
    }
    public void Dispose() { Session.Dispose(); try { Directory.Delete(Folder, true); } catch (IOException) { } }
}

/// <summary>A model that plays a script: each entry is one answer, text or function calls.</summary>
public sealed class ScriptedModel(params AIContent[][] answers) : IChatClient
{
    private int _next;
    public List<List<ChatMessage>> Requests { get; } = [];

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
    {
        Requests.Add([.. messages]);
        await Task.Yield();
        var answer = _next < answers.Length ? answers[_next++] : [new TextContent("Done.")];
        foreach (var c in answer) { ct.ThrowIfCancellationRequested(); yield return new ChatResponseUpdate(ChatRole.Assistant, [c]) { MessageId = "m" + _next, ResponseId = "r" + _next }; }
        yield return new ChatResponseUpdate(ChatRole.Assistant, [new UsageContent(new UsageDetails { InputTokenCount = 100, OutputTokenCount = 20 })]) { MessageId = "m" + _next, FinishReason = answer.Any(a => a is FunctionCallContent) ? ChatFinishReason.ToolCalls : ChatFinishReason.Stop };
    }

    public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken ct = default) => throw new NotSupportedException();
    public object? GetService(Type serviceType, object? serviceKey = null) => null;
    public void Dispose() { }
}
