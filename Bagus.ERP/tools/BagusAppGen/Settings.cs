using System.Configuration;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace BagusAppGen;

public enum Provider { OpenAI, AzureOpenAI, Claude, Gemini, Ollama, DeepSeek }

public sealed class ProviderSettings
{
    /// <summary>Comma separated; the first one is used until another is picked.</summary>
    public string Models { get; set; } = "";
    public string Endpoint { get; set; } = "";
    public string ApiKey { get; set; } = "";
    public string[] ModelList => Models.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
    /// <summary>Enough is filled in to call it.</summary>
    public bool Ready(Provider p) => ModelList.Length > 0 && (p == Provider.Ollama || ApiKey.Length > 0) && (p != Provider.AzureOpenAI || Endpoint.Length > 0);
}

/// <summary>
/// All settings, kept in app.config in the user's application data folder: the program folder is often read-only, and other people on the
/// computer must not read the keys. Keys are encrypted for the Windows user; elsewhere only the owner may read the file.
/// </summary>
public sealed class Settings
{
    public const double DefaultTemperature = 0.2;
    private readonly string _file;

    public Dictionary<Provider, ProviderSettings> Providers { get; } = [];
    public Provider Provider { get; set; } = Provider.Claude;
    public string Model { get; set; } = "";
    public double Temperature { get; set; } = DefaultTemperature;
    /// <summary>Empty uses the built-in prompt.</summary>
    public string SystemPrompt { get; set; } = "";
    /// <summary>Only for an Anthropic key that is not tied to one workspace.</summary>
    public string ClaudeWorkspace { get; set; } = "";
    public string TavilyKey { get; set; } = "";
    public string ErpUrl { get; set; } = "http://localhost:5080";
    public string ErpClientId { get; set; } = "";
    public string ErpClientSecret { get; set; } = "";
    public string UiLanguage { get; set; } = "";
    /// <summary>System, Light or Dark.</summary>
    public string Theme { get; set; } = "System";
    public string ProgrammingLanguage { get; set; } = "C#";
    public bool LineNumbers { get; set; } = true;
    public bool ChatVisible { get; set; } = true;
    public double ChatWidth { get; set; } = 400;
    public double LogHeight { get; set; } = 170;
    public double FontSize { get; set; } = 14;
    public string LastProject { get; set; } = "";

    public static string DefaultFile => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BagusAppGen", "app.config");

    private static readonly Dictionary<Provider, (string Models, string Endpoint)> Defaults = new()
    {
        [Provider.OpenAI] = ("", "https://api.openai.com/v1"),
        [Provider.AzureOpenAI] = ("", ""),
        [Provider.Claude] = ("claude-opus-5-5, claude-sonnet-5-5, claude-haiku-5-5", "https://api.anthropic.com"),
        [Provider.Gemini] = ("", "https://generativelanguage.googleapis.com/v1beta/openai/"),
        [Provider.Ollama] = ("", "http://localhost:11434/v1"),
        [Provider.DeepSeek] = ("deepseek-chat, deepseek-reasoner", "https://api.deepseek.com/v1")
    };

    private Settings(string file) => _file = file;

    private static Configuration Open(string file) => ConfigurationManager.OpenMappedExeConfiguration(new ExeConfigurationFileMap { ExeConfigFilename = file }, ConfigurationUserLevel.None);

