using System.ComponentModel.DataAnnotations;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using BagusErp.Abstractions;
using BagusErp.Kernel;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Documents;
using BagusErp.Kernel.Email;
using BagusErp.Kernel.Extending;
using BagusErp.Kernel.Messaging;
using BagusErp.Kernel.Metadata;
using BagusErp.Kernel.Platform;
using BagusErp.Kernel.Plugins;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using ValidationException = BagusErp.Abstractions.ValidationException;

namespace BagusErp.Tests;

public sealed record Discount([property: Range(1, 50)] decimal Percent, decimal Amount);
public sealed record Discounted(decimal Net);

public sealed class DiscountFunction : ErpFunction<Discount, Discounted>
{
    public override string Key => "test-discount";
    public override string Title => "Discount";
    public override string Permission => "test.discount.use";
    public override bool ReadOnly => true;
    protected override Task<Discounted> RunAsync(Discount d, CancellationToken ct) => Task.FromResult(new Discounted(d.Amount * (100 - d.Percent) / 100));
}

public sealed record NewPartner(string Code, bool Fail);

public sealed class PartnerFunction(EntityService entities) : ErpFunction<NewPartner, Nothing>
{
    public override string Key => "test-partner";
    public override string Title => "Partner";
    public override string Permission => "test.partner.use";
    protected override async Task<Nothing> RunAsync(NewPartner p, CancellationToken ct)
    {
        await entities.SaveAsync("partners", null, new JsonObject { ["code"] = p.Code, ["name"] = p.Code }, null, ct);
        return p.Fail ? throw new BusinessRuleException("Not today.") : new();
    }
}

public sealed class ExtendingFixture : ErpFixture
{
    public string Plugins { get; } = Path.Combine(Path.GetTempPath(), "bagus_store_" + Guid.NewGuid().ToString("N")[..8]);
    protected override Dictionary<string, string?> Settings => new() { ["Plugins:Path"] = Plugins, ["Plugins:AllowUpload"] = "true" };
    protected override void Configure(IServiceCollection services) => services.AddFunction<DiscountFunction>().AddFunction<PartnerFunction>();
}

public class ExtendingTests(ExtendingFixture erp) : IClassFixture<ExtendingFixture>
{
    private async Task DispatchAsync() { while (await erp.Services.GetRequiredService<OutboxDispatcher>().DispatchAsync() > 0) { } }
    private Task<T> Db<T>(Func<ErpDbContext, Task<T>> work) => erp.As(erp.Admin, sp => work(sp.GetRequiredService<ErpDbContext>()));
    private Task<List<RunInfo>> RunsAsync(Guid id) => erp.Run<WorkflowService, List<RunInfo>>(s => s.RunsAsync(id));
    private Task<bool> ExistsAsync(string code) => Db(db => db.Set<Partner>().AnyAsync(p => p.Code == code));
    private Task<Guid> FlowAsync(string code, object fields, params object[] steps)
    {
        var o = ErpFixture.Json(fields);
        (o["code"], o["name"], o["steps"]) = (code, code, JsonSerializer.Serialize(steps, RecordBinder.Json));
        return erp.MasterAsync("workflows", o);
    }

    private async Task<Guid> OrderAsync(decimal price)
    {
        var id = await erp.DraftAsync("sales-orders", new { partnerId = erp.Customer, warehouseId = erp.Warehouse, date = ErpFixture.Today, lines = new[] { new { itemId = erp.Service, qty = 1, unitPrice = price } } });
        await erp.ActAsync("sales-orders", id, DocumentAction.Submit);
        return id;
    }

