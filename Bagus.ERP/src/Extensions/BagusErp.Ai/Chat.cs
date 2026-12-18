using System.Text;
using System.Text.Json;
using BagusErp.Abstractions;
using BagusErp.Kernel;
using BagusErp.Kernel.Data;
using ElBruno.MarkItDotNet;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using MaxLengthAttribute = System.ComponentModel.DataAnnotations.MaxLengthAttribute;

namespace BagusErp.Ai;

/// <summary>A conversation with the assistant. It belongs to the user who started it; nobody else sees it.</summary>
public sealed class AiChatSession : TenantEntity
{
    public Guid UserId { get; set; }
    [MaxLength(200)] public string Title { get; set; } = "";
    [MaxLength(128)] public string? ModelKey { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public sealed class AiChatMessage : TenantEntity
{
    public Guid SessionId { get; set; }
    public bool FromUser { get; set; }
    public string Text { get; set; } = "";
    [MaxLength(1000)] public string Tools { get; set; } = "";
    [MaxLength(200)] public string Model { get; set; } = "";
    /// <summary>The draft the model proposed, as JSON, until the user confirms it.</summary>
    public string? Proposal { get; set; }
    [MaxLength(300)] public string? Link { get; set; }
    public DateTime At { get; set; }
}

/// <summary>A file sent in a chat. Documents keep their text as Markdown, so it is read once and searched on later questions.</summary>
public sealed class AiChatFile : TenantEntity
{
    public Guid SessionId { get; set; }
    public Guid MessageId { get; set; }
    [MaxLength(260)] public string FileName { get; set; } = "";
    [MaxLength(128)] public string ContentType { get; set; } = "";
    public long Size { get; set; }
    [MaxLength(16)] public string Kind { get; set; } = "";
    [MaxLength(500)] public string StorageKey { get; set; } = "";
    public string? Markdown { get; set; }
}

public sealed record ChatSessionInfo(Guid Id, string Title, string? ModelKey, DateTime UpdatedAt);
public sealed record ChatFileInfo(Guid Id, string Name, string ContentType, long Size, string Kind, int Chars);
public sealed record ChatMessageInfo(Guid Id, bool FromUser, string Text, string[] Tools, string Model, Proposal? Proposal, string? Link, DateTime At, IReadOnlyList<ChatFileInfo> Files);
public sealed record ChatSessionDetail(ChatSessionInfo Session, IReadOnlyList<ChatMessageInfo> Messages);
public sealed record ChatUpload(string Name, string ContentType, byte[] Data);
public sealed record NewSessionRequest(string? Model);
public sealed record RenameRequest(string Title);

/// <summary>Turns uploaded documents into Markdown with MarkItDotNet: compact, and tables stay tables.</summary>
public sealed class ChatFileReader(MarkdownService markdown)
{
    public const int MaxFiles = 10;
    public const long MaxSize = 20 * 1024 * 1024;
    public const int MaxChars = 400_000;
    public static readonly string[] Pictures = [".png", ".jpg", ".jpeg", ".gif", ".webp"];
    public static readonly string[] Documents = [".pdf", ".docx", ".xlsx", ".pptx", ".txt", ".md", ".csv", ".tsv", ".json", ".xml", ".html", ".htm", ".rtf", ".epub", ".yaml", ".yml", ".log"];
    public static string Accept => string.Join(",", Pictures.Concat(Documents));

    public static string KindOf(string fileName) => Path.GetExtension(fileName).ToLowerInvariant() is var e && Pictures.Contains(e) ? "image" : Documents.Contains(e) ? "document" : "";

    public static string PictureType(string fileName) => Path.GetExtension(fileName).ToLowerInvariant() switch
    {
        ".png" => "image/png", ".gif" => "image/gif", ".webp" => "image/webp", _ => "image/jpeg"
    };

    /// <summary>The text of the document as Markdown; throws when it has none that can be read.</summary>
    public async Task<string> ReadAsync(string fileName, byte[] data, CancellationToken ct)
    {
        var extension = Path.GetExtension(fileName).ToLowerInvariant();
        string? text = null;
        try
        {
            using var stream = new MemoryStream(data, false);
            var r = await markdown.ConvertAsync(stream, extension, ct);
            if (r.Success) text = r.Markdown;
        }
        catch (Exception e) when (e is not OperationCanceledException and not OutOfMemoryException) { }
        // PdfPig directly, for PDFs the converter gives up on.
        if (string.IsNullOrWhiteSpace(text) && extension == ".pdf") text = TextExtraction.Read(fileName, data);
        if (string.IsNullOrWhiteSpace(text)) throw new ValidationException($"No text could be read from {fileName}. A scanned document can be sent as a picture.");
        text = text.Replace("\r", "").Trim();
        return text.Length > MaxChars ? text[..MaxChars] : text;
    }
}

/// <summary>
/// What of the attached documents goes to the model. Small documents go whole. Larger ones are cut into pieces and only the pieces that
/// best match the question (BM25) are sent, up to a budget, so a long contract costs a few thousand tokens per question instead of all of it.
/// </summary>
public static class ChatContext
{
    public const int Budget = 16_000;
    public sealed record Part(string File, int Index, int Count, string Text);

    public static List<Part> Select(IReadOnlyList<(string Name, string Text)> files, string question, int budget = Budget)
    {
        if (files.Count == 0) return [];
        if (files.Sum(f => f.Text.Length) <= budget) return [.. files.Select(f => new Part(f.Name, 1, 1, f.Text))];

        var pieces = files.SelectMany(f => { var c = TextExtraction.Chunks(f.Text, 1200); return c.Select((t, i) => new Part(f.Name, i + 1, c.Count, t)); }).ToList();
        var words = TextExtraction.Words(question).Distinct().ToArray();
        var tokens = pieces.Select(p => TextExtraction.Words(p.Text)).ToArray();
        var avg = Math.Max(1, tokens.Average(t => t.Length));
        var scores = new double[pieces.Count];
        foreach (var w in words)
        {
            var df = tokens.Count(t => t.Contains(w));
            if (df == 0) continue;
            var idf = Math.Log(1 + (pieces.Count - df + .5) / (df + .5));
            for (var i = 0; i < pieces.Count; i++)
            {
                var tf = tokens[i].Count(x => x == w);
                if (tf > 0) scores[i] += idf * tf * 2.2 / (tf + 1.2 * (.25 + .75 * tokens[i].Length / avg));
            }
        }
        var chosen = new List<int>();
        var used = 0;
        // Each file's opening first (title, parties, summary), then the best matches; with no match ("summarise this") the openings and
        // then the pieces in order, spread over the files.
        foreach (var first in files.Select(f => pieces.FindIndex(p => p.File == f.Name)).Where(i => i >= 0))
            Take(first);
        foreach (var i in Enumerable.Range(0, pieces.Count).Where(i => scores[i] > 0).OrderByDescending(i => scores[i]))
            Take(i);
        foreach (var i in Enumerable.Range(0, pieces.Count).OrderBy(i => pieces[i].Index).ThenBy(i => i))
            Take(i);
        return [.. chosen.Order().Select(i => pieces[i])];

        void Take(int i)
        {
            if (chosen.Contains(i) || used + pieces[i].Text.Length > budget) return;
            chosen.Add(i);
            used += pieces[i].Text.Length;
        }
    }

    public static string Render(IReadOnlyList<Part> parts)
    {
        var sb = new StringBuilder();
        foreach (var g in parts.GroupBy(p => p.File))
        {
            var whole = g.Count() == g.First().Count;
            sb.Append("<file name=\"").Append(g.Key.Replace("\"", "'")).Append("\"").Append(whole ? "" : $" note=\"only the parts that match the question, {g.Count()} of {g.First().Count}\"").Append(">\n");
            foreach (var p in g) sb.Append(whole ? "" : $"[part {p.Index}]\n").Append(Masking.Apply(p.Text)).Append("\n\n");
            sb.Append("</file>\n");
        }
        return sb.ToString();
    }
}

/// <summary>Chat sessions of the assistant: kept per user, with files, a model per session and drafts confirmed from the thread.</summary>
public sealed class ChatService(ErpDbContext db, ErpContext ctx, AssistantService assistant, AiModels models, ChatFileReader reader, IFileStorage storage, IEnumerable<IFileScanner> scanners)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    /// <summary>Pictures sent with one question, the new ones and the latest of the chat together.</summary>
    public const int MaxPictures = 4;

    public async Task<List<ChatSessionInfo>> ListAsync(CancellationToken ct = default)
    {
        ctx.Require("ai.assistant.use");
        return await db.Set<AiChatSession>().AsNoTracking().Where(s => s.UserId == ctx.UserId).OrderByDescending(s => s.UpdatedAt).Take(200)
            .Select(s => new ChatSessionInfo(s.Id, s.Title, s.ModelKey, s.UpdatedAt)).ToListAsync(ct);
    }

    public async Task<ChatSessionInfo> CreateAsync(string? model = null, CancellationToken ct = default)
    {
        ctx.Require("ai.assistant.use");
        var now = DateTime.UtcNow;
        var s = new AiChatSession { UserId = ctx.UserId, ModelKey = models.Find(model)?.Key, CreatedAt = now, UpdatedAt = now };
        db.Add(s);
        await db.SaveChangesAsync(ct);
        return Info(s);
    }

    public async Task<ChatSessionDetail> GetAsync(Guid id, CancellationToken ct = default)
    {
        var s = await OwnAsync(id, ct);
        var messages = await db.Set<AiChatMessage>().AsNoTracking().Where(m => m.SessionId == id).OrderBy(m => m.At).ThenBy(m => m.Id).ToListAsync(ct);
        var files = (await db.Set<AiChatFile>().AsNoTracking().Where(f => f.SessionId == id).ToListAsync(ct)).ToLookup(f => f.MessageId);
        return new(Info(s), [.. messages.Select(m => Info(m, files[m.Id]))]);
    }

    public async Task<ChatSessionInfo> RenameAsync(Guid id, string title, CancellationToken ct = default)
    {
        var s = await OwnAsync(id, ct);
        title = title.Trim();
        if (title.Length is 0 or > 200) throw new ValidationException("The title must have 1 to 200 characters.");
        s.Title = title;
        await db.SaveChangesAsync(ct);
        return Info(s);
    }

    public async Task<ChatSessionInfo> SetModelAsync(Guid id, string model, CancellationToken ct = default)
    {
        var s = await OwnAsync(id, ct);
        s.ModelKey = models.Find(model)?.Key;
        await db.SaveChangesAsync(ct);
        return Info(s);
    }

    /// <summary>Removes the messages and files but keeps the session and its model.</summary>
    public async Task ClearAsync(Guid id, CancellationToken ct = default)
    {
        var s = await OwnAsync(id, ct);
        await RemoveContentAsync(id, ct);
        s.Title = "";
        s.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var s = await OwnAsync(id, ct);
        await RemoveContentAsync(id, ct);
        db.Remove(s);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Sends a question with its files. Nothing is kept when the model does not answer, so the user can simply try again.</summary>
    public async Task<ChatSessionDetail> AskAsync(Guid id, string question, IReadOnlyList<ChatUpload> uploads, string? model = null, CancellationToken ct = default)
    {
        var s = await OwnAsync(id, ct);
        question = question.Trim();
        if (question.Length > 4000 || (question.Length == 0 && uploads.Count == 0)) throw new ValidationException("The question must have 1 to 4000 characters.");
        if (uploads.Count > ChatFileReader.MaxFiles) throw new ValidationException($"Send at most {ChatFileReader.MaxFiles} files at a time.");
        var options = models.Find(model ?? s.ModelKey) ?? throw new BusinessRuleException("The assistant has no model configured. Set Ai:ApiKey and Ai:Model.");
        foreach (var u in uploads)
        {
            if (u.Data.Length is 0 || u.Data.LongLength > ChatFileReader.MaxSize) throw new ValidationException($"{u.Name} must be between 1 byte and 20 MB.");
            var kind = ChatFileReader.KindOf(u.Name);
            if (kind.Length == 0) throw new ValidationException($"Files of type '{Path.GetExtension(u.Name)}' are not allowed.");
            if (kind == "image" && !options.Vision) throw new ValidationException($"The model {options.Name} cannot read pictures. Choose another model.");
        }

        var now = DateTime.UtcNow;
        var mine = new AiChatMessage { SessionId = id, FromUser = true, Text = question, At = now };
        var files = new List<AiChatFile>();
        var pictures = new List<AIContent>();
        try
        {
            foreach (var u in uploads)
            {
                var name = Path.GetFileName(u.Name);
                var kind = ChatFileReader.KindOf(name);
                var text = kind == "document" ? await reader.ReadAsync(name, u.Data, ct) : null;
                foreach (var scanner in scanners)
                    if (await scanner.ScanAsync(new MemoryStream(u.Data, false), ct) is { } threat) throw new ValidationException($"The file was refused: {threat}.");
                var type = kind == "image" ? ChatFileReader.PictureType(name) : u.ContentType is { Length: > 0 } t ? t : "application/octet-stream";
                var saved = await storage.SaveAsync(new MemoryStream(u.Data, false), new FileMeta(ctx.TenantId, name, type), ct);
                files.Add(new AiChatFile { SessionId = id, MessageId = mine.Id, FileName = name, ContentType = type, Size = u.Data.Length, Kind = kind, StorageKey = saved.Key, Markdown = text });
                if (kind == "image") pictures.Add(new DataContent(u.Data, type));
            }

            // The conversation so far, as text. The latest pictures of the chat go along again (at most four), so a follow-up question
            // about a picture can still be answered; older ones are only named.
            var earlier = await db.Set<AiChatMessage>().AsNoTracking().Where(m => m.SessionId == id).OrderByDescending(m => m.At).ThenByDescending(m => m.Id).Take(12).ToListAsync(ct);
            var known = await db.Set<AiChatFile>().AsNoTracking().Where(f => f.SessionId == id).ToListAsync(ct);
            var named = known.ToLookup(f => f.MessageId);
            var conversation = new List<ChatMessage>();
            foreach (var m in Enumerable.Reverse(earlier))
            {
                var text = Masking.Apply(m.Text);
                if (named[m.Id].Any()) text += $"\n[attached: {string.Join(", ", named[m.Id].Select(f => f.FileName))}]";
                conversation.Add(new ChatMessage(m.FromUser ? ChatRole.User : ChatRole.Assistant, text));
            }

            // Every document of the session can answer, but only its pieces that match this question are sent.
            var documents = known.Where(f => f.Kind == "document" && f.Markdown is not null).Select(f => (f.FileName, f.Markdown!))
                .Concat(files.Where(f => f.Kind == "document").Select(f => (f.FileName, f.Markdown!))).ToList();
            var asked = question.Length > 0 ? question : "Look at the attached files.";
            var context = ChatContext.Render(ChatContext.Select(documents, asked + " " + (earlier.FirstOrDefault(m => m.FromUser)?.Text ?? "")));
            var contents = new List<AIContent> { new TextContent((context.Length > 0 ? context + "\n" : "") + Masking.Apply(asked)) };
            if (files.Count > 0) contents.Add(new TextContent($"[attached now: {string.Join(", ", files.Select(f => f.FileName))}]"));
            if (options.Vision)
                foreach (var f in known.Where(f => f.Kind == "image").OrderByDescending(f => f.Id).Take(Math.Max(0, MaxPictures - pictures.Count)).Reverse())
                {
                    await using var data = await storage.OpenReadAsync(new FileRef(f.StorageKey), ct);
                    using var copy = new MemoryStream();
                    await data.CopyToAsync(copy, ct);
                    contents.Add(new DataContent(copy.ToArray(), f.ContentType));
                }
            contents.AddRange(pictures);
            conversation.Add(new ChatMessage(ChatRole.User, contents));

            var reply = await assistant.ReplyAsync(options.Key, conversation, question.Length > 0 ? question : "[files] " + string.Join(", ", files.Select(f => f.FileName)), ct);
            var answer = new AiChatMessage
            {
                SessionId = id, FromUser = false, Text = reply.Text, Tools = string.Join(", ", reply.ToolsUsed), Model = options.Name, At = now.AddTicks(1),
                Proposal = reply.Proposal is { } p ? JsonSerializer.Serialize(p, Json) : null
            };
            db.Add(mine);
            db.AddRange(files);
            db.Add(answer);
            if (s.Title.Length == 0) s.Title = Title(question.Length > 0 ? question : string.Join(", ", files.Select(f => f.FileName)));
            (s.ModelKey, s.UpdatedAt) = (options.Key, DateTime.UtcNow);
            await db.SaveChangesAsync(ct);
            return await GetAsync(id, ct);
        }
        catch
        {
            foreach (var f in files)
                try { await storage.DeleteAsync(new FileRef(f.StorageKey), CancellationToken.None); } catch (Exception e) when (e is IOException or InvalidOperationException) { }
            throw;
        }
    }

    /// <summary>Creates the draft the assistant proposed in the message, through the normal permission checks, and remembers the link.</summary>
    public async Task<string> ConfirmAsync(Guid messageId, CancellationToken ct = default)
    {
        var m = await db.Set<AiChatMessage>().FirstOrDefaultAsync(x => x.Id == messageId, ct) ?? throw new NotFoundException("The message does not exist.");
        await OwnAsync(m.SessionId, ct);
        if (m.Link is { } done) return done;
        var p = m.Proposal is { } json ? JsonSerializer.Deserialize<Proposal>(json, Json) : null;
        if (p is null) throw new ValidationException("This message has no draft to create.");
        var created = await assistant.ConfirmAsync(p, ct);
        m.Link = $"/d/{p.Type}/{created["id"]}";
        await db.SaveChangesAsync(ct);
        return m.Link;
    }

    public async Task<(Stream Data, string ContentType, string FileName)> OpenFileAsync(Guid fileId, CancellationToken ct = default)
    {
        var f = await db.Set<AiChatFile>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == fileId, ct) ?? throw new NotFoundException("The file does not exist.");
        await OwnAsync(f.SessionId, ct);
        return (await storage.OpenReadAsync(new FileRef(f.StorageKey), ct), f.ContentType, f.FileName);
    }

    public static string Title(string text)
    {
        var line = text.ReplaceLineEndings(" ").Trim();
        return line.Length <= 60 ? line : line[..57].TrimEnd() + "…";
    }

    private async Task<AiChatSession> OwnAsync(Guid id, CancellationToken ct)
    {
        ctx.Require("ai.assistant.use");
        return await db.Set<AiChatSession>().FirstOrDefaultAsync(s => s.Id == id && s.UserId == ctx.UserId, ct) ?? throw new NotFoundException("The chat does not exist.");
    }

    private async Task RemoveContentAsync(Guid id, CancellationToken ct)
    {
        var files = await db.Set<AiChatFile>().Where(f => f.SessionId == id).ToListAsync(ct);
        foreach (var f in files)
            try { await storage.DeleteAsync(new FileRef(f.StorageKey), ct); } catch (Exception e) when (e is IOException or InvalidOperationException) { }
        db.RemoveRange(files);
        db.RemoveRange(await db.Set<AiChatMessage>().Where(m => m.SessionId == id).ToListAsync(ct));
    }

    private static ChatSessionInfo Info(AiChatSession s) => new(s.Id, s.Title, s.ModelKey, s.UpdatedAt);

    private static ChatMessageInfo Info(AiChatMessage m, IEnumerable<AiChatFile> files) => new(
        m.Id, m.FromUser, m.Text, m.Tools.Length > 0 ? m.Tools.Split(", ") : [], m.Model,
        m.Proposal is { } p ? JsonSerializer.Deserialize<Proposal>(p, Json) : null, m.Link, m.At,
        [.. files.Select(f => new ChatFileInfo(f.Id, f.FileName, f.ContentType, f.Size, f.Kind, f.Markdown?.Length ?? 0))]);
}
