using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using BagusErp.Abstractions;
using BagusErp.Kernel;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Documents;
using BagusErp.Kernel.Extending;
using BagusErp.Kernel.Messaging;
using BagusErp.Kernel.Metadata;
using BagusErp.Kernel.Platform;
using BagusErp.Kernel.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace BagusErp.Tests;

/// <summary>A web service on this computer that answers as told and remembers what it was asked.</summary>
public sealed class WebService : IDisposable
{
    private readonly HttpListener _http = new();
    public List<(string Method, string Path, string Body, string? Key, string? Authorization)> Calls { get; } = [];
    public Func<string, (int Status, string Body)> Answer { get; set; } = _ => (200, "{}");
    public string Url { get; }

    public WebService()
    {
        var probe = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        probe.Start(); var port = ((IPEndPoint)probe.LocalEndpoint).Port; probe.Stop();
        Url = $"http://localhost:{port}/";
        _http.Prefixes.Add(Url);
        _http.Start();
        _ = Task.Run(async () =>
        {
            while (_http.IsListening)
            {
                HttpListenerContext c;
                try { c = await _http.GetContextAsync(); } catch { return; }
                var body = await new StreamReader(c.Request.InputStream).ReadToEndAsync();
                lock (Calls) Calls.Add((c.Request.HttpMethod, c.Request.RawUrl!, body, c.Request.Headers["Idempotency-Key"], c.Request.Headers["Authorization"]));
                var (status, text) = Answer(c.Request.RawUrl!);
                c.Response.StatusCode = status;
                await c.Response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes(text));
                c.Response.Close();
            }
        });
    }

    public void Dispose() => _http.Close();
}

public sealed class WorkflowFixture : ErpFixture
{
    protected override Dictionary<string, string?> Settings => new() { ["Workflows:AllowPrivateNetwork"] = "true" };
    protected override void Configure(IServiceCollection services) => services.AddFunction<DiscountFunction>().AddFunction<PartnerFunction>();
}

public class WorkflowTests(WorkflowFixture erp) : IClassFixture<WorkflowFixture>
{
    private async Task DispatchAsync() { while (await erp.Services.GetRequiredService<OutboxDispatcher>().DispatchAsync() > 0) { } }
    /// <summary>Moves the clock of the workflows forward.</summary>
    private async Task LaterAsync(TimeSpan by) { await WorkflowClock.TickAsync(erp.Services.GetRequiredService<ErpScopeFactory>(), DateTime.UtcNow + by, default); await DispatchAsync(); }
    private Task<T> Db<T>(Func<ErpDbContext, Task<T>> work) => erp.As(erp.Admin, sp => work(sp.GetRequiredService<ErpDbContext>()));
    private Task<RunInfo> RunAsync(Guid run) => erp.Run<WorkflowService, RunInfo>(s => s.RunAsync(run));
    private Task<List<RunInfo>> RunsAsync(Guid flow) => erp.Run<WorkflowService, List<RunInfo>>(s => s.RunsAsync(flow));
    private Task<WorkflowResult> StartAsync(Guid flow, object? input = null, Guid? record = null) => erp.Run<WorkflowService, WorkflowResult>(s => s.StartAsync(flow, record, input is null ? null : ErpFixture.Json(input)));
    private static string[] Steps(RunInfo r) => [.. r.Log.AsArray().Select(l => l!["node"]!.ToString())];
    private static string Output(RunInfo r, string node, string field) => r.Log.AsArray().Last(l => l!["node"]!.ToString() == node)!["output"]![field]!.ToString();
    private Task<List<TaskInfo>> TasksAsync(ErpContext who) => erp.As(who, sp => sp.GetRequiredService<WorkflowTaskService>().MineAsync());
    private async Task AnswerAsync(ErpContext who, Guid task, string choice, object? values = null, string? comment = null)
    {
        await erp.As(who, async sp => { await sp.GetRequiredService<WorkflowTaskService>().AnswerAsync(task, choice, values is null ? null : ErpFixture.Json(values), comment); return 0; });
        await DispatchAsync();
    }