    [Fact]
    public async Task Functions_check_rights_and_input_and_save_all_or_nothing()
    {
        Task<object?> Call(ErpContext who, string key, object input) => erp.As(who, sp => sp.GetRequiredService<FunctionService>().InvokeAsync(key, ErpFixture.Json(input)));
        Assert.Equal(new Discounted(90), await Call(erp.Admin, "test-discount", new { percent = 10, amount = 100 }));
        await Assert.ThrowsAsync<ForbiddenException>(() => Call(erp.User("x", 0, []), "test-discount", new { percent = 10, amount = 100 }));
        await Assert.ThrowsAsync<ValidationException>(() => Call(erp.Admin, "test-discount", new { percent = 90, amount = 100 }));
        await Assert.ThrowsAsync<ValidationException>(() => Call(erp.Admin, "test-discount", new { percentage = 10, amount = 100 }));
        await Assert.ThrowsAsync<BusinessRuleException>(() => Call(erp.Admin, "test-partner", new { code = "FN1", fail = true }));
        Assert.False(await ExistsAsync("FN1"));
        await Call(erp.Admin, "test-partner", new { code = "FN2", fail = false });
        Assert.True(await ExistsAsync("FN2"));
        Assert.DoesNotContain(await erp.As(erp.User("x", 0, [], "test.partner.use"), sp => Task.FromResult(sp.GetRequiredService<FunctionService>().List())), f => f.Key == "test-discount");
        var schema = (await erp.Run<FunctionService, FunctionInfo[]>(s => Task.FromResult(s.List()))).Single(f => f.Key == "test-discount").Input;
        Assert.NotNull(schema["properties"]!["percent"]);
    }

    [Fact]
    public async Task Workflow_reacts_once_to_an_event()
    {
        var flow = await FlowAsync("BIG", new { trigger = "Event", eventPattern = "sales-orders.approved", condition = "total > 1000000" },
            new { kind = "Function", name = "cut", target = "test-discount", input = new { percent = 10, amount = "=total" } },
            new { kind = "Update", input = new { notes = "Diskon menjadi {cut_net} untuk {docNo}" } },
            new { kind = "Notify", target = "admin", when = "cut_net > 0", input = new { title = "Order {docNo}" } });
        var small = await OrderAsync(1000);
        await DispatchAsync();
        Assert.Equal(WorkflowRunStatus.Skipped, Assert.Single(await RunsAsync(flow)).Status);

        // An approved order can no longer be changed: the whole run is undone and the owner hears about it.
        await OrderAsync(2_000_000);
        await DispatchAsync();
        var failed = (await RunsAsync(flow))[0];
        Assert.Equal(WorkflowRunStatus.Failed, failed.Status);
        Assert.StartsWith("BIG:", await Db(db => db.Set<Notification>().OrderByDescending(n => n.Id).Select(n => n.Title).FirstAsync()));

        var w = await erp.GetAsync("workflows", flow);
        w["steps"] = """[{"kind":"Notify","target":"role:Administrator","input":{"title":"Order {docNo} =ok"}}]""";
        await erp.Run<EntityService, JsonObject>(s => s.SaveAsync("workflows", flow, w));
        var order = await erp.GetAsync("sales-orders", await OrderAsync(3_000_000));
        await DispatchAsync();
        await Db(db => db.Set<OutboxMessage>().Where(m => m.Type == "sales-orders.approved").ExecuteUpdateAsync(s => s.SetProperty(m => m.Status, OutboxStatus.Pending)));
        await DispatchAsync(); // delivered twice
        Assert.Equal(3, (await RunsAsync(flow)).Count);
        var (title, href) = ($"Order {order["docNo"]} =ok", $"/d/sales-orders/{(Guid)order["id"]!}");
        // The same workflow tried by hand on that order
        var tried = await erp.Run<WorkflowService, WorkflowResult>(s => s.TryAsync(flow, (Guid)order["id"]!, null));
        Assert.True(tried.Ran);
        Assert.Equal(1, await Db(db => db.Set<Notification>().CountAsync(n => n.Title == title && n.Href == href)));
        await erp.Run<EntityService>(s => s.DeactivateAsync("workflows", flow));
        _ = small;
    }

