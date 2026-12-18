using System.Text;
using BagusErp.Abstractions;
using BagusErp.Ai;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;

namespace BagusErp.Tests;

/// <summary>A model that keeps what it was sent, pictures included.</summary>
public sealed class ChatModel : IChatClient
{
    public string Reply { get; set; } = "";
    public List<ChatMessage> Seen { get; private set; } = [];
    public string Text => string.Join("\n", Seen.Select(m => m.Text));
    public int Pictures => Seen.SelectMany(m => m.Contents).OfType<DataContent>().Count();
    public bool Fail { get; set; }
    public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken ct = default)
    {
        Seen = [.. messages];
        if (Fail) throw new HttpRequestException("down");
        return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, Reply)));
    }
    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken ct = default) => throw new NotSupportedException();
    public object? GetService(Type type, object? key = null) => null;
    public void Dispose() { }
}

public sealed class ChatFixture : ErpFixture
{
    public ChatModel Model { get; } = new();
    protected override void Configure(IServiceCollection services) => services.AddSingleton<IChatClient>(Model);
}

/// <summary>Chat sessions of the assistant: per user, with pictures and documents, cleared and deleted.</summary>
public class ChatTests(ChatFixture erp) : IClassFixture<ChatFixture>
{
    private Task<T> Chat<T>(Func<ChatService, Task<T>> work, ErpContext? who = null) => erp.As(who ?? erp.Admin, sp => work(sp.GetRequiredService<ChatService>()));

    private static byte[] Png() => Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");

    [Fact]
    public async Task A_chat_keeps_its_files_and_belongs_to_its_user()
    {
        var s = await Chat(c => c.CreateAsync());
        Assert.Equal("default", s.ModelKey);
        erp.Model.Reply = "| Item | Price |\n|---|---:|\n| Kursi | 450.000 |";
        var csv = Encoding.UTF8.GetBytes("item,price\nKursi Rapat,450000\nHubungi sales@contoh.id\n");
        var pdf = DocumentAiFixture.Pdf("Kontrak sewa gudang", "Masa sewa 24 bulan");
        var d = await Chat(c => c.AskAsync(s.Id, "Apa isi file ini?", [new("harga.csv", "text/csv", csv), new("kontrak.pdf", "application/pdf", pdf), new("nota.png", "image/png", Png())]));

        Assert.Contains("Kursi Rapat", erp.Model.Text);
        Assert.Contains("Masa sewa 24 bulan", erp.Model.Text);
        Assert.Contains("[email]", erp.Model.Text);
        Assert.DoesNotContain("sales@contoh.id", erp.Model.Text);
        Assert.Equal(1, erp.Model.Pictures);
        Assert.Equal("Apa isi file ini?", d.Session.Title);
        Assert.Equal(2, d.Messages.Count);
        Assert.Equal(["harga.csv", "kontrak.pdf", "nota.png"], d.Messages[0].Files.Select(f => f.Name).Order());
        Assert.Equal("image", d.Messages[0].Files.Single(f => f.Name == "nota.png").Kind);
        Assert.Contains("Kursi", d.Messages[1].Text);

        // The next question still reaches the documents, and the latest picture goes along again.
        erp.Model.Reply = "24 bulan.";
        await Chat(c => c.AskAsync(s.Id, "Berapa lama masa sewanya?", []));
        Assert.Contains("Masa sewa 24 bulan", erp.Model.Text);
        Assert.Contains("[attached: ", erp.Model.Text);
        Assert.Equal(1, erp.Model.Pictures);

        var picture = (await Chat(c => c.GetAsync(s.Id))).Messages[0].Files.Single(f => f.Kind == "image");
        var (data, type, _) = await Chat(c => c.OpenFileAsync(picture.Id));
        Assert.Equal("image/png", type);
        await data.DisposeAsync();

        // Someone else sees neither the chat nor its files.
        var other = erp.User("chat-other", null, [], "ai.assistant.use");
        Assert.DoesNotContain(await Chat(c => c.ListAsync(), other), x => x.Id == s.Id);
        await Assert.ThrowsAsync<NotFoundException>(() => Chat(c => c.GetAsync(s.Id), other));
        await Assert.ThrowsAsync<NotFoundException>(() => Chat(c => c.OpenFileAsync(picture.Id), other));
        await Assert.ThrowsAsync<ForbiddenException>(() => Chat(c => c.ListAsync(), erp.User("chat-none", null, [])));

        await Chat(async c => { await c.ClearAsync(s.Id); return true; });
        var cleared = await Chat(c => c.GetAsync(s.Id));
        Assert.Empty(cleared.Messages);
        Assert.Equal("", cleared.Session.Title);
        await Chat(async c => { await c.DeleteAsync(s.Id); return true; });
        Assert.DoesNotContain(await Chat(c => c.ListAsync()), x => x.Id == s.Id);
    }

    [Fact]
    public async Task Nothing_is_kept_when_the_model_fails_or_the_file_is_wrong()
    {
        var s = await Chat(c => c.CreateAsync());
        erp.Model.Fail = true;
        try { await Assert.ThrowsAsync<BusinessRuleException>(() => Chat(c => c.AskAsync(s.Id, "Halo", [new("a.txt", "text/plain", "isi"u8.ToArray())]))); }
        finally { erp.Model.Fail = false; }
        Assert.Empty((await Chat(c => c.GetAsync(s.Id))).Messages);

        await Assert.ThrowsAsync<ValidationException>(() => Chat(c => c.AskAsync(s.Id, "Halo", [new("run.exe", "application/octet-stream", [1, 2])])));
        await Assert.ThrowsAsync<ValidationException>(() => Chat(c => c.AskAsync(s.Id, "", [])));
        await Assert.ThrowsAsync<ValidationException>(() => Chat(c => c.AskAsync(s.Id, "Halo", [.. Enumerable.Range(0, 11).Select(i => new ChatUpload($"f{i}.txt", "text/plain", "x"u8.ToArray()))])));
        await Assert.ThrowsAsync<ValidationException>(() => Chat(c => c.AskAsync(s.Id, "Halo", [new("scan.pdf", "application/pdf", DocumentAiFixture.Pdf())])));
    }