    public static Settings Load(string? file = null)
    {
        var s = new Settings(file ?? DefaultFile);
        KeyValueConfigurationCollection c;
        try { c = Open(s._file).AppSettings.Settings; }
        catch (ConfigurationErrorsException) { c = new(); } // a damaged file should not keep the program from starting
        string Text(string key, string fallback) => c[key]?.Value ?? fallback;
        double Number(string key, double fallback) => double.TryParse(c[key]?.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : fallback;
        bool Flag(string key, bool fallback) => bool.TryParse(c[key]?.Value, out var v) ? v : fallback;
        foreach (var p in Enum.GetValues<Provider>())
            s.Providers[p] = new() { Models = Text($"{p}.Models", Defaults[p].Models), Endpoint = Text($"{p}.Endpoint", Defaults[p].Endpoint), ApiKey = Unprotect(Text($"{p}.ApiKey", "")) };
        s.Provider = Enum.TryParse<Provider>(Text("Provider", ""), out var provider) ? provider : Provider.Claude;
        s.Model = Text("Model", s.Providers[s.Provider].ModelList.FirstOrDefault() ?? "");
        (s.Temperature, s.SystemPrompt) = (Math.Clamp(Number("Temperature", DefaultTemperature), 0, 2), Text("SystemPrompt", ""));
        s.ClaudeWorkspace = Text("Claude.Workspace", "");
        s.TavilyKey = Unprotect(Text("Tavily.ApiKey", ""));
        (s.ErpUrl, s.ErpClientId, s.ErpClientSecret) = (Text("Erp.Url", s.ErpUrl), Text("Erp.ClientId", ""), Unprotect(Text("Erp.ClientSecret", "")));
        (s.UiLanguage, s.Theme, s.ProgrammingLanguage, s.LastProject) = (Text("Ui.Language", ""), Text("Ui.Theme", "System"), Text("ProgrammingLanguage", "C#"), Text("LastProject", ""));
        (s.LineNumbers, s.ChatVisible) = (Flag("Editor.LineNumbers", true), Flag("Chat.Visible", true));
        (s.FontSize, s.ChatWidth, s.LogHeight) = (Math.Clamp(Number("Editor.FontSize", 14), 8, 40), Math.Clamp(Number("Chat.Width", 400), 280, 1200), Math.Clamp(Number("Logs.Height", 170), 60, 900));
        return s;
    }

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
        if (!OperatingSystem.IsWindows() && !File.Exists(_file)) { File.WriteAllText(_file, "<configuration />"); File.SetUnixFileMode(_file, UnixFileMode.UserRead | UnixFileMode.UserWrite); }
        Configuration config;
        try { config = Open(_file); }
        catch (ConfigurationErrorsException) { File.Move(_file, _file + ".damaged", true); config = Open(_file); }
        var c = config.AppSettings.Settings;
        void Set(string key, string value) { if (c[key] is { } e) e.Value = value; else c.Add(key, value); }
        string N(double v) => v.ToString(CultureInfo.InvariantCulture);
        foreach (var (p, v) in Providers) { Set($"{p}.Models", v.Models); Set($"{p}.Endpoint", v.Endpoint); Set($"{p}.ApiKey", Protect(v.ApiKey)); }
        Set("Provider", Provider.ToString()); Set("Model", Model); Set("Temperature", N(Temperature)); Set("SystemPrompt", SystemPrompt); Set("Tavily.ApiKey", Protect(TavilyKey));
        Set("Claude.Workspace", ClaudeWorkspace);
        Set("Erp.Url", ErpUrl); Set("Erp.ClientId", ErpClientId); Set("Erp.ClientSecret", Protect(ErpClientSecret));
        Set("Ui.Language", UiLanguage); Set("Ui.Theme", Theme); Set("ProgrammingLanguage", ProgrammingLanguage); Set("LastProject", LastProject);
        Set("Editor.LineNumbers", LineNumbers.ToString()); Set("Editor.FontSize", N(FontSize)); Set("Chat.Visible", ChatVisible.ToString()); Set("Chat.Width", N(ChatWidth)); Set("Logs.Height", N(LogHeight));
        config.Save(ConfigurationSaveMode.Minimal);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(_file, UnixFileMode.UserRead | UnixFileMode.UserWrite);
    }

    private const string Mark = "dpapi:";
    private static string Protect(string secret) => secret.Length == 0 || !OperatingSystem.IsWindows() ? secret : Mark + Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(secret), null, DataProtectionScope.CurrentUser));
    private static string Unprotect(string value)
    {
        if (!value.StartsWith(Mark)) return value;
        if (!OperatingSystem.IsWindows()) return "";
        try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(value[Mark.Length..]), null, DataProtectionScope.CurrentUser)); }
        catch (Exception e) when (e is CryptographicException or FormatException) { return ""; } // copied from another computer or user
    }
}