    [Fact]
    public async Task Workflow_never_gets_more_rights_than_its_owner()
    {
        Task Save(ErpContext who, object step) => erp.As(who, sp => sp.GetRequiredService<EntityService>().SaveAsync("workflows", null, ErpFixture.Json(new { code = "R" + Guid.NewGuid().ToString("N")[..6], name = "R", trigger = "Manual", steps = JsonSerializer.Serialize(new[] { step }, RecordBinder.Json) })));
        var limited = erp.User("terbatas", 0, [], "platform.workflows.*");
        await Assert.ThrowsAsync<ForbiddenException>(() => Save(limited, new { kind = "Function", target = "test-partner" }));
        await Assert.ThrowsAsync<ForbiddenException>(() => Save(limited, new { kind = "Create", target = "partners", input = new { name = "x" } }));
        await Assert.ThrowsAsync<ValidationException>(() => Save(erp.Admin, new { kind = "Act", target = "sales-orders", input = new { action = "approve" } }));
        await Assert.ThrowsAsync<ValidationException>(() => Save(erp.Admin, new { kind = "Create", target = "partners", input = new { salary = 1 } }));
        await Assert.ThrowsAsync<ValidationException>(() => Save(erp.Admin, new { kind = "Notify", target = "admin", input = new { title = "=system(1)" } }));
        // The person who starts it needs the rights as well.
        var flow = await FlowAsync("MAN", new { trigger = "Manual" }, new { kind = "Create", target = "partners", input = new { code = "{kode}", name = "Dari alur" } });
        await Assert.ThrowsAsync<ForbiddenException>(() => erp.As(erp.User("y", 0, [], "platform.workflows.*"), sp => sp.GetRequiredService<WorkflowService>().StartAsync(flow, null, new JsonObject { ["kode"] = "MAN1" })));
        var tried = await erp.Run<WorkflowService, WorkflowResult>(s => s.TryAsync(flow, null, new JsonObject { ["kode"] = "MAN2" }));
        Assert.Equal("created MAN2", Assert.Single(tried.Log).Result);
        Assert.False(await ExistsAsync("MAN2"));
        await erp.Run<WorkflowService>(s => s.StartAsync(flow, null, new JsonObject { ["kode"] = "MAN3" }));
        Assert.True(await ExistsAsync("MAN3"));
    }

    [Fact]
    public async Task Workflows_cannot_start_each_other_for_ever()
    {
        var flow = await FlowAsync("LOOP", new { trigger = "Event", eventPattern = "custom.loop" }, new { kind = "Event", target = "loop", input = new { n = 1 } });
        await Db(async db => { db.Publish("custom.loop", new { n = 0 }); return await db.SaveChangesAsync(); });
        await DispatchAsync();
        var runs = await RunsAsync(flow);
        Assert.Equal(WorkflowService.MaxDepth + 1, runs.Count);
        Assert.Equal(WorkflowRunStatus.Failed, runs[0].Status);
        await erp.Run<EntityService>(s => s.DeactivateAsync("workflows", flow));
    }

    [Fact]
    public async Task Scheduled_workflow_handles_each_matching_record()
    {
        for (var i = 0; i < 3; i++) await erp.MasterAsync("partners", new { code = "SCH" + i, name = "Jadwal", city = i < 2 ? "Garut" : "Solo" });
        var flow = await FlowAsync("DAILY", new { trigger = "Schedule", frequency = "Daily", hour = 6, source = "partners", filter = "city=Garut" }, new { kind = "Update", input = new { phone = "=\"0\" + len(code)" } });
        var scheduler = erp.Services.GetRequiredService<ReportScheduler>();
        var due = await Db(db => db.Set<WorkflowDefinition>().Where(w => w.Id == flow).Select(w => w.NextRunAt!.Value).SingleAsync());
        Assert.Equal(1, await scheduler.QueueAsync(due));
        Assert.Equal(0, await scheduler.QueueAsync(due));
        await DispatchAsync();
        var runs = await RunsAsync(flow); // one for the schedule and one for each record
        Assert.Equal(3, runs.Count);
        Assert.All(runs, r => Assert.Equal(WorkflowRunStatus.Done, r.Status));
        Assert.Equal("04,04,", string.Join(",", await Db(db => db.Set<Partner>().Where(p => p.Code.StartsWith("SCH")).OrderBy(p => p.Code).Select(p => p.Phone).ToArrayAsync())));
    }

    [Theory]
    [InlineData("adddays(today(), 1) > today()", true)]
    [InlineData("days('2026-01-01', '2026-02-01')", 31)]
    public void Date_functions(string expression, object expected) =>
        Assert.Equal(expected is int n ? (decimal)n : expected, Expressions.Evaluate(expression, new Dictionary<string, object?> { ["today"] = "2026-12-17" }));

