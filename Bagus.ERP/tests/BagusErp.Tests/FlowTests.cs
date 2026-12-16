using System.Text.Json;
using System.Text;
using System.Text.Json.Nodes;
using BagusErp.Abstractions;
using BagusErp.Finance.Application;
using BagusErp.Finance.Contracts;
using BagusErp.Finance.Domain;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Documents;
using BagusErp.Kernel.Messaging;
using BagusErp.Kernel.Metadata;
using BagusErp.Kernel.Platform;
using BagusErp.Kernel.Reporting;
using BagusErp.Kernel.Security;
using BagusErp.Sales.Application;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;

namespace BagusErp.Tests;

public class FlowTests(ErpFixture erp) : IClassFixture<ErpFixture>
{
    private static DateOnly Today => ErpFixture.Today;

    [Fact]
    public async Task A_fetched_record_can_be_sent_back()
    {
        var id = await erp.DraftAsync("sales-orders", new { partnerId = erp.Customer, warehouseId = erp.Warehouse, lines = new[] { new { itemId = erp.Item, qty = 1 } } });
        var first = await erp.GetAsync("sales-orders", id);
        await erp.Run<DocumentService, JsonObject>(s => s.UpdateAsync("sales-orders", id, (JsonObject)first.DeepClone(), (int)first["version"]!));
        Assert.Equal(first["total"]!.ToString(), (await erp.GetAsync("sales-orders", id))["total"]!.ToString());
    }

    [Fact]
    public async Task Order_to_cash()
    {
        await erp.BuyAsync(erp.Item, 10, 60_000);
        var (qty, value) = await erp.StockAsync(erp.Item);
        decimal ar = await erp.BalanceAsync("receivable"), cogs = await erp.BalanceAsync("cogs"), vat = await erp.BalanceAsync("vat-out");

        var so = await erp.PostAsync("sales-orders", await erp.DraftAsync("sales-orders", new { partnerId = erp.Customer, warehouseId = erp.Warehouse, lines = new[] { new { itemId = erp.Item, qty = 4 } } }));
        var delivery = await erp.PostAsync("deliveries", await erp.ConvertAsync("sales-orders", so, "deliveries"));
        var invoice = await erp.PostAsync("sales-invoices", await erp.ConvertAsync("deliveries", delivery, "sales-invoices"));

        var doc = await erp.GetAsync("sales-invoices", invoice);
        Assert.Equal((400_000m, 44_000m, 444_000m), ((decimal)doc["subtotal"]!, (decimal)doc["taxTotal"]!, (decimal)doc["total"]!));
        Assert.Equal(444_000, await erp.BalanceAsync("receivable") - ar);
        Assert.Equal(-44_000, await erp.BalanceAsync("vat-out") - vat);
        var cost = await erp.BalanceAsync("cogs") - cogs;
        Assert.Equal((qty - 4, value - cost), await erp.StockAsync(erp.Item));

        // Nothing is left on the order
        await Assert.ThrowsAsync<BusinessRuleException>(() => erp.ConvertAsync("sales-orders", so, "deliveries"));
        await Assert.ThrowsAsync<BusinessRuleException>(() => erp.ConvertAsync("sales-orders", so, "sales-invoices"));

        // The customer withholds 2% PPh 23 and pays the rest
        var item = await erp.Run<ISubledger, Guid?>(s => s.FindAsync("sales-invoices", invoice));
        var bank = await erp.As(erp.Admin, sp => sp.GetRequiredService<ErpDbContext>().Set<Account>().Where(a => a.SystemKey == "bank").Select(a => a.Id).FirstAsync());
        var payment = await erp.PostAsync("payments", await erp.DraftAsync("payments", new { direction = "Receive", partnerId = erp.Customer, accountId = bank, amount = 436_000, withholding = 8_000, lines = new[] { new { openItemId = item, amount = 444_000 } } }));
        Assert.Equal(ar, await erp.BalanceAsync("receivable"));
        await Assert.ThrowsAsync<BusinessRuleException>(() => erp.ActAsync("sales-invoices", invoice, DocumentAction.Cancel, "salah"));

        // Undo everything in reverse: the books return to where they were
        await erp.ActAsync("payments", payment, DocumentAction.Cancel, "salah");
        await erp.ActAsync("sales-invoices", invoice, DocumentAction.Cancel, "salah");
        await erp.ActAsync("deliveries", delivery, DocumentAction.Cancel, "salah");
        Assert.Equal((ar, cogs, vat), (await erp.BalanceAsync("receivable"), await erp.BalanceAsync("cogs"), await erp.BalanceAsync("vat-out")));
        Assert.Equal((qty, value), await erp.StockAsync(erp.Item));
        Assert.Equal(0, await erp.OutOfBalanceAsync());
        await erp.ConvertAsync("sales-orders", so, "deliveries");
    }