    /// <summary>Links are written as "a>b" or "a:port>b".</summary>
    private Task<Guid> FlowAsync(object fields, object[] nodes, string links, object? form = null)
    {
        var o = ErpFixture.Json(fields);
        var code = "W" + Guid.NewGuid().ToString("N")[..8];
        var design = new { nodes, links = links.Split(' ').Select(l => l.Split('>')).Select(p => new { from = p[0].Split(':')[0], port = p[0].Contains(':') ? p[0].Split(':')[1] : "next", to = p[1] }), form };
        o["code"] ??= code;
        (o["name"], o["trigger"], o["steps"]) = (code, o["trigger"]?.DeepClone() ?? "Manual", JsonSerializer.Serialize(design, RecordBinder.Json));
        return erp.MasterAsync("workflows", o);
    }

    private async Task<ErpContext> PersonAsync(string name, params string[] permissions)
    {
        var user = await Db(async db =>
        {
            var role = new Role { Name = "R " + name, Permissions = [.. permissions] };
            var u = new User { UserName = name, DisplayName = name.ToUpperInvariant(), DefaultCompanyId = erp.Admin.CompanyId, RoleIds = [role.Id], Active = true };
            db.AddRange(role, u);
            await db.SaveChangesAsync();
            return (u.Id, role.Id);
        });
        return new ErpContext { TenantId = erp.Admin.TenantId, CompanyId = erp.Admin.CompanyId, UserId = user.Item1, UserName = name, DisplayName = name.ToUpperInvariant(), Permissions = [.. permissions], RoleIds = [user.Item2] };
    }

    [Theory]
    [InlineData(50, "gold", "a,b,d")]
    [InlineData(50, "other", "a,b,e")]
    [InlineData(5, "gold", "a,c")]
    public async Task Branches_follow_conditions_and_cases(int amount, string grade, string path)
    {
        var flow = await FlowAsync(new { }, [
            new { id = "a", kind = "If", input = new { condition = "amount > 10" } },
            new { id = "b", kind = "Switch", input = new { value = "{grade}", cases = "Gold, Silver" } },
            new { id = "c", kind = "Set", input = new { x = "low" } }, new { id = "d", kind = "Set", input = new { x = "=amount * 2" } }, new { id = "e", kind = "Set", input = new { x = "none" } }],
            "start>a a:yes>b a:no>c b:Gold>d b:other>e");
        var r = await StartAsync(flow, new { amount, grade });
        Assert.Equal(WorkflowRunStatus.Done, r.Status);
        Assert.Equal(path, string.Join(",", r.Log.Select(l => l.Node)));
        if (path.EndsWith('d')) Assert.Equal("100", r.Log[^1].Output!["x"]!.ToString());
    }

    [Fact]
    public async Task Parallel_branches_meet_once_and_untaken_ones_do_not_hold_them_up()
    {
        var flow = await FlowAsync(new { }, [
            new { id = "p", kind = "Parallel" }, new { id = "a", kind = "Set", input = new { left = 1 } }, new { id = "w", kind = "Wait", input = new { @for = "2 days" } },
            new { id = "i", kind = "If", input = new { condition = "false" } }, new { id = "x", kind = "Set", input = new { never = 1 } },
            new { id = "j", kind = "Join" }, new { id = "end", kind = "Set", input = new { sum = "=left + 1" } }],
            "start>p p>a p>w p>i a>j w>j i:yes>x x>j j>end");
        var r = await StartAsync(flow);
        Assert.Equal(WorkflowRunStatus.Waiting, r.Status);
        Assert.Contains("w", (await RunAsync(r.RunId!.Value)).Waiting!);
        await LaterAsync(TimeSpan.FromDays(1));
        Assert.Equal(WorkflowRunStatus.Waiting, (await RunAsync(r.RunId.Value)).Status);
        await LaterAsync(TimeSpan.FromDays(3));
        var done = await RunAsync(r.RunId.Value);
        Assert.Equal(WorkflowRunStatus.Done, done.Status);
        Assert.Single(Steps(done), "end");
        Assert.Equal("2", Output(done, "end", "sum"));
    }

