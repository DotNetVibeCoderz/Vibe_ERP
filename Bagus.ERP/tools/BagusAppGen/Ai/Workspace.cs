using System.Text;
using BagusErp.DevKit;

namespace BagusAppGen.Ai;

/// <summary>The open project as the assistant may see it. Paths cannot leave the folder, and files with secrets stay out of the conversation.</summary>
public sealed class Workspace
{
    private static readonly string[] Skip = ["bin", "obj", "node_modules", ".git", ".vs", ".bagus", "__pycache__", ".venv", "out", "publish"];
    public const int MaxFile = 400_000;

    public string? Folder { get; private set; }
    public ErpProject? Project { get; private set; }
    /// <summary>Content before the current turn, by path; null when the file is new. Used for undo.</summary>
    public Dictionary<string, string?> Changes { get; private set; } = [];
    public event Action<string>? FileChanged;

    public void Open(string? folder) { (Folder, Project, Changes) = (folder is null ? null : Path.GetFullPath(folder), folder is null ? null : ErpProject.Open(folder), []); }
    public void Reload() => Project = Folder is null ? null : ErpProject.Open(Folder);
    public void BeginTurn() => Changes = [];

    private string Root => Folder ?? throw new InvalidOperationException("No project is open. Create one first.");

    public string Full(string path)
    {
        var full = Path.GetFullPath(Path.Combine(Root, path));
        var relative = Path.GetRelativePath(Root, full);
        if (relative.StartsWith("..") || Path.IsPathRooted(relative)) throw new InvalidOperationException("The path is outside the project.");
        // A link inside the project may point elsewhere.
        for (var p = full; p.Length > Root.Length; p = Path.GetDirectoryName(p)!)
            if ((File.Exists(p) || Directory.Exists(p)) && File.GetAttributes(p).HasFlag(FileAttributes.ReparsePoint)) throw new InvalidOperationException("Links are not followed.");
        return full;
    }

    public static bool Secret(string path)
    {
        var name = Path.GetFileName(path);
        return (name.StartsWith(".env", StringComparison.OrdinalIgnoreCase) && name != ".env.example") || name.Equals("appsettings.Local.json", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".pem", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".pfx", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".key", StringComparison.OrdinalIgnoreCase);
    }

    private string Visible(string path)
    {
        var full = Full(path);
        if (Secret(full)) throw new InvalidOperationException("This file can hold secrets and is not shared with the assistant.");
        return full;
    }

    public static bool Skipped(string name) => Skip.Contains(name, StringComparer.OrdinalIgnoreCase);

    public IEnumerable<string> Files(string? folder = null)
    {
        var pending = new Stack<string>([folder ?? Root]);
        while (pending.TryPop(out var d))
        {
            foreach (var f in Directory.EnumerateFiles(d).Order()) yield return Path.GetRelativePath(Root, f).Replace('\\', '/');
            foreach (var s in Directory.EnumerateDirectories(d).OrderDescending()) if (!Skipped(Path.GetFileName(s)) && !File.GetAttributes(s).HasFlag(FileAttributes.ReparsePoint)) pending.Push(s);
        }
    }

    public string Read(string path)
    {
        var full = Visible(path);
        if (!File.Exists(full)) throw new InvalidOperationException($"{path} does not exist.");
        if (new FileInfo(full).Length > MaxFile) throw new InvalidOperationException($"{path} is too large.");
        return File.ReadAllText(full);
    }

    public void Write(string path, string? text)
    {
        var full = Visible(path);
        var key = Path.GetRelativePath(Root, full).Replace('\\', '/');
        Changes.TryAdd(key, File.Exists(full) ? File.ReadAllText(full) : null);
        if (text is null) File.Delete(full);
        else { Directory.CreateDirectory(Path.GetDirectoryName(full)!); File.WriteAllText(full, text, new UTF8Encoding(false)); }
        FileChanged?.Invoke(full);
    }

    /// <summary>Puts every file of a turn back as it was.</summary>
    public void Undo(IReadOnlyDictionary<string, string?> changes)
    {
        foreach (var (path, before) in changes) { var full = Full(path); if (before is null) File.Delete(full); else File.WriteAllText(full, before, new UTF8Encoding(false)); FileChanged?.Invoke(full); }
    }
}
