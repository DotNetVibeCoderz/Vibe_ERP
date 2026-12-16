using BagusErp.Abstractions;
using Microsoft.Extensions.Configuration;

namespace BagusErp.Kernel.Storage;

/// <summary>Stores files below one root folder, with a folder per tenant.</summary>
public sealed class FileSystemStorage(IConfiguration config) : IFileStorage
{
    private readonly string _root = Path.GetFullPath(config["Storage:Path"] ?? "data/files");

    public async Task<FileRef> SaveAsync(Stream data, FileMeta meta, CancellationToken ct)
    {
        var key = $"{meta.TenantId:N}/{DateTime.UtcNow:yyyyMM}/{Guid.CreateVersion7():N}{Path.GetExtension(meta.FileName).ToLowerInvariant()}";
        var path = Resolve(key);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await using var f = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous);
        await data.CopyToAsync(f, ct);
        return new FileRef(key);
    }

    public Task<Stream> OpenReadAsync(FileRef file, CancellationToken ct) =>
        Task.FromResult<Stream>(new FileStream(Resolve(file.Key), FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan));

    public Task DeleteAsync(FileRef file, CancellationToken ct) { File.Delete(Resolve(file.Key)); return Task.CompletedTask; }
    public Task<Uri?> GetTemporaryUrlAsync(FileRef file, TimeSpan ttl, CancellationToken ct) => Task.FromResult<Uri?>(null);

    private string Resolve(string key)
    {
        var path = Path.GetFullPath(Path.Combine(_root, key));
        return path.StartsWith(_root + Path.DirectorySeparatorChar, StringComparison.Ordinal) ? path : throw new ValidationException("File key is not valid.");
    }
}
