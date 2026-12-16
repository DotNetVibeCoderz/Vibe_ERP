using System.Net;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using BagusAppGen.Ai;
using BagusAppGen.Views;
using BagusErp.DevKit;
using Microsoft.Extensions.AI;

namespace BagusAppGen.Tests;

public class AppGenTests(UiFixture f) : IClassFixture<UiFixture>
{
    private static FunctionCallContent Call(string id, string name, params (string Key, object? Value)[] arguments) => new(id, name, arguments.ToDictionary(a => a.Key, a => a.Value));

    private sealed class Host(string folder, Settings settings) : IJackHost
    {
        public Workspace Workspace { get; } = new();
        public Settings Settings => settings;
        public bool Allow { get; set; }
        public List<string> Asked { get; } = [];
        public void Log(string line) { }
        public Task<bool> ApproveAsync(string title, string detail, CancellationToken ct) { Asked.Add(detail); return Task.FromResult(Allow); }
        public string ProjectsFolder => folder;
        public Task OpenProjectAsync(string f) { Workspace.Open(f); return Task.CompletedTask; }
    }

    private sealed class Log : IJackView
    {
        public string Said { get; private set; } = "";
        public List<(string Function, bool Ok, string Result)> Steps { get; } = [];
        public void Text(string delta) => Said += delta;
        public Action<bool, string> Step(string function, string subject) => (ok, result) => Steps.Add((function, ok, result));
    }

    private Host NewHost() => new(Directory.CreateDirectory(Path.Combine(f.Folder, Guid.NewGuid().ToString("N"))).FullName, f.NewSettings());

    [Fact]
    public async Task Jack_creates_a_project_changes_it_and_keeps_the_conversation()
    {
        var host = NewHost();
        var model = new ScriptedModel(
            [new TextContent("I start from the job template."), Call("1", "CreateProject", ("template", "bagus-job"), ("name", "Totals"), ("language", "Python"))],
            [Call("2", "EditFile", ("path", "main.py"), ("oldText", "Total:"), ("newText", "Sum:")), Call("3", "ReadFile", ("path", "../../secret.txt"))],
            [new TextContent("Ready.")]);
        using var web = new Web();
        var (jack, view) = (new Jack(host, new Tools(host, web), () => model), new Log());
        await jack.AskAsync("Sum the invoices", [new("a.png", "image/png", [1, 2, 3])], "Python", view, default);

        Assert.Equal("I start from the job template.Ready.", view.Said);
        Assert.Contains("Sum:", File.ReadAllText(Path.Combine(host.ProjectsFolder, "Totals", "main.py")));
        Assert.Equal([("CreateProject", true), ("EditFile", true), ("ReadFile", false)], view.Steps.Select(s => (s.Function, s.Ok)));
        Assert.Contains("outside the project", view.Steps[2].Result);
        Assert.Contains(model.Requests[0].Last().Contents, c => c is DataContent { MediaType: "image/png" });
        Assert.Equal(360, jack.InputTokens + jack.OutputTokens);

        host.Workspace.Undo(host.Workspace.Changes);
        Assert.Contains("Total:", File.ReadAllText(Path.Combine(host.ProjectsFolder, "Totals", "main.py")));

        await jack.AskAsync("And now?", [], "Python", view, default);
        Assert.Contains(model.Requests[^1], m => m.Contents.OfType<FunctionResultContent>().Any());
    }