    [Fact]
    public async Task Loops_go_through_found_records_and_can_be_nested()
    {
        for (var i = 1; i <= 3; i++) await erp.MasterAsync("partners", new { code = "LP" + i, name = "Ulang " + i, city = "Bogor" });
        var flow = await FlowAsync(new { }, [
            new { id = "f", kind = "Find", name = "found", target = "partners", input = new { filter = "city=Bogor", sort = "code" } },
            new { id = "zero", kind = "Set", input = new { total = 0 } },
            new { id = "each", kind = "ForEach", name = "p", target = "found_items" },
            new { id = "in", kind = "ForEach", name = "q", target = "found_items" },
            new { id = "add", kind = "Set", input = new { total = "=total + p_number * q_number" } },
            new { id = "upd", kind = "Update", target = "partners", input = new { id = "{p_id}", phone = "{total}" } },
            new { id = "end", kind = "Set", input = new { result = "{found_count}:{total}" } }],
            "start>f f>zero zero>each each:each>in in:each>add in:done>upd each:done>end");
        var r = await StartAsync(flow);
        Assert.Equal("3:36", r.Log[^1].Output!["result"]!.ToString());
        Assert.Equal(["6", "18", "36"], await Db(db => db.Set<Partner>().Where(p => p.City == "Bogor").OrderBy(p => p.Code).Select(p => p.Phone!).ToArrayAsync()));
    }

    [Fact]
    public async Task A_task_collects_answers_and_decides_the_way()
    {
        var (ani, budi) = (await PersonAsync("ani"), await PersonAsync("budi"));
        var flow = await FlowAsync(new { }, [
            new { id = "t", kind = "Task", name = "ok", target = "ani, budi", input = new { title = "Setujui {nama}?", choices = new[] { "Setuju", "Tolak" }, mode = "all", form = new[] { new { name = "batas", label = "Batas", type = "Number", required = true } } } },
            new { id = "y", kind = "Set", input = new { hasil = "{ok_batas} oleh {ok_by}: {ok_comment}" } }, new { id = "n", kind = "Set", input = new { hasil = "ditolak {ok_by}" } }],
            "start>t t:Setuju>y t:Tolak>n", new[] { new { name = "nama", label = "Nama", required = true } });
        await Assert.ThrowsAsync<ValidationException>(() => StartAsync(flow)); // the start form needs a name
        var first = (await StartAsync(flow, new { nama = "Kredit" })).RunId!.Value;
        var task = Assert.Single(await TasksAsync(ani));
        Assert.Equal(("Setujui Kredit?", 2), (task.Title, task.People.Length));
        await Assert.ThrowsAsync<ValidationException>(() => AnswerAsync(ani, task.Id, "Mungkin"));
        await Assert.ThrowsAsync<ValidationException>(() => AnswerAsync(ani, task.Id, "Setuju")); // the question is required
        await Assert.ThrowsAsync<NotFoundException>(() => AnswerAsync(erp.User("orang lain", 0, [], "platform.workflows.read"), task.Id, "Setuju"));
        await AnswerAsync(ani, task.Id, "Setuju", new { batas = 5 });
        Assert.Equal(WorkflowRunStatus.Waiting, (await RunAsync(first)).Status);
        await Assert.ThrowsAsync<BusinessRuleException>(() => AnswerAsync(ani, task.Id, "Tolak"));
        await AnswerAsync(budi, task.Id, "Setuju", new { batas = 7 }, "Baik");
        Assert.Equal("7 oleh budi: Baik", Output(await RunAsync(first), "y", "hasil"));
        Assert.Empty(await TasksAsync(ani));

        // One refusal decides at once, without the required answer.
        var second = (await StartAsync(flow, new { nama = "Dua" })).RunId!.Value;
        await AnswerAsync(budi, (await TasksAsync(budi))[0].Id, "Tolak");
        Assert.Equal("ditolak budi", Output(await RunAsync(second), "n", "hasil"));
        Assert.Empty(await TasksAsync(ani));
    }

