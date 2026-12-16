using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Azure.Storage.Sas;
using BagusErp.Abstractions;
using Microsoft.Extensions.Configuration;

namespace BagusErp.Storage.AzureBlob;

public sealed class AzureBlobStorage(BlobContainerClient container) : IFileStorage
{
    public async Task<FileRef> SaveAsync(Stream data, FileMeta meta, CancellationToken ct)
    {
        var key = $"{meta.TenantId:N}/{DateTime.UtcNow:yyyyMM}/{Guid.CreateVersion7():N}{Path.GetExtension(meta.FileName).ToLowerInvariant()}";
        await container.GetBlobClient(key).UploadAsync(data, new BlobUploadOptions { HttpHeaders = new BlobHttpHeaders { ContentType = meta.ContentType } }, ct);
        return new FileRef(key);
    }

    public Task<Stream> OpenReadAsync(FileRef file, CancellationToken ct) => container.GetBlobClient(file.Key).OpenReadAsync(cancellationToken: ct);
    public Task DeleteAsync(FileRef file, CancellationToken ct) => container.DeleteBlobIfExistsAsync(file.Key, cancellationToken: ct);

    public Task<Uri?> GetTemporaryUrlAsync(FileRef file, TimeSpan ttl, CancellationToken ct)
    {
        var blob = container.GetBlobClient(file.Key);
        return Task.FromResult(blob.CanGenerateSasUri ? blob.GenerateSasUri(BlobSasPermissions.Read, DateTimeOffset.UtcNow + ttl) : null);
    }
}

public static class AzureBlobSetup
{
    /// <summary>Reads Storage:Azure (ConnectionString, Container).</summary>
    public static IServiceCollection AddAzureBlobStorage(this IServiceCollection services, IConfiguration config) => services.AddSingleton<IFileStorage>(_ =>
        new AzureBlobStorage(new BlobContainerClient(config["Storage:Azure:ConnectionString"], config["Storage:Azure:Container"] ?? "bagus-erp")));
}