    [Fact]
    public async Task Procure_to_pay_with_three_way_match()
    {
        var grni = await erp.BalanceAsync("grni");
        var receipt = await erp.BuyAsync(erp.Item, 10, 50_000);
        Assert.Equal(-500_000, await erp.BalanceAsync("grni") - grni);

        async Task<Guid> Invoice(decimal qty, decimal price)
        {
            var id = await erp.ConvertAsync("goods-receipts", receipt, "purchase-invoices");
            var doc = await erp.GetAsync("purchase-invoices", id);
            doc["lines"]![0]!["qty"] = qty;
            doc["lines"]![0]!["unitPrice"] = price;
            await erp.Run<DocumentService>(s => s.UpdateAsync("purchase-invoices", id, doc));
            return id;
        }
        await Assert.ThrowsAsync<BusinessRuleException>(async () => await erp.PostAsync("purchase-invoices", await Invoice(11, 50_000)));
        await Assert.ThrowsAsync<BusinessRuleException>(async () => await erp.PostAsync("purchase-invoices", await Invoice(10, 60_000)));
        var variance = await erp.BalanceAsync("price-variance");
        await erp.PostAsync("purchase-invoices", await Invoice(10, 50_500)); // within the 2% tolerance
        Assert.Equal(grni, await erp.BalanceAsync("grni"));
        Assert.Equal(5_000, await erp.BalanceAsync("price-variance") - variance);
        Assert.Equal(0, await erp.OutOfBalanceAsync());
    }

    [Fact]
    public async Task Foreign_currency_gain_is_realised_on_payment()
    {
        decimal fx = await erp.BalanceAsync("fx"), ar = await erp.BalanceAsync("receivable");
        var invoice = await erp.PostAsync("sales-invoices", await erp.DraftAsync("sales-invoices", new { partnerId = erp.Customer, currency = "USD", exchangeRate = 16_000, lines = new[] { new { description = "Consulting", qty = 1, unitPrice = 1_000 } } }));
        var item = await erp.Run<ISubledger, Guid?>(s => s.FindAsync("sales-invoices", invoice));
        var bank = await erp.As(erp.Admin, sp => sp.GetRequiredService<ErpDbContext>().Set<Account>().Where(a => a.SystemKey == "bank").Select(a => a.Id).FirstAsync());
        await erp.PostAsync("payments", await erp.DraftAsync("payments", new { direction = "Receive", partnerId = erp.Customer, accountId = bank, currency = "USD", exchangeRate = 16_500, amount = 1_000, lines = new[] { new { openItemId = item, amount = 1_000 } } }));
        Assert.Equal(-500_000, await erp.BalanceAsync("fx") - fx);
        Assert.Equal(ar, await erp.BalanceAsync("receivable"));
    }

    [Fact]
    public async Task Fifo_uses_the_oldest_cost_first()
    {
        await erp.BuyAsync(erp.FifoItem, 5, 10_000);
        await erp.BuyAsync(erp.FifoItem, 5, 20_000);
        var cogs = await erp.BalanceAsync("cogs");
        await erp.PostAsync("deliveries", await erp.DraftAsync("deliveries", new { partnerId = erp.Customer, warehouseId = erp.Warehouse, lines = new[] { new { itemId = erp.FifoItem, qty = 7 } } }));
        Assert.Equal(5 * 10_000 + 2 * 20_000, await erp.BalanceAsync("cogs") - cogs);
        Assert.Equal((3m, 60_000m), await erp.StockAsync(erp.FifoItem));
    }