    [Fact]
    public async Task A_proposed_draft_is_created_once_from_the_thread()
    {
        var s = await Chat(c => c.CreateAsync());
        erp.Model.Reply = "Siap.";
        var d = await Chat(c => c.AskAsync(s.Id, "Halo", []));
        await Assert.ThrowsAsync<ValidationException>(() => Chat(c => c.ConfirmAsync(d.Messages[1].Id)));
        Assert.Equal("Siap.", d.Messages[1].Text);
        Assert.Equal("Default", d.Messages[1].Model);
    }

    [Fact]
    public void Only_the_parts_of_a_long_document_that_match_go_to_the_model()
    {
        var filler = string.Concat(Enumerable.Range(1, 60).Select(i => $"Pasal {i}. Ketentuan umum tentang administrasi kantor nomor {i} berlaku seperti biasa dan tidak berubah.\n\n"));
        var text = "PERJANJIAN SEWA GUDANG\n\n" + filler + "Pasal 99. Denda keterlambatan pembayaran adalah dua persen per bulan.\n\n" + filler;
        var parts = ChatContext.Select([("sewa.pdf", text)], "Berapa denda keterlambatan?", 3000);
        Assert.True(parts.Sum(p => p.Text.Length) <= 3000);
        Assert.Contains(parts, p => p.Text.Contains("Denda keterlambatan", StringComparison.Ordinal));
        Assert.Contains(parts, p => p.Text.StartsWith("PERJANJIAN", StringComparison.Ordinal));
        Assert.Contains("only the parts that match the question", ChatContext.Render(parts));

        var small = ChatContext.Select([("a.txt", "kecil")], "apa", 3000);
        Assert.Equal(("a.txt", 1, 1, "kecil"), (small[0].File, small[0].Index, small[0].Count, small[0].Text));
        Assert.DoesNotContain("note=", ChatContext.Render(small));
    }

    [Fact]
    public void Markdown_renders_safely_with_tables_code_and_media()
    {
        var html = ChatMarkdown.ToHtml("""
            # Ringkasan
            <script>alert(1)</script> [klik](javascript:alert(1)) [situs](https://contoh.id)

            | Barang | Harga |
            |---|---:|
            | Kursi | 450.000 |

            ```csharp
            var x = 1;
            ```

            https://contoh.id/video/demo.mp4

            ![suara](https://contoh.id/a/rekaman.mp3)

            ![gambar](https://contoh.id/foto.png)
            """, "Salin");
        Assert.DoesNotContain("<script", html);
        Assert.DoesNotContain("javascript:", html);
        Assert.Contains("&lt;script&gt;", html);
        Assert.Contains("target=\"_blank\"", html);
        Assert.Contains("<div class=\"md-table\"><table>", html);
        Assert.Contains("class=\"md-copy\">Salin</button>", html);
        Assert.Contains("<span>csharp</span>", html);
        Assert.Contains("<video controls=\"\" preload=\"metadata\" src=\"https://contoh.id/video/demo.mp4\"", html);
        Assert.Contains("<audio controls=\"\"", html);
        Assert.Contains("loading=\"lazy\"", html);
        Assert.Equal("", ChatMarkdown.ToHtml("  "));
    }

    [Fact]
    public void Models_come_from_the_list_and_the_older_single_setting()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Ai:Model"] = "gpt-5-mini", ["Ai:ApiKey"] = "k", ["Ai:Endpoint"] = "https://contoh.openai.azure.com/openai/v1/",
            ["Ai:Models:0:Key"] = "claude", ["Ai:Models:0:Name"] = "Claude Sonnet 5.5", ["Ai:Models:0:Provider"] = "Anthropic", ["Ai:Models:0:Model"] = "claude-sonnet-5-5", ["Ai:Models:0:ApiKey"] = "k2",
            ["Ai:Models:1:Model"] = "qwen3", ["Ai:Models:1:Endpoint"] = "http://localhost:11434/v1/", ["Ai:Models:1:Vision"] = "false",
            ["Ai:Models:2:Model"] = "no-key-no-endpoint"
        }).Build();
        var list = AiModels.Read(config);
        Assert.Equal(["gpt-5-mini", "claude", "qwen3"], list.Select(m => m.Key));
        Assert.True(list[1].IsAnthropic);
        Assert.False(list[2].Vision);
        Assert.Equal("qwen3", list[2].Name);
        var models = new AiModels(config, new ServiceCollection().BuildServiceProvider());
        Assert.Equal("gpt-5-mini", models.DefaultKey);
        Assert.Equal("claude", models.Find("CLAUDE")!.Key);
        Assert.Equal("gpt-5-mini", models.Find("gone")!.Key);
        Assert.Equal([("claude", "Anthropic", true), ("qwen3", "OpenAI", false)], models.All.Skip(1).Select(m => (m.Key, m.Provider, m.Vision)));
        Assert.NotNull(models.Client("claude"));
    }
}
