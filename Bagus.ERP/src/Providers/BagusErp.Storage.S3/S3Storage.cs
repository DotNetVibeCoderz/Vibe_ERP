using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using BagusErp.Abstractions;
using Microsoft.Extensions.Configuration;

namespace BagusErp.Storage.S3;

/// <summary>Amazon S3 and compatible servers such as MinIO and SeaweedFS.</summary>
public sealed class S3Storage(IAmazonS3 client, string bucket) : IFileStorage
{
    public async Task<FileRef> SaveAsync(Stream data, FileMeta meta, CancellationToken ct)
    {
        var key = $"{meta.TenantId:N}/{DateTime.UtcNow:yyyyMM}/{Guid.CreateVersion7():N}{Path.GetExtension(meta.FileName).ToLowerInvariant()}";
        await client.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = data, ContentType = meta.ContentType, AutoCloseStream = false }, ct);
        return new FileRef(key);
    }

    public async Task<Stream> OpenReadAsync(FileRef file, CancellationToken ct) => (await client.GetObjectAsync(bucket, file.Key, ct)).ResponseStream;
    public Task DeleteAsync(FileRef file, CancellationToken ct) => client.DeleteObjectAsync(bucket, file.Key, ct);

    public async Task<Uri?> GetTemporaryUrlAsync(FileRef file, TimeSpan ttl, CancellationToken ct) =>
        new(await client.GetPreSignedURLAsync(new GetPreSignedUrlRequest { BucketName = bucket, Key = file.Key, Expires = DateTime.UtcNow + ttl, Protocol = client.Config.ServiceURL?.StartsWith("http://", StringComparison.OrdinalIgnoreCase) == true ? Protocol.HTTP : Protocol.HTTPS }));
}

public static class S3Setup
{
    /// <summary>Reads Storage:S3 (Bucket, Region, ServiceUrl, AccessKey, SecretKey). Without keys the default AWS credential chain is used.</summary>
    public static IServiceCollection AddS3Storage(this IServiceCollection services, IConfiguration config) => services.AddSingleton<IFileStorage>(_ =>
    {
        var s = config.GetSection("Storage:S3");
        var options = new AmazonS3Config();
        if (s["ServiceUrl"] is { Length: > 0 } url) 
        {
            (options.ServiceURL, options.ForcePathStyle) = (url, true);
            // Older compatible servers, such as Ceph, refuse the checksum trailers that the SDK adds by default.
            (options.RequestChecksumCalculation, options.ResponseChecksumValidation) = (RequestChecksumCalculation.WHEN_REQUIRED, ResponseChecksumValidation.WHEN_REQUIRED);
        }
        else options.RegionEndpoint = Amazon.RegionEndpoint.GetBySystemName(s["Region"] ?? "ap-southeast-3");
        var client = s["AccessKey"] is { Length: > 0 } key ? new AmazonS3Client(key, s["SecretKey"], options) : new AmazonS3Client(options);
        return new S3Storage(client, s["Bucket"] ?? throw new InvalidOperationException("Set Storage:S3:Bucket."));
    });
}
