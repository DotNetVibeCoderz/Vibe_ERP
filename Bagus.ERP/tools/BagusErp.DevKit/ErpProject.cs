using System.Text.Json;

namespace BagusErp.DevKit;

/// <summary>A project folder and the commands from its bagus.json.</summary>
public sealed record ErpProject(string Folder, string Language, string Kind, string? Setup = null, string? Build = null, string? Test = null, string? Run = null, string? Deploy = null, string? Url = null, string? Plugin = null)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true, DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private sealed record FileModel(string? Language, string? Kind, string? Setup, string? Build, string? Test, string? Run, string? Deploy, string? Url, string? Plugin);

    /// <summary>Project of a folder: bagus.json, or sensible commands when the folder has a known kind of project. Null when neither is there.</summary>
    public static ErpProject? Open(string folder)
    {
        folder = Path.GetFullPath(folder);
        if (!Directory.Exists(folder)) return null;
        var file = Path.Combine(folder, "bagus.json");
        if (File.Exists(file))
        {
            var m = JsonSerializer.Deserialize<FileModel>(File.ReadAllText(file), Json) ?? throw new JsonException("bagus.json is empty.");
            return new(folder, m.Language ?? "C#", m.Kind ?? "app", m.Setup, m.Build, m.Test, m.Run, m.Deploy, m.Url, m.Plugin);
        }
        bool Has(string pattern) => Directory.EnumerateFiles(folder, pattern).Any();
        if (Has("*.slnx") || Has("*.sln") || Has("*.csproj")) return new(folder, "C#", "app", null, "dotnet build", null, "dotnet run");
        if (Has("package.json")) return new(folder, "TypeScript", "app", "npm install", null, null, "npm start");
        if (Has("go.mod")) return new(folder, "Go", "app", "go mod tidy", "go vet ./...", null, "go run .");
        if (Has("main.py")) return new(folder, "Python", "app", null, "python -m compileall -q .", null, "python main.py");
        return null;
    }

    /// <summary>The nearest project at or above a folder.</summary>
    public static ErpProject Find(string folder)
    {
        for (var d = new DirectoryInfo(Path.GetFullPath(folder)); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "bagus.json"))) return Open(d.FullName)!;
        return Open(folder) ?? throw new InvalidOperationException("There is no bagus.json in this folder or above it. Create a project with 'bagus new'.");
    }

    public void Save() => File.WriteAllText(Path.Combine(Folder, "bagus.json"), JsonSerializer.Serialize(new FileModel(Language, Kind, Setup, Build, Test, Run, Deploy, Url, Plugin), Json) + "\n");
}
