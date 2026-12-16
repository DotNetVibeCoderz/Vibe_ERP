using System.IO.Compression;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using BagusErp.Abstractions;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Extending;
using BagusErp.Kernel.Platform;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace BagusErp.Kernel.Plugins;

public sealed record PluginInfo(string Name, string? Sha256, bool Live, bool Staged, bool HasPrevious, bool Removing);

/// <summary>
/// Installs plugins from a zip file. A plugin has full trust, so this is off unless Plugins:AllowUpload is true, and outside development
/// the file must also be listed in Plugins:Trusted. Changes are staged and take effect at the next start, because loaded files are in use.
/// </summary>
public sealed partial class PluginStore(ErpContext ctx, ErpDbContext db, IConfiguration config, IServiceProvider services)
{
    public const string Permission = "platform.plugins.update";
    private const long MaxSize = 100_000_000;
    internal const string Staged = ".staged", Previous = ".previous", RemoveMark = ".remove";
    [GeneratedRegex("^[A-Za-z][A-Za-z0-9_.]{0,99}$")] private static partial Regex Name();

    public bool Enabled => config.GetValue("Plugins:AllowUpload", false);
    private string Root => Path.GetFullPath(config["Plugins:Path"] ?? "plugins");
    private bool RequireTrust => services.GetService<IHostEnvironment>()?.IsDevelopment() != true;

    private void Guard()
    {
        ctx.Require(Permission);
        if (!Enabled) throw new BusinessRuleException("Installing plugins over the network is off. Set Plugins:AllowUpload to turn it on.");
    }