    [Fact]
    public async Task Stock_cannot_go_negative_and_a_failed_post_changes_nothing()
    {
        var item = await erp.MasterAsync("items", new { code = "EMPTY", name = "Kosong", purchasePrice = 1_000 });
        await erp.BuyAsync(erp.Item, 5, 60_000);
        var before = await erp.StockAsync(erp.Item);
        var id = await erp.DraftAsync("deliveries", new { partnerId = erp.Customer, warehouseId = erp.Warehouse, lines = new[] { new { itemId = erp.Item, qty = 1 }, new { itemId = item, qty = 1 } } });
        await erp.ActAsync("deliveries", id, DocumentAction.Submit);
        await Assert.ThrowsAsync<BusinessRuleException>(() => erp.ActAsync("deliveries", id, DocumentAction.Post));
        Assert.Equal(before, await erp.StockAsync(erp.Item));
        Assert.Equal("Approved", (string)(await erp.GetAsync("deliveries", id))["status"]!);
    }

    [Fact]
    public async Task A_failed_step_inside_a_larger_transaction_leaves_nothing_behind()
    {
        var item = await erp.MasterAsync("items", new { code = "EMPTY2", name = "Kosong", purchasePrice = 1_000 });
        await erp.BuyAsync(erp.Item, 5, 60_000);
        var before = await erp.StockAsync(erp.Item);
        var id = await erp.DraftAsync("deliveries", new { partnerId = erp.Customer, warehouseId = erp.Warehouse, lines = new[] { new { itemId = erp.Item, qty = 1 }, new { itemId = item, qty = 1 } } });
        await erp.ActAsync("deliveries", id, DocumentAction.Submit);
        await erp.As(erp.Admin, async sp =>
        {
            await sp.GetRequiredService<ErpDbContext>().InTransactionAsync(async () =>
                await Assert.ThrowsAsync<BusinessRuleException>(() => sp.GetRequiredService<DocumentService>().TransitionAsync("deliveries", id, DocumentAction.Post)));
            return true;
        });
        Assert.Equal(before, await erp.StockAsync(erp.Item));
    }

    [Fact]
    public async Task Concurrent_posts_never_oversell_and_numbers_have_no_gaps()
    {
        var item = await erp.MasterAsync("items", new { code = "RACE", name = "Rebutan", purchasePrice = 1_000 });
        await erp.BuyAsync(item, 5, 1_000);
        var ids = new List<Guid>();
        for (var i = 0; i < 12; i++)
        {
            var id = await erp.DraftAsync("deliveries", new { partnerId = erp.Customer, warehouseId = erp.Warehouse, lines = new[] { new { itemId = item, qty = 1 } } });
            await erp.ActAsync("deliveries", id, DocumentAction.Submit);
            ids.Add(id);
        }
        var results = await Task.WhenAll(ids.Select(async id => { try { await erp.ActAsync("deliveries", id, DocumentAction.Post); return true; } catch (BusinessRuleException) { return false; } }));
        Assert.Equal(5, results.Count(r => r));
        Assert.Equal((0m, 0m), await erp.StockAsync(item));

        var numbers = await erp.As(erp.Admin, sp => sp.GetRequiredService<ErpDbContext>().Set<JournalEntry>().Where(j => j.Date == Today).Select(j => j.DocNo).ToListAsync());
        var sequence = numbers.Select(n => int.Parse(n.Split('-')[^1])).Order().ToArray();
        Assert.Equal(Enumerable.Range(sequence[0], sequence.Length), sequence);
    }