    [Theory]
    [InlineData("qty * 'a' > 1 and contains(name, 'x')", true)]
    [InlineData("100 / qty", true)]
    [InlineData("qty >", false)]
    [InlineData("drop(qty)", false)]
    public void Expressions_can_be_checked_without_values(string expression, bool valid)
    {
        if (valid) Expressions.Check(expression); else Assert.Throws<ValidationException>(() => Expressions.Check(expression));
    }

    private static MemoryStream Zip(params (string Name, byte[] Data)[] files)
    {
        var m = new MemoryStream();
        using (var z = new ZipArchive(m, ZipArchiveMode.Create, true))
            foreach (var (name, data) in files) { using var s = z.CreateEntry(name).Open(); s.Write(data); }
        m.Position = 0;
        return m;
    }

    [Fact]
    public async Task Plugin_upload_needs_trust_and_can_be_rolled_back()
    {
        const string name = "BagusErp.Plugin.Loyalty";
        var dll = File.ReadAllBytes(Path.Combine(PluginFixture.Folder, name, name + ".dll"));
        Task Stage(string n, MemoryStream zip) => erp.Run<PluginStore>(s => s.StageAsync(n, zip));
        Assert.Contains("Plugins:Trusted", (await Assert.ThrowsAsync<BusinessRuleException>(() => Stage(name, Zip((name + ".dll", dll))))).Message);
        await Assert.ThrowsAsync<ValidationException>(() => Stage("../evil", Zip((name + ".dll", dll))));
        await Assert.ThrowsAsync<ValidationException>(() => Stage(name, new MemoryStream([1, 2, 3])));
        await Assert.ThrowsAsync<ValidationException>(() => Stage(name, Zip(("../../evil.txt", [1]), (name + ".dll", dll))));
        erp.Services.GetRequiredService<IConfiguration>()["Plugins:Trusted:0"] = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(dll));
        await Stage(name, Zip((name + ".dll", dll), ("version.txt", "1"u8.ToArray())));
        void Start() => PluginStore.ApplyStaged(erp.Plugins);
        string Version() => File.ReadAllText(Path.Combine(erp.Plugins, name, "version.txt"));
        Assert.False(Directory.Exists(Path.Combine(erp.Plugins, name)));
        Start();
        Assert.Equal("1", Version());
        await Stage(name, Zip((name + ".dll", dll), ("version.txt", "2"u8.ToArray())));
        Start();
        Assert.Equal("2", Version());
        await erp.Run<PluginStore>(s => s.RollbackAsync(name));
        Start();
        Assert.Equal("1", Version());
        await erp.Run<PluginStore>(s => s.RemoveAsync(name));
        Start();
        Assert.False(Directory.Exists(Path.Combine(erp.Plugins, name)));
        Assert.Equal(4, await Db(db => db.Set<AuditEntry>().CountAsync(a => a.EntityType == "plugin")));
    }

    [Fact]
    public async Task Site_summary_lists_extensions_and_failed_events_can_be_retried()
    {
        var site = await erp.Run<DevelopmentService, SiteInfo>(s => s.SiteAsync());
        Assert.Contains(site.Modules, m => m.Id == "finance" && !m.Plugin);
        Assert.Contains(await erp.Run<DevelopmentService, List<ExtensionItem>>(s => s.ExtensionsAsync()), x => x.Kind == "function" && x.Key == "inventory-stock-on-hand");
        var id = await Db(async db => { db.Publish("custom.broken", new { }); await db.SaveChangesAsync(); var m = db.Set<OutboxMessage>().Local.Single(); m.Status = OutboxStatus.DeadLetter; await db.SaveChangesAsync(); return m.Id; });
        await Assert.ThrowsAsync<ForbiddenException>(() => erp.As(erp.User("z", 0, [], "platform.development.read"), async sp => { await sp.GetRequiredService<DevelopmentService>().RetryAsync(id); return true; }));
        await erp.Run<DevelopmentService>(s => s.RetryAsync(id));
        await DispatchAsync();
        Assert.Equal(OutboxStatus.Done, (await erp.Run<DevelopmentService, List<EventRow>>(s => s.EventsAsync(null, "custom.broken"))).Single().Status);
    }
}
