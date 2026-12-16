using System.Buffers.Binary;
using System.Net.Sockets;
using System.Text;
using BagusErp.Abstractions;
using Microsoft.Extensions.Configuration;

namespace BagusErp.Kernel.Storage;

/// <summary>Scans uploads with a ClamAV daemon (INSTREAM command). Set Antivirus:Host to use it.</summary>
public sealed class ClamAvScanner(IConfiguration config) : IFileScanner
{
    public async Task<string?> ScanAsync(Stream data, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(60));
        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync(config["Antivirus:Host"]!, config.GetValue("Antivirus:Port", 3310), limit.Token);
            await using var net = client.GetStream();
            await net.WriteAsync("zINSTREAM\0"u8.ToArray(), limit.Token);
            var buffer = new byte[64 * 1024 + 4];
            int read;
            while ((read = await data.ReadAsync(buffer.AsMemory(4), limit.Token)) > 0)
            {
                BinaryPrimitives.WriteInt32BigEndian(buffer, read);
                await net.WriteAsync(buffer.AsMemory(0, read + 4), limit.Token);
            }
            await net.WriteAsync(new byte[4], limit.Token);
            using var reader = new StreamReader(net, Encoding.UTF8);
            var reply = (await reader.ReadToEndAsync(limit.Token)).Trim('\0', '\n', ' ');
            if (reply.EndsWith(" OK")) return null;
            if (reply.EndsWith(" FOUND")) return reply["stream: ".Length..^" FOUND".Length];
            throw new IOException($"Unexpected scanner reply: {reply}");
        }
        catch (Exception e) when (e is SocketException or IOException || (e is OperationCanceledException && !ct.IsCancellationRequested))
        {
            // A file that could not be checked is not stored.
            throw new BusinessRuleException("The virus scanner is not available. Try again later.");
        }
    }
}