    [Fact]
    public async Task Creator_cannot_approve_and_limits_apply()
    {
        var role = await erp.As(erp.Admin, sp => sp.GetRequiredService<ErpDbContext>().Set<Role>().Where(r => r.Name == "Sales Manager").Select(r => r.Id).FirstAsync());
        ErpContext manager = erp.User("boss", 500_000_000, [role], "sales.*"), junior = erp.User("junior", 120_000_000, [role], "sales.*"), other = erp.User("other", null, [], "sales.*");
        Task<JsonObject> Act(ErpContext who, Guid id, DocumentAction a) => erp.As(who, sp => sp.GetRequiredService<DocumentService>().TransitionAsync("sales-orders", id, a));
        var id = (Guid)(await erp.As(manager, sp => sp.GetRequiredService<DocumentService>().CreateAsync("sales-orders", ErpFixture.Json(new { partnerId = erp.Customer, lines = new[] { new { itemId = erp.Service, qty = 300 } } }))))["id"]!;
        Assert.Equal("Submitted", (string)(await Act(manager, id, DocumentAction.Submit))["status"]!);
        await Assert.ThrowsAsync<ForbiddenException>(() => Act(manager, id, DocumentAction.Approve)); // own document
        await Assert.ThrowsAsync<ForbiddenException>(() => Act(junior, id, DocumentAction.Approve));  // above the limit
        await Assert.ThrowsAsync<ForbiddenException>(() => Act(other, id, DocumentAction.Approve));   // wrong role
        await Assert.ThrowsAsync<BusinessRuleException>(() => Act(manager, id, DocumentAction.Post)); // not approved yet
        var second = erp.User("boss2", 500_000_000, [role], "sales.*");
        Assert.Equal("Approved", (string)(await Act(second, id, DocumentAction.Approve))["status"]!);
    }

    [Fact]
    public async Task Permissions_tenant_and_company_are_enforced()
    {
        var reader = erp.User("reader", 0, [], "sales.*.read");
        await Assert.ThrowsAsync<ForbiddenException>(() => erp.As(reader, sp => sp.GetRequiredService<DocumentService>().CreateAsync("sales-orders", [])));
        await Assert.ThrowsAsync<ForbiddenException>(() => erp.As(reader, sp => sp.GetRequiredService<EntityService>().ListAsync("journals", new ListQuery())));
        foreach (var change in new Action<ErpContext>[] { c => c.TenantId = Guid.NewGuid(), c => c.CompanyId = Guid.NewGuid() })
        {
            var stranger = new ErpContext();
            stranger.CopyFrom(erp.Admin);
            change(stranger);
            await Assert.ThrowsAsync<NotFoundException>(() => erp.As(stranger, sp => sp.GetRequiredService<EntityService>().GetAsync("warehouses", erp.Warehouse)));
        }
    }

    [Fact]
    public async Task Clients_cannot_set_system_fields()
    {
        var id = await erp.DraftAsync("sales-orders", new { partnerId = erp.Customer, status = "Posted", docNo = "HACK", total = 1, lines = new[] { new { itemId = erp.Service, qty = 1, fulfilledQty = 99 } } });
        var doc = await erp.GetAsync("sales-orders", id);
        Assert.Equal(("Draft", 555_000m, 0m), ((string)doc["status"]!, (decimal)doc["total"]!, (decimal)doc["lines"]![0]!["fulfilledQty"]!));
        await Assert.ThrowsAsync<ValidationException>(() => erp.DraftAsync("sales-orders", new { partnerId = erp.Customer, tenantId = Guid.NewGuid() }));
        await Assert.ThrowsAsync<ConflictException>(() => erp.Run<DocumentService>(s => s.UpdateAsync("sales-orders", id, [], 99)));
    }

