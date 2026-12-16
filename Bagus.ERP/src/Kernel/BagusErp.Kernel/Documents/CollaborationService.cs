using BagusErp.Abstractions;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Platform;
using Microsoft.EntityFrameworkCore;

namespace BagusErp.Kernel.Documents;

/// <summary>Comments, attachments, history and notifications.</summary>
public sealed class CollaborationService(ErpDbContext db, ErpContext ctx, TypeRegistry types, EntityService entities, IFileStorage storage, IEnumerable<IFileScanner> scanners)
{
    public const long MaxFileSize = 20 * 1024 * 1024;
    private static readonly HashSet<string> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase)
        { ".pdf", ".png", ".jpg", ".jpeg", ".webp", ".xlsx", ".xls", ".csv", ".docx", ".doc", ".txt", ".xml", ".zip", ".glb" };

    /// <summary>Loading the record applies the tenant, company and branch filters.</summary>
    private async Task CheckAsync(string key, Guid id, CancellationToken ct)
    {
        var type = types.Get(key);
        ctx.Require(type.Permission("read"));
        await entities.LoadAsync(type, id, ct);
    }

    public async Task<List<Comment>> CommentsAsync(string key, Guid id, CancellationToken ct = default)
    {
        await CheckAsync(key, id, ct);
        return await db.Set<Comment>().AsNoTracking().Where(c => c.RecordId == id).OrderByDescending(c => c.Id).ToListAsync(ct);
    }

    public async Task<Comment> CommentAsync(string key, Guid id, string text, CancellationToken ct = default)
    {
        await CheckAsync(key, id, ct);
        if (string.IsNullOrWhiteSpace(text) || text.Length > 4000) throw new ValidationException("Comment must have 1 to 4000 characters.");
        var c = new Comment { TypeKey = key, RecordId = id, Text = text.Trim(), Author = ctx.DisplayName, At = DateTime.UtcNow };
        db.Add(c);
        await db.SaveChangesAsync(ct);
        return c;
    }

    public async Task<List<AuditEntry>> HistoryAsync(string key, Guid id, CancellationToken ct = default)
    {
        await CheckAsync(key, id, ct);
        ctx.Require("platform.audit.read");
        return await db.Set<AuditEntry>().AsNoTracking().Where(a => a.EntityId == id).OrderByDescending(a => a.Id).Take(200).ToListAsync(ct);
    }

    public async Task<List<Attachment>> AttachmentsAsync(string key, Guid id, CancellationToken ct = default)
    {
        await CheckAsync(key, id, ct);
        return await db.Set<Attachment>().AsNoTracking().Where(a => a.RecordId == id).OrderBy(a => a.Id).ToListAsync(ct);
    }

    public async Task<Attachment> AttachAsync(string key, Guid id, string fileName, string contentType, Stream data, long size, CancellationToken ct = default)
    {
        await CheckAsync(key, id, ct);
        fileName = Path.GetFileName(fileName);
        if (size > MaxFileSize) throw new ValidationException("The file is larger than 20 MB.");
        if (!AllowedExtensions.Contains(Path.GetExtension(fileName))) throw new ValidationException($"Files of type '{Path.GetExtension(fileName)}' are not allowed.");
        // Buffered: the scanner and the storage both read it, and the real size counts, not the announced one.
        using var copy = new MemoryStream();
        var chunk = new byte[81920];
        for (int n; (n = await data.ReadAsync(chunk, ct)) > 0;)
        {
            copy.Write(chunk, 0, n);
            if (copy.Length > MaxFileSize) throw new ValidationException("The file is larger than 20 MB.");
        }
        size = copy.Length;
        foreach (var scanner in scanners)
        {
            copy.Position = 0;
            if (await scanner.ScanAsync(copy, ct) is { } threat) throw new ValidationException($"The file was refused: {threat}.");
        }
        copy.Position = 0;
        var file = await storage.SaveAsync(copy, new FileMeta(ctx.TenantId, fileName, contentType), ct);
        var a = new Attachment { TypeKey = key, RecordId = id, FileName = fileName, ContentType = contentType, Size = size, StorageKey = file.Key, UploadedBy = ctx.DisplayName, At = DateTime.UtcNow };
        db.Add(a);
        await db.SaveChangesAsync(ct);
        return a;
    }

    public async Task<(Attachment Info, Stream Data)> OpenAsync(Guid attachmentId, CancellationToken ct = default)
    {
        var a = await db.Set<Attachment>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == attachmentId, ct) ?? throw new NotFoundException("File was not found.");
        await CheckAsync(a.TypeKey, a.RecordId, ct);
        return (a, await storage.OpenReadAsync(new FileRef(a.StorageKey), ct));
    }

    public Task<List<Notification>> NotificationsAsync(CancellationToken ct = default)
    {
        var user = ctx.UserId;
        return db.Set<Notification>().AsNoTracking().Where(n => n.UserId == user).OrderByDescending(n => n.Id).Take(30).ToListAsync(ct);
    }

    public Task MarkReadAsync(CancellationToken ct = default)
    {
        var user = ctx.UserId;
        return db.Set<Notification>().Where(n => n.UserId == user && !n.Read).ExecuteUpdateAsync(s => s.SetProperty(x => x.Read, true), ct);
    }
}
