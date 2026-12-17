using BagusErp.Storage.Gcs;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using BagusErp.Abstractions;
using BagusErp.Email.Smtp;
using BagusErp.Kernel.Storage;
using BagusErp.Storage.AzureBlob;
using BagusErp.Storage.S3;
using Microsoft.Extensions.Configuration;

namespace BagusErp.Tests;

/// <summary>Real services instead of fakes. CI starts an S3 gateway, Azurite, ClamAV and Mailpit; each test is skipped when its variable is not set.</summary>
public class ServiceTests
{
    private static string Need(string name)
    {
        var v = Environment.GetEnvironmentVariable(name);
        Assert.SkipUnless(!string.IsNullOrEmpty(v), $"Set {name} to run against a real service.");
        return v!;
    }

    private static IConfiguration Config(params (string, string)[] values) => new ConfigurationBuilder().AddInMemoryCollection(values.Select(v => KeyValuePair.Create(v.Item1, (string?)v.Item2))).Build();

    private static async Task RoundTripAsync(IFileStorage storage)
    {
        var bytes = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("Faktur ✓ ", 50_000)));
        var file = await storage.SaveAsync(new MemoryStream(bytes), new FileMeta(Guid.NewGuid(), "Faktur Des.TXT", "text/plain"), default);
        Assert.EndsWith(".txt", file.Key);
        await using (var read = await storage.OpenReadAsync(file, default))
        {
            var copy = new MemoryStream();
            await read.CopyToAsync(copy);
            Assert.Equal(bytes, copy.ToArray());
        }
        using var http = new HttpClient();
        var url = await storage.GetTemporaryUrlAsync(file, TimeSpan.FromMinutes(5), default);
        Assert.Equal(bytes, await http.GetByteArrayAsync(url));
        Assert.False((await http.GetAsync(new UriBuilder(url!) { Query = "" }.Uri)).IsSuccessStatusCode); // private without the signature
        await storage.DeleteAsync(file, default);
        await Assert.ThrowsAnyAsync<Exception>(() => storage.OpenReadAsync(file, default));
    }

    [Fact]
    public async Task S3_compatible_storage()
    {
        var url = Need("BAGUS_S3_URL");
        var bucket = Environment.GetEnvironmentVariable("BAGUS_S3_BUCKET"); // an existing bucket; without it one is made
        var config = Config(("Storage:S3:ServiceUrl", url), ("Storage:S3:Bucket", bucket ?? "bagus"), ("Storage:S3:AccessKey", Need("BAGUS_S3_KEY")), ("Storage:S3:SecretKey", Need("BAGUS_S3_SECRET")));
        using var client = new Amazon.S3.AmazonS3Client(config["Storage:S3:AccessKey"], config["Storage:S3:SecretKey"], new Amazon.S3.AmazonS3Config { ServiceURL = url, ForcePathStyle = true });
        if (bucket is null) await client.PutBucketAsync("bagus");
        await using var sp = new ServiceCollection().AddS3Storage(config).BuildServiceProvider();
        await RoundTripAsync(sp.GetRequiredService<IFileStorage>());
    }

    [Fact]
    public async Task Google_cloud_storage_through_an_emulator()
    {
        // An emulator has no signing, so this covers saving, reading and deleting; signed links need a real bucket and a service account.
        var config = Config(("Storage:Gcs:ServiceUrl", Need("BAGUS_GCS_URL")), ("Storage:Gcs:Bucket", Environment.GetEnvironmentVariable("BAGUS_GCS_BUCKET") ?? "bagus"));
        await using var sp = new ServiceCollection().AddGcsStorage(config).BuildServiceProvider();
        var storage = sp.GetRequiredService<IFileStorage>();
        var bytes = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("Faktur ✓ ", 50_000)));
        var file = await storage.SaveAsync(new MemoryStream(bytes), new FileMeta(Guid.NewGuid(), "Faktur Des.TXT", "text/plain"), default);
        Assert.EndsWith(".txt", file.Key);
        await using (var read = await storage.OpenReadAsync(file, default))
        {
            var copy = new MemoryStream();
            await read.CopyToAsync(copy);
            Assert.Equal(bytes, copy.ToArray());
        }
        Assert.Null(await storage.GetTemporaryUrlAsync(file, TimeSpan.FromMinutes(5), default));
        await storage.DeleteAsync(file, default);
        await Assert.ThrowsAnyAsync<Exception>(() => storage.OpenReadAsync(file, default));
    }

    [Fact]
    public async Task Azure_blob_storage()
    {
        var connection = Need("BAGUS_AZURE_CONNECTION");
        var name = "bagus-erp-test-" + Guid.NewGuid().ToString("N")[..8];
        var container = new Azure.Storage.Blobs.BlobContainerClient(connection, name);
        await container.CreateAsync();
        try
        {
            await using var sp = new ServiceCollection().AddAzureBlobStorage(Config(("Storage:Azure:ConnectionString", connection), ("Storage:Azure:Container", name))).BuildServiceProvider();
            await RoundTripAsync(sp.GetRequiredService<IFileStorage>());
        }
        finally { await container.DeleteAsync(); }
    }

    [Fact]
    public async Task ClamAv_finds_the_test_virus()
    {
        var scanner = new ClamAvScanner(Config(("Antivirus:Host", Need("BAGUS_CLAMAV_HOST"))));
        Assert.Null(await scanner.ScanAsync(new MemoryStream(new byte[200_000]), default));
        // The EICAR test string, in two halves so that virus scanners leave this file alone
        var eicar = @"X5O!P%@AP[4\PZX54(P^)7CC)7}$" + "EICAR-STANDARD-ANTIVIRUS-TEST-FILE!$H+H*";
        Assert.Contains("eicar", (await scanner.ScanAsync(new MemoryStream(Encoding.ASCII.GetBytes(eicar)), default))!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Smtp_server_accepts_mail_with_login()
    {
        var host = Need("BAGUS_SMTP_HOST");
        var sender = new SmtpEmailSender(Config(("Email:Host", host), ("Email:Port", "1025"), ("Email:Security", "None"), ("Email:UserName", "erp"), ("Email:Password", "rahasia"), ("Email:From", "erp@contoh.example")));
        var subject = "Laporan ✓ " + Guid.NewGuid().ToString("N");
        await sender.SendAsync(new EmailMessage(["a@contoh.example", "b@contoh.example"], subject, "Isi", [new("laporan.pdf", "application/pdf", new byte[5000])]), default);
        using var http = new HttpClient { BaseAddress = new Uri($"http://{host}:8025") };
        var mail = (await http.GetFromJsonAsync<JsonObject>("/api/v1/messages"))!["messages"]!.AsArray().Single(m => m!["Subject"]!.ToString() == subject)!;
        Assert.Equal(1, (int)mail["Attachments"]!);
    }
}