    [Fact]
    public async Task Closed_periods_reject_postings()
    {
        await erp.Run<PeriodService>(p => p.CloseAsync(2020, 3));
        var accounts = await erp.As(erp.Admin, sp => sp.GetRequiredService<ErpDbContext>().Set<Account>().Take(2).Select(a => a.Id).ToListAsync());
        object Journal(DateOnly d) => new { date = d, description = "x", lines = new object[] { new { accountId = accounts[0], debit = 5 }, new { accountId = accounts[1], credit = 5 } } };
        await Assert.ThrowsAsync<BusinessRuleException>(() => erp.DraftAsync("journals", Journal(new(2020, 3, 5))));
        await erp.PostAsync("journals", await erp.DraftAsync("journals", Journal(new(2020, 4, 5))));
    }

    [Fact]
    public async Task Pos_sells_delivers_and_collects_in_one_step()
    {
        await erp.BuyAsync(erp.Item, 3, 60_000);
        var cash = await erp.As(erp.Admin, sp => sp.GetRequiredService<ErpDbContext>().Set<Account>().Where(a => a.SystemKey == "cash").Select(a => a.Id).FirstAsync());
        var before = await erp.BalanceAsync("cash");
        var cashier = erp.User("kasir", 0, [], "sales.pos.sell");
        var receipt = await erp.As(cashier, sp => sp.GetRequiredService<PosService>().CheckoutAsync(new(erp.Warehouse, cash, [new(erp.Item, 2)], 250_000)));
        Assert.Equal((222_000m, 28_000m), (receipt.Total, receipt.Change));
        Assert.Equal(222_000, await erp.BalanceAsync("cash") - before);
        await Assert.ThrowsAsync<ValidationException>(() => erp.As(cashier, sp => sp.GetRequiredService<PosService>().CheckoutAsync(new(erp.Warehouse, cash, [new(erp.Item, 1)], 10))));
    }

    [Fact]
    public async Task Work_order_moves_cost_into_the_finished_item()
    {
        Guid raw = await erp.MasterAsync("items", new { code = "RAW", name = "Bahan", purchasePrice = 1_000 }), made = await erp.MasterAsync("items", new { code = "MADE", name = "Jadi", isManufactured = true });
        var center = await erp.MasterAsync("work-centers", new { code = "WC", name = "WC", hourlyRate = 10_000 });
        var routing = await erp.MasterAsync("routings", new { code = "R", name = "R", lines = new[] { new { operation = "Rakit", workCenterId = center, setupHours = 1, hoursPerUnit = 0.5 } } });
        var bom = await erp.MasterAsync("boms", new { code = "B", name = "B", itemId = made, routingId = routing, lines = new[] { new { itemId = raw, qty = 3 } } });
        await erp.BuyAsync(raw, 30, 1_000);
        await erp.PostAsync("work-orders", await erp.DraftAsync("work-orders", new { bomId = bom, qty = 10, warehouseId = erp.Warehouse }));
        Assert.Equal((10m, 30_000m + 60_000m), await erp.StockAsync(made));
        Assert.Equal((0m, 0m), await erp.StockAsync(raw));
        Assert.Equal(0, await erp.BalanceAsync("wip"));
    }

    [Theory]
    [InlineData(FileFormat.Xlsx)]
    [InlineData(FileFormat.Csv)]
    public async Task Master_data_round_trips_through_files(FileFormat format)
    {
        var code = "IMP-" + format;
        await erp.MasterAsync("items", new { code, name = "=SUM(1), \"kutip\"", salesPrice = 12_500.5, reorderPoint = 3, trackBatch = true });
        var file = await erp.Run<DataTransferService, ExportFile>(s => s.ExportAsync("items", format, new ListQuery { Search = code }));
        var count = await erp.As(erp.Admin, sp => sp.GetRequiredService<ErpDbContext>().Set<Inventory.Domain.Item>().CountAsync());
        var r = await erp.Run<DataTransferService, ImportResult>(s => s.ImportAsync("items", new MemoryStream(file.Data), format, false));
        Assert.Equal((1, 0, 1, true), (r.Rows, r.Created, r.Updated, r.Applied));
        var row = await erp.As(erp.Admin, sp => sp.GetRequiredService<ErpDbContext>().Set<Inventory.Domain.Item>().FirstAsync(i => i.Code == code));
        Assert.Equal(("=SUM(1), \"kutip\"", 12_500.5m, true), (row.Name, row.SalesPrice, row.TrackBatch));
        Assert.Equal(count, await erp.As(erp.Admin, sp => sp.GetRequiredService<ErpDbContext>().Set<Inventory.Domain.Item>().CountAsync()));
    }

