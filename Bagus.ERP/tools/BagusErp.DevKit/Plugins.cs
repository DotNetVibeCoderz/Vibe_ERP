using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using BagusErp.Client;

namespace BagusErp.DevKit;

public static class Plugins
{
    /// <summary>Publishes a plugin into a folder the ERP can load from, and returns that folder.</summary>
    public static async Task<string> PublishAsync(ErpProject project, string plugins, Action<string> output, string configuration = "Release", CancellationToken ct = default)
    {
        var name = project.Plugin ?? throw new InvalidOperationException("This project is not a plugin: bagus.json has no \"plugin\".");
        var source = new[] { Path.Combine(project.Folder, name, name + ".csproj"), Path.Combine(project.Folder, name + ".csproj") }.FirstOrDefault(File.Exists) ?? throw new InvalidOperationException($"{name}.csproj was not found.");
        var target = Path.Combine(plugins, name);
        if (Directory.Exists(target)) Directory.Delete(target, true);
        if (await Shell.RunAsync("dotnet", ["publish", source, "-c", configuration, "-o", target, "--nologo", "-v", "quiet"], project.Folder, output, ct: ct) != 0) throw new InvalidOperationException("The plugin could not be built.");
        return target;
    }

    public static byte[] Zip(string folder)
    {
        using var data = new MemoryStream();
        ZipFile.CreateFromDirectory(folder, data);
        return data.ToArray();
    }

    public static string Hash(string folder) => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Path.Combine(folder, Path.GetFileName(folder) + ".dll"))));

    /// <summary>Builds a plugin and stages it on a server. It becomes active at the next start of the server.</summary>
    public static async Task<JsonObject> DeployAsync(ErpProject project, BagusClient erp, bool restart, Action<string> output, CancellationToken ct = default)
    {
        var work = Directory.CreateTempSubdirectory("bagus-").FullName;
        try
        {
            var folder = await PublishAsync(project, work, output, ct: ct);
            output($"SHA-256 {Hash(folder)}");
            var result = await erp.StagePluginAsync(project.Plugin!, Zip(folder), ct);
            output(restart ? "Uploaded. The server restarts now." : "Uploaded. It becomes active when the server starts again.");
            if (restart) await erp.JsonAsync(HttpMethod.Post, "plugins/restart", null, ct);
            return result;
        }
        finally { Directory.Delete(work, true); }
    }
}

/// <summary>Workflows as files, so they can be kept in source control. Steps are written as JSON instead of text.</summary>
public static class WorkflowFiles
{
    private static readonly string[] Server = ["id", "version", "nextRunAt", "ownerId", "draft", "revision", "hookKey", "companyId", "createdAt", "createdBy", "updatedAt", "updatedBy"];
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static async Task<(JsonObject Record, bool Created)> PushAsync(BagusClient erp, string text, CancellationToken ct = default)
    {
        var w = JsonNode.Parse(text, documentOptions: new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }) as JsonObject ?? throw new InvalidOperationException("A workflow file is one JSON object.");
        var code = w["code"]?.ToString() ?? throw new InvalidOperationException("A workflow file needs a \"code\".");
        if (w["steps"] is JsonArray or JsonObject) w["steps"] = w["steps"]!.ToJsonString();
        var known = (await erp.ListAsync("workflows", new() { Take = 50, Filters = new Dictionary<string, string> { ["code"] = "=" + code } }, ct)).Items.FirstOrDefault(x => x["code"]?.ToString() == code);
        return known is null ? (await erp.CreateAsync("workflows", w, ct: ct), true) : (await erp.UpdateAsync("workflows", known["id"]!.ToString(), w, ct), false);
    }

    public static string ToFile(JsonObject record)
    {
        var w = new JsonObject(record.Where(p => !Server.Contains(p.Key) && p.Value is not null && !(p.Key == "custom" && p.Value is JsonObject { Count: 0 })).Select(p => KeyValuePair.Create(p.Key, p.Value?.DeepClone())));
        if (w["steps"] is JsonValue v) w["steps"] = JsonNode.Parse(v.ToString());
        foreach (var n in (w["steps"] as JsonObject)?["nodes"] as JsonArray ?? []) if (n is JsonObject o) foreach (var empty in o.Where(p => p.Value is null || p.Key is "target" && p.Value.ToString() == "" || p.Key == "retry" && p.Value.ToString() == "0").Select(p => p.Key).ToList()) o.Remove(empty);
        return w.ToJsonString(Json) + "\n";
    }
}
