using BagusAppGen.Ai;
using BagusErp.DevKit;

namespace BagusAppGen.Tests;

/// <summary>Costs money, so it runs only with BAGUS_AI_KEY and BAGUS_AI_MODEL (and BAGUS_AI_PROVIDER, BAGUS_AI_ENDPOINT). BAGUS_FEED is a NuGet folder with the packages of this version, until they are published.</summary>
public class LiveTests(UiFixture f, ITestOutputHelper output) : IClassFixture<UiFixture>
{
    private sealed class Host(string folder, Settings settings, ITestOutputHelper output) : IJackHost
    {
        public Workspace Workspace { get; } = new();
        public Settings Settings => settings;
        public void Log(string line) { }
        public Task<bool> ApproveAsync(string title, string detail, CancellationToken ct) { output.WriteLine("  refused command: " + detail); return Task.FromResult(false); }
        public string ProjectsFolder => folder;
        public Task OpenProjectAsync(string f) { Workspace.Open(f); return Task.CompletedTask; }
    }

    private sealed class View(ITestOutputHelper output) : IJackView
    {
        public void Text(string delta) => output.Write(delta);
        public Action<bool, string> Step(string function, string subject) => (ok, result) => output.WriteLine($"\n[{(ok ? "ok" : "failed")}] {function} {subject}" + (ok ? "" : "\n" + (result.Length > 1500 ? result[^1500..] : result)));
    }

    [Fact]
    public async Task Jack_builds_a_plugin_that_compiles_and_passes_its_tests()
    {
        static string? get(string name) => Environment.GetEnvironmentVariable(name);
        Assert.SkipWhen(string.IsNullOrEmpty(get("BAGUS_AI_KEY")), "BAGUS_AI_KEY is not set.");
        var s = f.NewSettings();
        s.Provider = Enum.Parse<Provider>(get("BAGUS_AI_PROVIDER") ?? "OpenAI");
        s.Model = get("BAGUS_AI_MODEL")!;
        (s.Providers[s.Provider].ApiKey, s.Providers[s.Provider].Models) = (get("BAGUS_AI_KEY")!, s.Model);
        s.ClaudeWorkspace = get("BAGUS_AI_WORKSPACE") ?? "";
        if (get("BAGUS_AI_ENDPOINT") is { Length: > 0 } endpoint) s.Providers[s.Provider].Endpoint = endpoint;
        if (get("BAGUS_FEED") is { Length: > 0 } feed) File.WriteAllText(Path.Combine(f.Folder, "nuget.config"), $"<configuration><packageSources><add key=\"local\" value=\"{feed}\" /></packageSources></configuration>");
        var host = new Host(f.Folder, s, output);
        using var web = new Web();
        var jack = new Jack(host, new Tools(host, web));
        await jack.AskAsync("Buat plugin bernama Service untuk mencatat servis kendaraan: plat nomor, tanggal servis, biaya, dan tanggal servis berikutnya yang harus setelah tanggal servis. Tambahkan web part di dasbor berisi kendaraan yang servis berikutnya jatuh dalam 14 hari, dan pengujian untuk aturannya. Hapus contoh bawaan yang tidak dipakai. Build dan uji sampai berhasil.", [], "C#", new View(output), TestContext.Current.CancellationToken);
        output.WriteLine($"\n{jack.InputTokens} tokens in, {jack.OutputTokens} out");

        var p = host.Workspace.Project!;
        Assert.Equal("Service", Path.GetFileName(p.Folder.TrimEnd(Path.DirectorySeparatorChar)));
        Assert.Equal(0, await Shell.RunAsync(p.Build!, p.Folder, output.WriteLine));
        Assert.Equal(0, await Shell.RunAsync(p.Test!, p.Folder, output.WriteLine));
        foreach (var file in host.Workspace.Files().Where(x => x.EndsWith(".cs") || x.EndsWith(".razor"))) output.WriteLine($"=== {file}\n{File.ReadAllText(Path.Combine(p.Folder, file))}");
    }
}
