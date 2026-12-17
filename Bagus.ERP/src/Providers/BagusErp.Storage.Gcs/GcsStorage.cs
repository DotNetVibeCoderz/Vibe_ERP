using BagusErp.Abstractions;
using Google.Apis.Auth.OAuth2;
using Google.Cloud.Storage.V1;
using Microsoft.Extensions.Configuration;

namespace BagusErp.Storage.Gcs;

/// <summary>Google Cloud Storage. Temporary links are signed when the credentials can sign (a service account key); otherwise there are none and files go through the server.</summary>
public sealed class GcsStorage(StorageClient client, string bucket, UrlSigner? signer) : IFileStorage
{
    public async Task<FileRef> SaveAsync(Stream data, FileMeta meta, CancellationToken ct)
    {
        var key = $"{meta.TenantId:N}/{DateTime.UtcNow:yyyyMM}/{Guid.CreateVersion7():N}{Path.GetExtension(meta.FileName).ToLowerInvariant()}";
        await client.UploadObjectAsync(bucket, key, meta.ContentType, data, cancellationToken: ct);
        return new FileRef(key);
    }

    public async Task<Stream> OpenReadAsync(FileRef file, CancellationToken ct)
    {
        var copy = new MemoryStream();
        await client.DownloadObjectAsync(bucket, file.Key, copy, cancellationToken: ct);
        copy.Position = 0;
        return copy;
    }

    public Task DeleteAsync(FileRef file, CancellationToken ct) => client.DeleteObjectAsync(bucket, file.Key, cancellationToken: ct);

    public async Task<Uri?> GetTemporaryUrlAsync(FileRef file, TimeSpan ttl, CancellationToken ct) =>
        signer is null ? null : new Uri(await signer.SignAsync(bucket, file.Key, ttl, HttpMethod.Get, cancellationToken: ct));
}

public static class GcsSetup
{
    /// <summary>
    /// Reads Storage:Gcs (Bucket, CredentialsFile, ServiceUrl). Without a credentials file the application default credentials are used,
    /// such as the service account of the machine. ServiceUrl points to an emulator.
    /// </summary>
    public static IServiceCollection AddGcsStorage(this IServiceCollection services, IConfiguration config) => services.AddSingleton<IFileStorage>(_ =>
    {
        var s = config.GetSection("Storage:Gcs");
        var bucket = s["Bucket"] ?? throw new InvalidOperationException("Set Storage:Gcs:Bucket.");
        if (s["ServiceUrl"] is { Length: > 0 } url)
            return new GcsStorage(new StorageClientBuilder { BaseUri = url.TrimEnd('/') + "/storage/v1/", UnauthenticatedAccess = true }.Build(), bucket, null);
        var credential = s["CredentialsFile"] is { Length: > 0 } file ? CredentialFactory.FromFile<ServiceAccountCredential>(file).ToGoogleCredential() : GoogleCredential.GetApplicationDefault();
        UrlSigner? signer = credential.UnderlyingCredential is ServiceAccountCredential account ? UrlSigner.FromCredential(account) : null;
        return new GcsStorage(StorageClient.Create(credential), bucket, signer);
    });
}