    [Fact]
    public async Task Every_master_type_has_an_export_and_a_template_that_imports()
    {
        foreach (var t in erp.Services.GetRequiredService<TypeRegistry>().All.Where(t => !t.IsDocument))
            foreach (var f in Enum.GetValues<FileFormat>())
            {
                Assert.NotEmpty((await erp.Run<DataTransferService, ExportFile>(s => s.TemplateAsync(t.Key, f))).Data);
                var file = await erp.Run<DataTransferService, ExportFile>(s => s.ExportAsync(t.Key, f));
                if (t.Meta.ReadOnly || (f == FileFormat.Csv && t.LinesProperty is not null)) continue;
                if ((await erp.Run<EntityService, ListResult>(s => s.ListAsync(t.Key, new ListQuery()))).Items.Count == 0) continue;
                var r = await erp.Run<DataTransferService, ImportResult>(s => s.ImportAsync(t.Key, new MemoryStream(file.Data), f, true));
                Assert.True(r.Errors.Count == 0, $"{t.Key} {f}: {r.Errors.FirstOrDefault()}");
            }
    }

    [Fact]
    public async Task Imports_are_all_or_nothing_and_name_the_row()
    {
        var csv = "code;name;salesPrice;taxCode\r\nNEW-1;Baru;1.250,75;PPN\r\nNEW-2;Salah;abc;PPN\r\nNEW-3;Salah;1;TIDAK-ADA\r\n"u8.ToArray();
        var r = await erp.Run<DataTransferService, ImportResult>(s => s.ImportAsync("items", new MemoryStream(csv), FileFormat.Csv, false));
        Assert.False(r.Applied);
        Assert.Equal([3, 4], r.Errors.Select(e => e.Row));
        Assert.Empty(await erp.Run<EntityService, List<LookupItem>>(s => s.LookupAsync("items", "NEW-1")));
        var ok = Encoding.UTF8.GetBytes("code;name;salesPrice;taxCode\r\nNEW-1;Baru;1.250,75;PPN\r\n");
        Assert.True((await erp.Run<DataTransferService, ImportResult>(s => s.ImportAsync("items", new MemoryStream(ok), FileFormat.Csv, false))).Applied);
        var item = await erp.As(erp.Admin, sp => sp.GetRequiredService<ErpDbContext>().Set<Inventory.Domain.Item>().FirstAsync(i => i.Code == "NEW-1"));
        Assert.Equal(1250.75m, item.SalesPrice);
    }

    [Fact]
    public async Task Audit_chain_detects_tampering()
    {
        await erp.MasterAsync("departments", new { code = "AUD", name = "Audit" });
        while (await erp.Run<AuditService, int>(s => s.SealAsync()) > 0) { }
        var check = await erp.Run<AuditService, AuditCheck>(s => s.VerifyAsync());
        Assert.Null(check.BrokenAt);
        Assert.True(check.Sealed > 10);
        await erp.As(erp.Admin, sp => sp.GetRequiredService<ErpDbContext>().Set<AuditEntry>().Where(a => a.Sequence == 5).ExecuteUpdateAsync(s => s.SetProperty(a => a.UserName, "someone")));
        Assert.Equal(5, (await erp.Run<AuditService, AuditCheck>(s => s.VerifyAsync())).BrokenAt);
        await erp.As(erp.Admin, sp => sp.GetRequiredService<ErpDbContext>().Set<AuditEntry>().Where(a => a.Sequence == 5).ExecuteUpdateAsync(s => s.SetProperty(a => a.UserName, "system")));
    }

