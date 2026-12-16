using BagusErp.Abstractions;
using BagusErp.Kernel.Documents;

namespace BagusErp.Tests;

public sealed class ListFixture : ErpFixture;

/// <summary>Filter, sort, group and page of the generic list, on every database provider.</summary>
public class ListTests(ListFixture erp) : IClassFixture<ListFixture>
{
    private Task<ListResult> List(string key, ListQuery q) => erp.Run<EntityService, ListResult>(s => s.ListAsync(key, q with { WithTotal = true }));
    private async Task<string> Codes(string key, params (string, string)[] filters) =>
        string.Join(",", (await List(key, new() { Filters = filters.ToDictionary(f => f.Item1, f => f.Item2), Sort = "code" })).Items.Select(i => i["code"]));

    [Fact]
    public async Task Filters_groups_and_pages()
    {
        foreach (var (code, city, days, limit) in new[] { ("LA", "Bandung", 10, 100m), ("LB", "Bandung", 20, 250.5m), ("LC", "Bogor", 30, 0m), ("LD", "", 30, 999m) })
            await erp.MasterAsync("partners", new { code, name = "Daftar " + code, city, paymentTermDays = days, creditLimit = limit, isVendor = code == "LB" });
        (string, string) ours = ("name", "daftar");
        Assert.Equal("LA,LB", await Codes("partners", ours, ("city", "BAND")));
        Assert.Equal("LC", await Codes("partners", ours, ("city", "=Bogor")));
        Assert.Equal("LD", await Codes("partners", ours, ("city", "=")));
        Assert.Equal("LB,LC,LD", await Codes("partners", ours, ("paymentTermDays", ">10")));
        Assert.Equal("LA,LB", await Codes("partners", ours, ("paymentTermDays", "10..20")));
        Assert.Equal("LB", await Codes("partners", ours, ("paymentTermDays", "10..20 && >=15")));
        Assert.Equal("LA,LB,LC", await Codes("partners", ours, ("creditLimit", "<=250.5")));
        Assert.Equal("LB", await Codes("partners", ours, ("isVendor", "true")));
        await Assert.ThrowsAsync<ValidationException>(() => Codes("partners", ("creditLimit", ">abc")));
        await Assert.ThrowsAsync<ValidationException>(() => Codes("partners", ("passwordHash", "x")));

        var q = new ListQuery { Filters = new Dictionary<string, string> { ["name"] = "daftar" } };
        var groups = await erp.Run<EntityService, List<ListGroup>>(s => s.GroupAsync("partners", "city", q));
        Assert.Equal([(null, 1), ("Bandung", 2), ("Bogor", 1)], groups.Select(g => ((string?)g.Value, g.Count)));
        foreach (var g in groups) Assert.Equal(g.Count, (await List("partners", q with { Filters = new Dictionary<string, string> { ["name"] = "daftar", ["city"] = g.Filter } })).Total);
        Assert.Equal([10, 20, 30], (await erp.Run<EntityService, List<ListGroup>>(s => s.GroupAsync("partners", "paymentTermDays", q))).Select(g => g.Value));

        var page = await List("partners", q with { Sort = "creditLimit", Desc = true, Skip = 1, Take = 2 });
        Assert.Equal((4, "LB,LA"), (page.Total, string.Join(",", page.Items.Select(i => i["code"]))));
    }

    [Fact]
    public async Task Documents_by_reference_month_and_status()
    {
        foreach (var date in new[] { "2025-01-31", "2025-02-01", "2025-02-28" })
            await erp.DraftAsync("sales-orders", new { partnerId = erp.Customer, warehouseId = erp.Warehouse, date, lines = new[] { new { itemId = erp.Service, qty = 1 } } });
        var q = new ListQuery { Filters = new Dictionary<string, string> { ["date"] = "2025-01-01..2025-12-31", ["partnerId"] = "pelanggan sa" } };
        Assert.Equal(3, (await List("sales-orders", q)).Total);
        var months = await erp.Run<EntityService, List<ListGroup>>(s => s.GroupAsync("sales-orders", "date", q));
        Assert.Equal([(new DateOnly(2025, 1, 1), 1), (new DateOnly(2025, 2, 1), 2)], months.Select(g => ((DateOnly)g.Value!, g.Count)));
        Assert.Equal("2025-02-01..2025-02-28", months[1].Filter);
        Assert.Equal((erp.Customer, 3), (await erp.Run<EntityService, List<ListGroup>>(s => s.GroupAsync("sales-orders", "partnerId", q))).Select(g => ((Guid)g.Value!, g.Count)).Single());
        Assert.Equal((DocumentStatus.Draft, 3), (await erp.Run<EntityService, List<ListGroup>>(s => s.GroupAsync("sales-orders", "status", q))).Select(g => ((DocumentStatus)g.Value!, g.Count)).Single());
        Assert.Equal(0, (await List("sales-orders", q with { Filters = new Dictionary<string, string> { ["partnerId"] = "tidak ada" } })).Total);
    }

    [Fact]
    public async Task Hidden_fields_cannot_be_used_to_guess()
    {
        var clerk = erp.User("juru", 0, [], "hr.employees.read");
        var hidden = erp.Services.GetRequiredService<TypeRegistry>().Get("employees").Fields.First(f => f.Meta.Permission is not null).Name;
        await Assert.ThrowsAsync<ForbiddenException>(() => erp.As(clerk, sp => sp.GetRequiredService<EntityService>().ListAsync("employees", new() { Sort = hidden })));
        await Assert.ThrowsAsync<ForbiddenException>(() => erp.As(clerk, sp => sp.GetRequiredService<EntityService>().GroupAsync("employees", hidden, new())));
    }
}