    [Fact]
    public async Task A_late_task_reminds_escalates_expires_and_can_be_handed_over()
    {
        var (citra, dedi, eka) = (await PersonAsync("citra"), await PersonAsync("dedi"), await PersonAsync("eka"));
        var flow = await FlowAsync(new { }, [new { id = "t", kind = "Task", target = "citra", input = new { title = "Segera", within = "3 hari", remind = "1 days", escalateTo = "dedi" } }, new { id = "e", kind = "Set", input = new { done = 1 } }], "start>t t:Done>e");
        var run = (await StartAsync(flow)).RunId!.Value;
        Task<int> Told(ErpContext who) => Db(db => db.Set<Notification>().CountAsync(n => n.UserId == who.UserId && n.Title == "Segera"));
        Assert.Equal(1, await Told(citra));
        await LaterAsync(TimeSpan.FromDays(1.5));
        Assert.Equal((2, 0), (await Told(citra), await Told(dedi)));
        await LaterAsync(TimeSpan.FromDays(3.5));
        Assert.Equal((3, 1), (await Told(citra), await Told(dedi)));
        await erp.As(dedi, async sp => { await sp.GetRequiredService<WorkflowTaskService>().DelegateAsync((await TasksAsync(dedi))[0].Id, "eka"); return 0; });
        Assert.Empty(await TasksAsync(dedi));
        var task = Assert.Single(await TasksAsync(eka));
        Assert.Equal("DEDI", task.People.Single(p => p.Name == "EKA").From);
        await AnswerAsync(eka, task.Id, "Done");
        Assert.Equal(WorkflowRunStatus.Done, (await RunAsync(run)).Status);

        var expiring = await FlowAsync(new { }, [new { id = "t", kind = "Task", target = "citra", input = new { title = "Sebentar", within = "1 jam" } }, new { id = "late", kind = "Set", input = new { late = 1 } }], "start>t t:expired>late");
        run = (await StartAsync(expiring)).RunId!.Value;
        await LaterAsync(TimeSpan.FromHours(2));
        Assert.Equal(["t", "t", "late"], Steps(await RunAsync(run)));
        Assert.Empty(await TasksAsync(citra));
    }

    [Fact]
    public async Task A_task_for_the_manager_goes_to_the_manager_of_the_starter_and_circles_are_refused()
    {
        var (fani, gita) = (await PersonAsync("hana", "platform.workflows.run"), await PersonAsync("indra"));
        await Db(async db => { (await db.Set<User>().SingleAsync(u => u.Id == fani.UserId)).ManagerId = gita.UserId; return await db.SaveChangesAsync(); });
        var flow = await FlowAsync(new { }, [new { id = "t", kind = "Task", target = "manager", input = new { title = "Cuti fani" } }, new { id = "n", kind = "Notify", target = "manager", input = new { title = "Info atasan" } }], "start>t t:Done>n");
        var run = (await erp.As(fani, sp => sp.GetRequiredService<WorkflowService>().StartAsync(flow, null, null))).RunId!.Value;
        Assert.Empty(await TasksAsync(fani));
        await AnswerAsync(gita, Assert.Single(await TasksAsync(gita)).Id, "Done");
        Assert.Equal(WorkflowRunStatus.Done, (await RunAsync(run)).Status);
        Assert.Equal(1, await Db(db => db.Set<Notification>().CountAsync(n => n.UserId == gita.UserId && n.Title == "Info atasan")));

        var gitaUser = await Db(db => db.Set<User>().AsNoTracking().SingleAsync(u => u.Id == gita.UserId));
        gitaUser.ManagerId = fani.UserId;
        await Assert.ThrowsAsync<ValidationException>(() => erp.Run<UserService, int>(async s => { await s.SaveUserAsync(gitaUser, null); return 0; }));
    }