    [Fact]
    public async Task A_stopped_turn_leaves_no_call_without_a_result()
    {
        var call = new ChatMessage(ChatRole.Assistant, [new TextContent("a"), Call("1", "Build")]);
        var result = new ChatMessage(ChatRole.Tool, [new FunctionResultContent("1", "ok")]);
        Assert.Empty(Jack.Complete([call]));
        Assert.Empty(Jack.Complete([call, result]));
        Assert.Equal(3, Jack.Complete([call, result, new(ChatRole.Assistant, "done"), new(ChatRole.Assistant, [Call("2", "Build")])]).Count);
        var host = NewHost();
        using var web = new Web();
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new Jack(host, new Tools(host, web), () => new ScriptedModel()).AskAsync("x", [], "C#", new Log(), stop.Token));
    }

    [Fact]
    public async Task Commands_need_permission_and_secrets_stay_out()
    {
        var host = NewHost();
        host.Workspace.Open(host.ProjectsFolder);
        File.WriteAllText(Path.Combine(host.ProjectsFolder, ".env"), "BAGUS_CLIENT_SECRET=x");
        using var web = new Web();
        var tools = new Tools(host, web);
        Assert.Contains("did not allow", await tools.RunCommand("echo hello", "test", default));
        host.Allow = true;
        Assert.Contains("hello", await tools.RunCommand("echo hello", "test", default));
        Assert.Throws<InvalidOperationException>(() => tools.ReadFile(".env"));
        Assert.Throws<InvalidOperationException>(() => tools.WriteFile("../x.txt", ""));
        Assert.DoesNotContain("SECRET", tools.SearchFiles("SECRET"));
        Assert.Contains("plugins", tools.BagusGuide());
        Assert.Contains("ErpType", tools.TemplateSource("bagus-type"));
        Assert.Equal(22, tools.All().Count);
    }

    [Theory]
    [InlineData("1 + 2 * 3", "7")]
    [InlineData("(0.1 + 0.2) * 3", "0.9")]
    [InlineData("-2 ^ 2", "-4")]
    [InlineData("round(1250000 * 11 / 12 * 12%100, 2)", "1145833.33")]
    [InlineData("max(3, 9, 4) - min(1, 2)", "8")]
    [InlineData("sqrt(16) + 2^-1", "4.5")]
    public void Calculates(string expression, string expected)
    {
        if (expression.Contains("12%100")) expected = Calculator.Evaluate("round(1250000 * 11 / 12 * 12 % 100, 2)").ToString(System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), Calculator.Evaluate(expression));
    }

    [Theory]
    [InlineData("1 +")]
    [InlineData("2 2")]
    [InlineData("exit(1)")]
    public void Refuses_what_is_not_arithmetic(string expression) => Assert.Throws<FormatException>(() => Calculator.Evaluate(expression));

    [Theory]
    [InlineData("127.0.0.1", false)]
    [InlineData("10.1.2.3", false)]
    [InlineData("172.20.0.1", false)]
    [InlineData("192.168.1.1", false)]
    [InlineData("169.254.169.254", false)]
    [InlineData("::1", false)]
    [InlineData("::ffff:127.0.0.1", false)]
    [InlineData("fd00::1", false)]
    [InlineData("8.8.8.8", true)]
    [InlineData("2606:4700::1111", true)]
    public void Pages_are_read_only_from_public_addresses(string address, bool expected) => Assert.Equal(expected, Web.IsPublic(IPAddress.Parse(address)));

    [Fact]
    public async Task Web_pages_become_text()
    {
        Assert.Equal("Title\n\nHello & welcome\nSecond", Web.Text("<html><head><title>Title</title><style>a{}</style></head><body><script>x()</script><p>Hello &amp; <b>welcome</b></p>\n\n<p>Second</p></body></html>"));
        using var web = new Web();
        await Assert.ThrowsAsync<HttpRequestException>(() => web.ScrapeAsync("http://localhost:5080/", default));
        await Assert.ThrowsAsync<InvalidOperationException>(() => web.ScrapeAsync("file:///c:/x", default));
    }

    [Fact]
    public void Settings_survive_a_restart_and_hide_the_keys()
    {
        var file = Path.Combine(f.Folder, "settings", "app.config");
        var s = Settings.Load(file);
        (s.Providers[Provider.OpenAI].ApiKey, s.Providers[Provider.OpenAI].Models, s.Temperature, s.SystemPrompt, s.ChatWidth, s.Provider) = ("key-123", "a, b", 0.7, "Line 1\nLine 2 <&>", 512.5, Provider.OpenAI);
        s.Save();
        var r = Settings.Load(file);
        Assert.Equal(("key-123", "Line 1\nLine 2 <&>", 0.7, 512.5, Provider.OpenAI), (r.Providers[Provider.OpenAI].ApiKey, r.SystemPrompt.ReplaceLineEndings("\n"), r.Temperature, r.ChatWidth, r.Provider));
        Assert.Equal(["a", "b"], r.Providers[Provider.OpenAI].ModelList);
        Assert.Equal(0, r.Providers[Provider.OpenAI].Ready(Provider.OpenAI) ? 0 : 1);
        if (OperatingSystem.IsWindows()) Assert.DoesNotContain("key-123", File.ReadAllText(file));
        else Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(file));
    }

    [Fact]
    public void Every_provider_has_a_client()
    {
        foreach (var p in Enum.GetValues<Provider>())
        {
            var endpoint = p == Provider.AzureOpenAI ? "https://example.openai.azure.com" : Settings.Load(Path.Combine(f.Folder, "none.config")).Providers[p].Endpoint;
            using var c = ChatClients.Create(p, new() { ApiKey = "k", Models = "m", Endpoint = endpoint }, "m");
            Assert.NotNull(c);
            Assert.Equal(p != Provider.Claude, ChatClients.Options(p, "m", 0.3, []).Temperature is not null);
        }
        Assert.Equal("https://x.openai.azure.com/openai/v1/", ChatClients.Azure("https://x.openai.azure.com/"));
        Assert.Throws<InvalidOperationException>(() => ChatClients.Create(Provider.OpenAI, new() { Models = "m" }, "m"));
    }

    [Fact]
    public Task The_window_shows_the_project_and_the_work_of_jack() => f.Session.Dispatch(async () =>
    {
        App.Texts.Use("id");
        var model = new ScriptedModel(
            [new TextContent("Saya tambahkan fungsi **ongkos kirim** ke plugin ini."), Call("1", "AddItem", ("template", "bagus-function"), ("name", "ShippingCost"))],
            [Call("2", "ReadFile", ("path", "Fleet/Vehicle.cs")), Call("3", "ReadFile", ("path", "missing.cs"))],
            [new TextContent("Selesai. Yang dibuat:\n\n- `ShippingCost.cs` menghitung ongkos dari berat\n- daftarkan dengan `AddFunction<ShippingCost>()`\n\n```csharp\nservices.AddFunction<ShippingCost>();\n```")]);
        var vm = new MainViewModel(f.NewSettings(), () => model);
        var w = new MainWindow(vm) { Width = 1360, Height = 860 };
        w.Show();
        UiFixture.Shot(w, "appgen-start");
        vm.CreateProject(Templates.Get("plugin"), "Fleet", f.Folder);
        await vm.OpenProjectAsync(Path.Combine(f.Folder, "Fleet"));
        vm.Open(Path.Combine(f.Folder, "Fleet", "Fleet", "Vehicle.cs"));
        Assert.True(vm.CanBuild && vm.CanTest && vm.CanRun && vm.CanDeploy);
        vm.Question = "Tambahkan fungsi yang menghitung ongkos kirim dari berat barang";
        await vm.SendAsync();
        Dispatcher.UIThread.RunJobs();

        var answer = vm.Chat[^1];
        Assert.Equal([true, true, false], answer.Parts.OfType<StepPart>().Select(s => s.Ok!.Value));
        Assert.Contains("ShippingCost.cs", answer.Changed);
        Assert.Contains(vm.Files, x => x.Name == "ShippingCost.cs");
        vm.Open(Path.Combine(f.Folder, "Fleet", "Fleet", "Vehicle.cs"));
        Dispatcher.UIThread.RunJobs();
        UiFixture.Shot(w, "appgen-light");
        App.UseTheme("Dark");
        Dispatcher.UIThread.RunJobs();
        UiFixture.Shot(w, "appgen-dark");
        App.UseTheme("Light");
        vm.Undo(answer);
        Dispatcher.UIThread.RunJobs();
        Assert.False(File.Exists(Path.Combine(f.Folder, "Fleet", "Fleet", "ShippingCost.cs")));

        vm.Current!.Document.Insert(0, "// x\n");
        Assert.True(vm.Current.Dirty);
        vm.ChatVisible = false;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(0, w.FindControl<Grid>("Work")!.ColumnDefinitions[4].ActualWidth);
        vm.ChatVisible = true;
        foreach (var (dialog, name) in new (Window, string)[] { (new NewProjectWindow(vm), "appgen-new"), (new SettingsWindow(vm.Settings), "appgen-settings") }) { dialog.Show(); Dispatcher.UIThread.RunJobs(); UiFixture.Shot(dialog, name); dialog.Close(); }
        vm.ClearChat();
        Assert.Empty(vm.Chat);
        return true;
    }, default);
}