    [Fact]
    public async Task Events_are_delivered_from_the_outbox()
    {
        // Two web nodes follow the outbox while a third process delivers it: each node sees every event exactly once.
        var nodes = Enumerable.Range(0, 2).Select(_ =>
        {
            var (feed, seen) = (new LiveFeed(), new List<ErpEvent>());
            feed.Received += seen.Add;
            return (Tail: ActivatorUtilities.CreateInstance<LiveTail>(erp.Services, feed), Seen: seen);
        }).ToArray();
        foreach (var n in nodes) await n.Tail.PollAsync();
        var id = await erp.PostAsync("quotations", await erp.DraftAsync("quotations", new { partnerId = erp.Customer, lines = new[] { new { itemId = erp.Service, qty = 1 } } }));
        await nodes[0].Tail.PollAsync();
        var dispatcher = erp.Services.GetRequiredService<OutboxDispatcher>();
        while (await dispatcher.DispatchAsync() > 0) { }
        foreach (var n in nodes) { await n.Tail.PollAsync(); await n.Tail.PollAsync(); }
        Assert.All(nodes, n => Assert.Equal(["quotations.approved", "quotations.posted"], n.Seen.Where(e => e.Payload.Contains(id.ToString())).Select(e => e.Type)));
        Assert.False(await erp.Run<ErpDbContext, bool>(db => db.Set<OutboxMessage>().AnyAsync(m => m.Status == OutboxStatus.Pending)));
    }

    [Fact]
    public async Task Custom_entities_validate_and_compute()
    {
        await erp.Run<DynamicEntityService>(s => s.SaveDefinitionAsync("trips", "Trips", [new("from", "From", FieldKind.Integer, true), new("to", "To", FieldKind.Integer, true), new("km", "Km", FieldKind.Decimal, Formula: "to - from")], "to > from", "Wrong order"));
        var r = await erp.Run<DynamicEntityService, JsonObject>(s => s.SaveAsync("trips", null, new JsonObject { ["from"] = 10, ["to"] = 25 }));
        Assert.Equal(15, (decimal)r["km"]!);
        await Assert.ThrowsAsync<ValidationException>(() => erp.Run<DynamicEntityService>(s => s.SaveAsync("trips", null, new JsonObject { ["from"] = 10, ["to"] = 5 })));
    }

    [Fact]
    public async Task Wrong_passwords_lock_the_account()
    {
        var auth = erp.Services.GetRequiredService<AuthService>();
        var role = erp.Admin.RoleIds.First();
        await erp.Run<UserService>(s => s.SaveUserAsync(new User { UserName = "locked", DisplayName = "L", RoleIds = [role] }, "Rahasia123!"));
        Assert.NotNull((await auth.SignInAsync("locked", "Rahasia123!", "x")).Principal);
        for (var i = 0; i < 5; i++) Assert.Null((await auth.SignInAsync("locked", "salah", "x")).Principal);
        Assert.Null((await auth.SignInAsync("locked", "Rahasia123!", "x")).Principal);
    }
}

/// <summary>Seeds the complete demo company through the real services, then checks that the books agree with each other.</summary>
public sealed class DemoFixture : ErpFixture { protected override Dictionary<string, string?> Settings => new() { ["Demo:Enabled"] = "true" }; }

public class DemoTests(DemoFixture erp) : IClassFixture<DemoFixture>
{
    [Fact]
    public async Task Books_are_consistent()
    {
        Assert.Equal(0, await erp.OutOfBalanceAsync());
        var stock = await erp.As(erp.Admin, async sp => await sp.GetRequiredService<ErpDbContext>().Set<Inventory.Domain.StockBalance>().SumAsync(b => b.Value));
        Assert.Equal(stock, await erp.BalanceAsync("inventory"));
        var items = await erp.As(erp.Admin, sp => sp.GetRequiredService<ErpDbContext>().Set<OpenItem>().AsNoTracking().ToListAsync());
        Assert.Equal(items.Where(i => i.Kind == OpenItemKind.Receivable).Sum(i => i.Amount - i.Paid), await erp.BalanceAsync("receivable"));
        Assert.Equal(-items.Where(i => i.Kind == OpenItemKind.Payable).Sum(i => i.Amount - i.Paid), await erp.BalanceAsync("payable"));
        var layers = await erp.As(erp.Admin, async sp => await sp.GetRequiredService<ErpDbContext>().Set<Inventory.Domain.StockLayer>().SumAsync(b => b.RemainingValue));
        Assert.True(layers > 0);
    }