    [Fact]
    public async Task Many_waiting_runs_continue_together_when_their_time_comes()
    {
        const int count = 300;
        var flow = await FlowAsync(new { }, [new { id = "w", kind = "Wait", input = new { @for = "1 hours" } }, new { id = "s", kind = "Set", input = new { done = "=1" } }], "start>w w:next>s");
        for (var i = 0; i < count; i++) await StartAsync(flow);
        Assert.Equal(count, (await Db(db => db.Set<WorkflowWait>().CountAsync(w => w.DueAt != null && db.Set<WorkflowRun>().Any(r => r.Id == w.RunId && r.WorkflowId == flow)))));
        var clock = System.Diagnostics.Stopwatch.StartNew();
        await LaterAsync(TimeSpan.FromHours(2));
        clock.Stop();
        var runs = await erp.Run<WorkflowService, List<RunInfo>>(s => s.RunsAsync(flow, 200));
        Assert.All(runs, r => Assert.Equal(WorkflowRunStatus.Done, r.Status));
        Assert.Equal(0, await Db(db => db.Set<WorkflowRun>().CountAsync(r => r.WorkflowId == flow && r.Status != WorkflowRunStatus.Done)));
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(60), $"{count} runs took {clock.Elapsed}");
        TestContext.Current.SendDiagnosticMessage($"{count} waiting runs continued in {clock.Elapsed.TotalSeconds:N1} s");
    }

    [Fact]
    public async Task Waiting_for_an_event_takes_the_matching_one()
    {
        var flow = await FlowAsync(new { }, [new { id = "w", kind = "Wait", name = "got", input = new { @event = "custom.paid", match = "no={no}", @for = "5 days" } }, new { id = "y", kind = "Set", input = new { by = "{got_by}" } }, new { id = "n", kind = "Set", input = new { late = 1 } }], "start>w w>y w:expired>n");
        var (a, b) = ((await StartAsync(flow, new { no = "A1" })).RunId!.Value, (await StartAsync(flow, new { no = "B1" })).RunId!.Value);
        await Db(async db => { db.Publish("custom.paid", new { no = "A1", by = "bank" }); return await db.SaveChangesAsync(); });
        await DispatchAsync();
        Assert.Equal("bank", Output(await RunAsync(a), "y", "by"));
        Assert.Equal(WorkflowRunStatus.Waiting, (await RunAsync(b)).Status);
        await LaterAsync(TimeSpan.FromDays(6));
        Assert.Equal(["w", "n"], Steps(await RunAsync(b)));
    }

    [Fact]
    public async Task Web_calls_are_repeated_then_take_the_error_way_and_never_twice_after_success()
    {
        using var web = new WebService();
        await erp.MasterAsync("connections", new { code = "SHOP", name = "Shop", baseUrl = web.Url + "api", auth = "Bearer", secret = "rahasia-123" });
        Assert.StartsWith("enc:", await Db(db => db.Set<Connection>().Where(c => c.Code == "SHOP").Select(c => c.Secret!).SingleAsync()));
        var flow = await FlowAsync(new { }, [
            new { id = "h", kind = "Http", name = "r", target = "SHOP", retry = 1, input = new { method = "POST", path = "orders/{no}", body = new { total = "=qty * 2" } } },
            new { id = "c", kind = "Create", target = "partners", input = new { code = "{r_code}", name = "Dari toko" } }, new { id = "e", kind = "Set", input = new { why = "{error}" } }], "start>h h>c h:error>e");

        web.Answer = _ => (200, """{"code":"WEB1"}""");
        Assert.Equal(WorkflowRunStatus.Done, (await StartAsync(flow, new { no = "7?all=1", qty = 2 })).Status);
        var call = Assert.Single(web.Calls);
        Assert.Equal(("POST", "/api/orders/7%3Fall%3D1", """{"total":4}""", "Bearer rahasia-123"), (call.Method, call.Path, call.Body, call.Authorization));
        Assert.True(await Db(db => db.Set<Partner>().AnyAsync(p => p.Code == "WEB1")));

        // The step after the call fails (the code exists): continuing later does not call again.
        web.Calls.Clear();
        var failed = await StartAsync(flow, new { no = "8", qty = 2 });
        Assert.Equal(WorkflowRunStatus.Failed, failed.Status);
        Assert.Equal("c", failed.Log[^1].Node);
        await Db(db => db.Set<Partner>().Where(p => p.Code == "WEB1").ExecuteUpdateAsync(u => u.SetProperty(p => p.Code, "WEB1-old")));
        await erp.Run<WorkflowService>(s => s.RetryAsync(failed.RunId!.Value));
        await DispatchAsync();
        Assert.Equal(WorkflowRunStatus.Done, (await RunAsync(failed.RunId!.Value)).Status);
        Assert.Single(web.Calls);

        web.Calls.Clear();
        web.Answer = _ => (503, "sibuk");
        var run = (await StartAsync(flow, new { no = "9", qty = 1 })).RunId!.Value;
        Assert.Equal(WorkflowRunStatus.Waiting, (await RunAsync(run)).Status);
        await LaterAsync(TimeSpan.FromMinutes(5));
        Assert.Contains("503", Output(await RunAsync(run), "e", "why"));
        Assert.Equal(2, web.Calls.Count);
        Assert.Equal(web.Calls[0].Key?.Split('-')[0], web.Calls[1].Key?.Split('-')[0]);
    }

    [Fact]
    public async Task Connections_stay_at_their_address_and_away_from_the_inner_network()
    {
        using var web = new WebService();
        var id = await erp.MasterAsync("connections", new { code = "BASE", name = "Base", baseUrl = web.Url + "api/v1", auth = "Bearer", secret = "x" });
        Task<JsonObject> Send(ConnectionClient c, string path, ErpContext? who = null) => c.SendAsync(who ?? erp.Admin, "BASE", "GET", path, null, null, "k", default);
        var open = erp.Services.GetRequiredService<ConnectionClient>();
        await Send(open, "items");
        foreach (var path in new[] { "../secret", "http://example.com/", "..%2f..%2fadmin", "a/%2e%2e/%2e%2e/%2e%2e/x", "\\\\example.com\\x" }) await Assert.ThrowsAsync<ValidationException>(() => Send(open, path));
        await Assert.ThrowsAsync<ForbiddenException>(() => Send(open, "items", erp.User("z", 0, [], "platform.workflows.*")));
        var strict = new ConnectionClient(erp.Services.GetRequiredService<ErpScopeFactory>(), erp.Services.GetRequiredService<SecretProtector>(), erp.Services.GetRequiredService<Microsoft.Extensions.Caching.Memory.IMemoryCache>(), new ConfigurationBuilder().Build());
        await Assert.ThrowsAsync<BusinessRuleException>(() => Send(strict, "items")); // not https
        Assert.Single(web.Calls);
        foreach (var a in new[] { "127.0.0.1", "10.1.1.1", "172.20.0.1", "192.168.1.1", "169.254.169.254", "100.64.0.1", "::1", "fe80::1", "fd00::1", "::ffff:10.0.0.1", "0.0.0.0" }) Assert.False(ConnectionClient.IsPublic(IPAddress.Parse(a)), a);
        Assert.True(ConnectionClient.IsPublic(IPAddress.Parse("8.8.8.8")));

        // The address cannot be changed to another server while the stored secret stays.
        var c = await erp.GetAsync("connections", id);
        c["baseUrl"] = "https://example.com/";
        await Assert.ThrowsAsync<ValidationException>(() => erp.Run<EntityService, JsonObject>(s => s.SaveAsync("connections", id, c)));
        c["secret"] = "baru";
        await erp.Run<EntityService, JsonObject>(s => s.SaveAsync("connections", id, c));
        Assert.False((await erp.As(erp.User("pembaca", 0, [], "platform.connections.read"), sp => sp.GetRequiredService<EntityService>().GetAsync("connections", id))).ContainsKey("secret"));
    }

    [Fact]
    public async Task The_error_way_undoes_only_the_failed_step()
    {
        var flow = await FlowAsync(new { }, [
            new { id = "a", kind = "Create", target = "partners", input = new { code = "ERR1", name = "Tetap" } },
            new { id = "b", kind = "Function", target = "test-partner", input = new { code = "ERR2", fail = true } },
            new { id = "c", kind = "Set", input = new { why = "{error}" } }], "start>a a>b b:error>c");
        Assert.Equal("Not today.", (await StartAsync(flow)).Log[^1].Output!["why"]!.ToString());
        Assert.Equal(["ERR1"], await Db(db => db.Set<Partner>().Where(p => p.Code.StartsWith("ERR")).Select(p => p.Code).ToArrayAsync()));
    }

    [Fact]
    public async Task A_workflow_calls_another_and_uses_its_result()
    {
        var code = "SUB" + Guid.NewGuid().ToString("N")[..5];
        await FlowAsync(new { code }, [new { id = "w", kind = "Wait", input = new { @for = "1 hours" } }, new { id = "s", kind = "Stop", input = new { twice = "=n * 2" } }], "start>w w>s", new[] { new { name = "n", label = "N", type = "Number" } });
        var flow = await FlowAsync(new { }, [new { id = "c", kind = "Workflow", name = "sub", target = code, input = new { n = 21 } }, new { id = "e", kind = "Set", input = new { x = "{sub_twice}" } }], "start>c c>e");
        var run = (await StartAsync(flow)).RunId!.Value;
        await DispatchAsync();
        Assert.Equal(WorkflowRunStatus.Waiting, (await RunAsync(run)).Status);
        await LaterAsync(TimeSpan.FromHours(2));
        Assert.Equal("42", Output(await RunAsync(run), "e", "x"));

        // Cancelling the caller ends the one it waits for.
        run = (await StartAsync(flow)).RunId!.Value;
        await DispatchAsync();
        await erp.Run<WorkflowService>(s => s.CancelAsync(run));
        Assert.Equal(0, await Db(db => db.Set<WorkflowRun>().CountAsync(r => r.ParentId == run && r.FinishedAt == null)));
        Assert.Equal(0, await Db(db => db.Set<WorkflowWait>().CountAsync(w => db.Set<WorkflowRun>().Any(r => r.Id == w.RunId && r.ParentId == run))));
        await Assert.ThrowsAsync<BusinessRuleException>(() => erp.Run<WorkflowService>(s => s.CancelAsync(run)));
    }

    [Fact]
    public async Task An_answer_that_arrives_after_another_branch_failed_is_kept()
    {
        var fani = await PersonAsync("fani");
        var flow = await FlowAsync(new { }, [
            new { id = "p", kind = "Parallel" }, new { id = "t", kind = "Task", name = "q", target = "fani", input = new { title = "Jawab" } }, new { id = "w", kind = "Wait", input = new { @for = "1 hours" } },
            new { id = "bad", kind = "Function", target = "test-partner", input = new { code = "DUP1", fail = false } }, new { id = "j", kind = "Join" }, new { id = "e", kind = "Set", input = new { by = "{q_by}" } }],
            "start>p p>t p>w w>bad bad>j t:Done>j j>e");
        await erp.MasterAsync("partners", new { code = "DUP1", name = "Sudah ada" });
        var run = (await StartAsync(flow)).RunId!.Value;
        await LaterAsync(TimeSpan.FromHours(2));
        var failed = await RunAsync(run);
        Assert.Equal((WorkflowRunStatus.Failed, "bad"), (failed.Status, Steps(failed)[^1]));
        await AnswerAsync(fani, (await TasksAsync(fani))[0].Id, "Done");
        await Db(db => db.Set<Partner>().Where(p => p.Code == "DUP1").ExecuteUpdateAsync(u => u.SetProperty(p => p.Code, "DUP1-old")));
        await erp.Run<WorkflowService>(s => s.RetryAsync(run));
        await DispatchAsync();
        Assert.Equal("fani", Output(await RunAsync(run), "e", "by"));
    }

    [Fact]
    public async Task A_run_keeps_the_version_it_started_with_and_drafts_do_not_run()
    {
        var flow = await FlowAsync(new { }, [new { id = "w", kind = "Wait", input = new { @for = "1 hours" } }, new { id = "a", kind = "Set", input = new { v = "old" } }], "start>w w>a");
        var run = (await StartAsync(flow)).RunId!.Value;
        var w = await erp.GetAsync("workflows", flow);
        (w["steps"], w["draft"]) = ("""[{"kind":"Set","input":{"v":"new"}}]""", """{"nodes":[{"id":"x","kind":"If"}],"links":[]}""");
        w = await erp.Run<EntityService, JsonObject>(s => s.SaveAsync("workflows", flow, w));
        Assert.Equal(2, (int)w["revision"]!);
        await LaterAsync(TimeSpan.FromHours(2));
        Assert.Equal("old", Output(await RunAsync(run), "a", "v"));
        Assert.Equal("new", (await StartAsync(flow)).Log[^1].Output!["v"]!.ToString());

        var draft = await erp.MasterAsync("workflows", new { name = "Rancangan", trigger = "Manual", steps = "[]", draft = """{"nodes":[{"id":"x","kind":"If"}],"links":[]}""" });
        Assert.False((bool)(await erp.GetAsync("workflows", draft))["active"]!);
        await Assert.ThrowsAsync<BusinessRuleException>(() => StartAsync(draft));
        await Assert.ThrowsAsync<ValidationException>(() => erp.MasterAsync("workflows", new { name = "Salah", trigger = "Manual", steps = """{"nodes":[{"id":"x","kind":"If"}],"links":[]}""" }));
    }

    [Fact]
    public async Task Trying_shows_every_step_and_changes_nothing()
    {
        await PersonAsync("gita");
        using var web = new WebService();
        await erp.MasterAsync("connections", new { code = "TRY", name = "Try", baseUrl = web.Url });
        var flow = await FlowAsync(new { }, [
            new { id = "c", kind = "Create", name = "p", target = "partners", input = new { code = "TRY1", name = "Coba" } },
            new { id = "t", kind = "Task", name = "q", target = "gita", input = new { title = "?", choices = "Ya, Tidak" } },
            new { id = "h", kind = "Http", name = "r", target = "TRY", input = new { path = "x" }, sample = new { price = 9 } },
            new { id = "w", kind = "Wait", input = new { until = "=adddays(today(), 3)" } }, new { id = "e", kind = "Set", input = new { all = "{p_code} {r_price}" } }, new { id = "n", kind = "Stop" }], "start>c c>t t:Ya>h t:Tidak>n h>w w>e");
        Task<WorkflowResult> Try(object? answers = null) => erp.Run<WorkflowService, WorkflowResult>(s => s.TryAsync(flow, null, null, null, answers is null ? null : ErpFixture.Json(answers)));
        var r = await Try();
        Assert.Equal("c,t,h,w,e", string.Join(",", r.Log.Select(l => l.Node)));
        Assert.Equal("TRY1 9", r.Log[^1].Output!["all"]!.ToString());
        Assert.Equal("n", (await Try(new { t = "Tidak" })).Log[^1].Node);
        Assert.Empty(web.Calls);
        Assert.False(await Db(db => db.Set<Partner>().AnyAsync(p => p.Code == "TRY1")));
        Assert.Empty(await RunsAsync(flow));
        // A design that is not saved yet, with a step that fails
        var broken = await erp.Run<WorkflowService, WorkflowResult>(s => s.TryAsync(flow, null, null, WorkflowDesign.Parse("""[{"kind":"Set","input":{"a":1}},{"kind":"Function","target":"test-discount","input":{"percent":90,"amount":1}}]""")));
        Assert.Equal((WorkflowRunStatus.Failed, true), (broken.Status, broken.Log[^1].Failed));
    }

    [Fact]
    public void The_checker_names_the_step_with_the_mistake()
    {
        string[] Check(string json) => [.. erp.As(erp.Admin, sp => Task.FromResult(sp.GetRequiredService<WorkflowChecker>().Check(WorkflowDesign.Parse(json)))).Result.Select(i => i.Node + ":" + i.Message)];
        Assert.Contains(Check("""{"nodes":[{"id":"a","kind":"Set","input":{"x":1}},{"id":"b","kind":"Set","input":{"x":1}}],"links":[{"from":"start","to":"a"}]}"""), m => m.StartsWith("b:This step is not connected"));
        Assert.Contains(Check("""{"nodes":[{"id":"a","kind":"ForEach","target":"lines"},{"id":"b","kind":"Set","input":{"x":1}}],"links":[{"from":"start","to":"a"},{"from":"a","to":"b","port":"each"},{"from":"b","to":"a"}]}"""), m => m.StartsWith("a:Do not lead"));
        Assert.Contains(Check("""{"nodes":[{"id":"a","kind":"Set","input":{"x":1}}],"links":[{"from":"start","to":"a"},{"from":"a","to":"a","port":"yes"}]}"""), m => m.Contains("no way out"));
        Assert.Contains(Check("""[{"kind":"Wait","input":{"for":"sebentar"}}]"""), m => m.StartsWith("s1:"));
        Assert.Empty(Check("""[{"kind":"Wait","input":{"for":"3 hari"}}]"""));
        // Ways back are fine as long as they end; a run that never ends is stopped.
        Assert.Empty(Check("""{"nodes":[{"id":"a","kind":"Set","input":{"x":1}}],"links":[{"from":"start","to":"a"},{"from":"a","to":"a"}]}"""));
    }

    [Fact]
    public async Task An_endless_circle_is_stopped()
    {
        var flow = await FlowAsync(new { }, [new { id = "a", kind = "Set", input = new { x = 1 } }], "start>a a>a");
        await Assert.ThrowsAsync<BusinessRuleException>(() => StartAsync(flow));
    }

    [Fact]
    public async Task Ready_made_workflows_are_valid()
    {
        foreach (var t in WorkflowTemplates.All)
        {
            var o = t.Fields.DeepClone().AsObject();
            (o["name"], o["code"], o["draft"], o["steps"]) = (t.Title, "T-" + t.Key, o["steps"]!.ToJsonString(), "[]");
            await erp.MasterAsync("workflows", o); // as a draft: people, connections and reports differ per company
            var issues = await erp.Run<WorkflowService, List<WorkflowIssue>>(s => Task.FromResult(s.Check(WorkflowDesign.Parse(t.Fields["steps"]!.ToJsonString()))));
            Assert.True(issues.Count == 0, $"{t.Key}: {string.Join("; ", issues)}");
        }
    }
}
