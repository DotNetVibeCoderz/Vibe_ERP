using System.IO.Compression;
using System.Reflection;

namespace BagusErp.DevKit;

/// <summary>A local ERP with sample data for development. The program is downloaded once from the GitHub release of the same version.</summary>
public static class DevHost
{
    public static string Version { get; } = typeof(DevHost).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];
    public static string Download => $"https://github.com/DotNetVibeCoderz/Vibe_ERP/releases/download/bagus-erp-v{Version}/bagus-erp-host-{Version}.zip";
    private static string Cache => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BagusErp", "hosts");

    /// <summary>Folder with BagusErp.Web.dll: BAGUS_HOST when set, otherwise the downloaded release.</summary>
    public static async Task<string> FolderAsync(Action<string> output, CancellationToken ct = default)
    {
        if (Environment.GetEnvironmentVariable("BAGUS_HOST") is { Length: > 0 } own)
            return File.Exists(Path.Combine(own, "BagusErp.Web.dll")) ? Path.GetFullPath(own) : throw new InvalidOperationException("BAGUS_HOST has no BagusErp.Web.dll.");
        var target = Path.Combine(Cache, Version);
        if (File.Exists(Path.Combine(target, "BagusErp.Web.dll"))) return target;
        output($"Downloading Bagus ERP {Version} (once)…");
        Directory.CreateDirectory(Cache);
        var work = Path.Combine(Cache, "." + Guid.NewGuid().ToString("N"));
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(15) };
            using (var file = new FileStream(work + ".zip", FileMode.CreateNew))
            {
                using var r = await http.GetAsync(Download, HttpCompletionOption.ResponseHeadersRead, ct);
                if (!r.IsSuccessStatusCode) throw new InvalidOperationException($"{Download} answered {(int)r.StatusCode}. Set BAGUS_HOST to the publish folder of BagusErp.Web to use your own build.");
                await r.Content.CopyToAsync(file, ct);
            }
            ZipFile.ExtractToDirectory(work + ".zip", work);
            Directory.Move(work, target);
            return target;
        }
        finally
        {
            File.Delete(work + ".zip");
            if (Directory.Exists(work)) Directory.Delete(work, true);
        }
    }

    /// <summary>Runs the ERP until <paramref name="ct"/> is cancelled. Data and plugins stay in .bagus inside <paramref name="folder"/>.</summary>
    public static async Task<int> RunAsync(string folder, string url, Action<string> output, bool sample = true, CancellationToken ct = default)
    {
        var host = await FolderAsync(output, ct);
        var data = Path.Combine(Path.GetFullPath(folder), ".bagus");
        Directory.CreateDirectory(data);
        await File.WriteAllTextAsync(Path.Combine(data, ".gitignore"), "*\n", ct);
        var settings = new Dictionary<string, string?>
        {
            ["ASPNETCORE_ENVIRONMENT"] = "Development", ["ASPNETCORE_URLS"] = url, ["Database__Provider"] = "Sqlite", ["ConnectionStrings__Default"] = $"Data Source={Path.Combine(data, "erp.db")}",
            ["Storage__Path"] = Path.Combine(data, "files"), ["DataProtection__Path"] = Path.Combine(data, "keys"), ["Plugins__Path"] = Path.Combine(data, "plugins"), ["Plugins__AllowUpload"] = "true",
            ["Demo__Enabled"] = sample ? "true" : "false", ["Setup__AdminPassword"] = "Demo12345!"
        };
        return await Shell.RunAsync("dotnet", [Path.Combine(host, "BagusErp.Web.dll")], host, output, settings, ct);
    }
}