    private static string? Hash(string file) => File.Exists(file) ? Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(file))) : null;

    public List<PluginInfo> List()
    {
        ctx.Require(DevelopmentService.Read);
        string[] Names(string dir) => Directory.Exists(dir) ? [.. Directory.GetDirectories(dir).Select(d => Path.GetFileName(d)!).Where(n => n[0] != '.')] : [];
        var (live, staged, previous) = (Names(Root), Names(Path.Combine(Root, Staged)), Names(Path.Combine(Root, Previous)));
        return [.. live.Union(staged).Union(previous).Order().Select(n => new PluginInfo(n, Hash(Path.Combine(Root, n, n + ".dll")), live.Contains(n), staged.Contains(n), previous.Contains(n), File.Exists(Path.Combine(Root, Staged, n + RemoveMark))))];
    }

    public async Task<PluginInfo> StageAsync(string name, Stream zip, CancellationToken ct = default)
    {
        Guard();
        if (!Name().IsMatch(name) || name.EndsWith('.')) throw new ValidationException($"'{name}' is not a valid plugin name.");
        var buffer = new MemoryStream();
        await CopyAsync(zip, buffer, ct);
        var work = Path.Combine(Root, ".upload-" + Guid.NewGuid().ToString("N"));
        try
        {
            try
            {
                buffer.Position = 0;
                using var archive = new ZipArchive(buffer);
                if (archive.Entries.Count > 2000 || archive.Entries.Sum(e => e.Length) > MaxSize) throw new ValidationException("The plugin is too large.");
                Directory.CreateDirectory(work);
                archive.ExtractToDirectory(work); // refuses entries that leave the folder
            }
            catch (Exception e) when (e is InvalidDataException or IOException) { throw new ValidationException("The file is not a valid zip file."); }
            var dll = Path.Combine(work, name + ".dll");
            if (Hash(dll) is not { } hash) throw new ValidationException($"The zip file has no {name}.dll in its top folder.");
            if (RequireTrust && !(config.GetSection("Plugins:Trusted").Get<string[]>() ?? []).Contains(hash, StringComparer.OrdinalIgnoreCase))
                throw new BusinessRuleException($"The plugin is not trusted here. Review it, then add {hash} to Plugins:Trusted.");
            CheckVersion(dll);
            var target = Path.Combine(Root, Staged, name);
            if (Directory.Exists(target)) Directory.Delete(target, true);
            Directory.CreateDirectory(Path.Combine(Root, Staged));
            File.Delete(target + RemoveMark);
            Directory.Move(work, target);
            await AuditAsync("Staged", name, hash, ct);
            return new(name, hash, Directory.Exists(Path.Combine(Root, name)), true, Directory.Exists(Path.Combine(Root, Previous, name)), false);
        }
        finally { if (Directory.Exists(work)) Directory.Delete(work, true); }
    }

    /// <summary>Puts the version before the last update back at the next start.</summary>
    public async Task RollbackAsync(string name, CancellationToken ct = default)
    {
        Guard();
        var source = Path.Combine(Root, Previous, name);
        if (!Name().IsMatch(name) || !Directory.Exists(source)) throw new NotFoundException("There is no previous version of this plugin.");
        var target = Path.Combine(Root, Staged, name);
        if (Directory.Exists(target)) Directory.Delete(target, true);
        Directory.CreateDirectory(Path.Combine(Root, Staged));
        Directory.Move(source, target);
        await AuditAsync("RolledBack", name, "", ct);
    }

    /// <summary>Takes the plugin out at the next start. Its tables and data stay.</summary>
    public async Task RemoveAsync(string name, CancellationToken ct = default)
    {
        Guard();
        if (!Name().IsMatch(name) || !Directory.Exists(Path.Combine(Root, name))) throw new NotFoundException("There is no plugin with this name.");
        Directory.CreateDirectory(Path.Combine(Root, Staged));
        await File.WriteAllTextAsync(Path.Combine(Root, Staged, name + RemoveMark), "", ct);
        await AuditAsync("Removed", name, "", ct);
    }

    /// <summary>Stops the host so that its service manager starts it again with the staged plugins.</summary>
    public void Restart()
    {
        Guard();
        (services.GetService<IHostApplicationLifetime>() ?? throw new BusinessRuleException("This host cannot be restarted from here.")).StopApplication();
    }

    private async Task AuditAsync(string action, string name, string hash, CancellationToken ct)
    {
        db.Add(new AuditEntry { EntityType = "plugin", EntityId = Guid.Empty, Action = action, Changes = System.Text.Json.JsonSerializer.Serialize(new { name, hash }), UserName = ctx.UserName, Channel = ctx.Channel, At = DateTime.UtcNow });
        await db.SaveChangesAsync(ct);
    }

    private static async Task CopyAsync(Stream from, Stream to, CancellationToken ct)
    {
        var chunk = new byte[81920];
        for (int n; (n = await from.ReadAsync(chunk, ct)) > 0;)
        {
            if (to.Length + n > MaxSize) throw new ValidationException("The plugin is too large.");
            await to.WriteAsync(chunk.AsMemory(0, n), ct);
        }
    }

    /// <summary>Refuses a plugin that was built for a newer version of the ERP.</summary>
    private static void CheckVersion(string dll)
    {
        try
        {
            using var pe = new PEReader(File.OpenRead(dll));
            var md = pe.GetMetadataReader();
            var host = typeof(IErpModule).Assembly.GetName().Version!;
            foreach (var r in md.AssemblyReferences.Select(md.GetAssemblyReference))
                if (md.GetString(r.Name).StartsWith("BagusErp.") && (r.Version.Major, r.Version.Minor).CompareTo((host.Major, host.Minor)) > 0 && typeof(PluginStore).Assembly.GetReferencedAssemblies().Append(typeof(PluginStore).Assembly.GetName()).Any(a => a.Name == md.GetString(r.Name)))
                    throw new ValidationException($"The plugin was built for Bagus ERP {r.Version.ToString(3)}; this server runs {host.ToString(3)}.");
        }
        catch (Exception e) when (e is BadImageFormatException or InvalidOperationException) { throw new ValidationException("The plugin is not a .NET library."); }
    }

    /// <summary>Called at start, before any plugin is loaded.</summary>
    internal static void ApplyStaged(string root)
    {
        var staged = Path.Combine(root, Staged);
        if (!Directory.Exists(staged)) return;
        foreach (var mark in Directory.GetFiles(staged, "*" + RemoveMark)) Move(Path.GetFileNameWithoutExtension(mark), null, mark);
        foreach (var dir in Directory.GetDirectories(staged)) Move(Path.GetFileName(dir), dir, null);

        void Move(string name, string? source, string? mark)
        {
            var (live, previous) = (Path.Combine(root, name), Path.Combine(root, Previous, name));
            try
            {
                if (Directory.Exists(live))
                {
                    if (Directory.Exists(previous)) Directory.Delete(previous, true);
                    Directory.CreateDirectory(Path.Combine(root, Previous));
                    Directory.Move(live, previous);
                }
                if (source is not null) Directory.Move(source, live);
                if (mark is not null) File.Delete(mark);
            }
            // Another process may still use the files. The old version keeps running and the change waits for the next start.
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Console.Error.WriteLine($"Plugin '{name}' could not be changed: {e.Message}"); }
        }
    }
}