    [Fact]
    public async Task Balance_sheet_balances()
    {
        var t = await erp.Run<FinanceReports, TableModel>(r => r.BalanceSheetAsync(new(ErpFixture.Today.Year, 1, 1), ErpFixture.Today, default));
        decimal Row(string label) => (decimal)t.Rows.First(r => (string?)r[1] == label)[2]!;
        Assert.Equal(Row("Total assets"), Row("Total liabilities and equity"));
        Assert.True(Row("Total assets") > 1_000_000_000);
    }

    [Fact]
    public async Task Every_dashboard_and_report_exports()
    {
        DateOnly from = ErpFixture.Today.AddMonths(-11), to = ErpFixture.Today;
        foreach (var (key, _) in await erp.Run<DashboardService, List<(string, string)>>(s => s.ListAsync()))
        {
            var model = await erp.Run<DashboardService, DashboardModel>(s => s.BuildAsync(key, from, to));
            var pdf = await erp.Run<Exporter, ExportFile>(x => Task.FromResult(x.Dashboard(model, ExportFormat.Pdf, "PT Contoh")));
            Assert.Equal("%PDF"u8.ToArray(), pdf.Data[..4]);
            var xlsx = await erp.Run<Exporter, ExportFile>(x => Task.FromResult(x.Dashboard(model, ExportFormat.Xlsx)));
            using var book = new XLWorkbook(new MemoryStream(xlsx.Data));
            Assert.True(book.Worksheets.Count >= 1);
            using var package = DocumentFormat.OpenXml.Packaging.SpreadsheetDocument.Open(new MemoryStream(xlsx.Data), false);
            var errors = new DocumentFormat.OpenXml.Validation.OpenXmlValidator().Validate(package).Select(e => $"{key}: {e.Description} @ {e.Path?.XPath}").ToArray();
            Assert.Empty(errors);
            Assert.Equal(model.Charts.Count(c => c.Categories.Length > 0), package.WorkbookPart!.WorksheetParts.Sum(w => w.DrawingsPart?.ChartParts.Count() ?? 0));
        }
        foreach (var key in await erp.As(erp.Admin, sp => Task.FromResult(sp.GetServices<IReportProvider>().Select(r => r.Key).ToArray())))
        {
            var table = await erp.Run<Kernel.Api.ReportRunner, TableModel>(s => s.RunAsync(key, from, to));
            foreach (var f in Enum.GetValues<ExportFormat>()) Assert.NotEmpty((await erp.Run<Exporter, ExportFile>(x => Task.FromResult(x.Table(table with { Rows = [.. table.Rows.Take(200)] }, f)))).Data);
        }
    }

    [Fact]
    public async Task EFaktur_contains_every_taxed_invoice()
    {
        DateOnly to = new DateOnly(ErpFixture.Today.Year, ErpFixture.Today.Month, 1).AddDays(-1), from = new(to.Year, to.Month, 1);
        var file = await erp.Run<Localization.Indonesia.EFakturService, ExportFile>(s => s.ExportAsync(from, to));
        var xml = System.Xml.Linq.XDocument.Load(new MemoryStream(file.Data));
        var expected = await erp.As(erp.Admin, sp => sp.GetRequiredService<ErpDbContext>().Set<Sales.Domain.SalesInvoice>().CountAsync(i => i.Status == DocumentStatus.Posted && i.Date >= from && i.Date <= to && i.TaxTotal > 0));
        Assert.Equal(expected, xml.Descendants("TaxInvoice").Count());
        Assert.All(xml.Descendants("TrxCode"), e => Assert.Equal("04", e.Value));
    }
}
