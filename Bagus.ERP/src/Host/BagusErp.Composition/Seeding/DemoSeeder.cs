using System.Text.Json;
using System.Text.Json.Nodes;
using BagusErp.Abstractions;
using BagusErp.Crm.Domain;
using BagusErp.Finance.Application;
using BagusErp.Finance.Contracts;
using BagusErp.Finance.Domain;
using BagusErp.Hr.Domain;
using BagusErp.Inventory.Contracts;
using BagusErp.Inventory.Domain;
using BagusErp.Iot;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Documents;
using BagusErp.Kernel.Metadata;
using BagusErp.Kernel.Platform;
using BagusErp.Kernel.Reporting;
using BagusErp.Kernel.Security;
using BagusErp.Manufacturing.Domain;
using BagusErp.Purchasing.Domain;
using BagusErp.Sales.Application;
using BagusErp.Sales.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace BagusErp.Composition.Seeding;

/// <summary>
/// A year of a fictional furniture maker. Every document goes through the real services, so the demo books balance and double as an
/// end-to-end check. The random seed is fixed: two installations started on the same day look the same.
/// </summary>
public sealed class DemoSeeder(ErpDbContext db, ErpContext ctx, EntityService entities, DocumentService documents, ISubledger subledger, IStockQueries stock, PosService pos, DepreciationService depreciation,
    DynamicEntityService designer, ReportEngine reports, DashboardService dashboards, CollaborationService collaboration, ILogger<DemoSeeder> log) : IDataSeeder
{
    public const string Password = "Demo12345!";
    public int Order => 100;
    /// <summary>Monthly volume. Sized so that sales carry a payroll of sixteen people.</summary>
    private const decimal Scale = 4;

    public static readonly (string User, string Name, string Role)[] Users =
    [
        ("admin", "Administrator", "Administrator"), ("direktur", "Ratna Wulandari", "Director"), ("finance", "Hendra Gunawan", "Finance Manager"), ("akuntan", "Siti Rahma", "Accountant"), ("salesmgr", "Bayu Pratama", "Sales Manager"),
        ("sales", "Dewi Lestari", "Sales"), ("purchasing", "Agus Setiawan", "Purchasing"), ("gudang", "Joko Susilo", "Warehouse"), ("produksi", "Rudi Hartono", "Production"), ("hrd", "Maya Anggraini", "HR Manager"), ("kasir", "Putri Ayu", "Cashier"), ("auditor", "Andi Wijaya", "Auditor"), ("pelanggan", "Portal PT Graha Cipta Mandiri", "Customer portal")
    ];

    private readonly Random _random = new(2026);
    private readonly Dictionary<string, Guid> _item = [], _partner = [], _account = [], _warehouse = [];
    private Dictionary<string, User> _users = [];

    private decimal Between(int min, int max) => _random.Next(min, max + 1);
    private T Pick<T>(IReadOnlyList<T> list) => list[_random.Next(list.Count)];

    private void As(string user)
    {
        var u = _users[user];
        (ctx.UserId, ctx.UserName, ctx.DisplayName) = (u.Id, u.UserName, u.DisplayName);
    }

    private async Task<Guid> MasterAsync(string key, object data, CancellationToken ct) => (Guid)(await entities.SaveAsync(key, null, JsonSerializer.SerializeToNode(data, RecordBinder.Json)!.AsObject(), null, ct))["id"]!;

    private async Task CompleteAsync(Document doc, CancellationToken ct, bool post = true)
    {
        await documents.ApplyAsync(doc, DocumentAction.Submit, null, ct);
        while (doc.Status == DocumentStatus.Submitted) await documents.ApplyAsync(doc, DocumentAction.Approve, null, ct);
        if (post) await documents.ApplyAsync(doc, DocumentAction.Post, null, ct);
    }

    private async Task<T> AddAsync<T>(string user, T doc, CancellationToken ct, bool complete = true) where T : Document
    {
        As(user);
        await documents.InsertAsync(doc, ct);
        if (complete) await CompleteAsync(doc, ct);
        return doc;
    }

    private async Task<T> FollowAsync<T>(string user, TradeDocument source, string from, string to, DateOnly date, CancellationToken ct) where T : TradeDocument
    {
        As(user);
        var id = (Guid)(await documents.ConvertAsync(from, source.Id, to, ct))["id"]!;
        var doc = await db.Set<T>().FirstAsync(d => d.Id == id, ct);
        doc.Date = date;
        doc.DueDate = null;
        await documents.UpdateAsync(to, id, [], null, ct);
        await CompleteAsync(doc, ct);
        return doc;
    }

    public async Task SeedDemoAsync(CancellationToken ct)
    {
        var today = ctx.Today;
        var start = new DateOnly(today.Year, today.Month, 1).AddMonths(-11);
        await UsersAsync(ct);
        await MastersAsync(start, ct);
        for (var month = start; month <= today; month = month.AddMonths(1))
        {
            await MonthAsync(month, start, today, ct);
            db.ChangeTracker.Clear();
        }
        await OpenWorkAsync(today, ct);
        await CrmAsync(today, ct);
        await PlatformAsync(today, ct);
        await SecondCompanyAsync(today, ct);
        log.LogInformation("Demo data ready. Sign in as admin, finance, sales, gudang, … with password {Password}", Password);
    }

    private async Task UsersAsync(CancellationToken ct)
    {
        var roles = await db.Set<Role>().ToDictionaryAsync(r => r.Name, r => r.Id, ct);
        var hash = AuthService.Hash(Password);
        foreach (var (user, name, role) in Users)
            if (!await db.Set<User>().AnyAsync(u => u.UserName == user, ct))
                db.Add(new User { UserName = user, DisplayName = name, Email = $"{user}@demo.bagus-erp.example", PasswordHash = hash, RoleIds = [roles[role]], DefaultCompanyId = ctx.CompanyId });
        await db.SaveChangesAsync(ct);
        _users = await db.Set<User>().AsNoTracking().ToDictionaryAsync(u => u.UserName, ct);
    }

    private static readonly (string Code, string Name, string Category, decimal Sell, decimal Buy, bool Made, decimal Reorder, decimal Batch)[] Items =
    [
        ("FG-001", "Meja Kerja Jati 140", "Produk jadi", 3_850_000, 0, true, 8, 10), ("FG-002", "Kursi Kantor Rangka Kayu", "Produk jadi", 1_450_000, 0, true, 15, 20), ("FG-003", "Lemari Arsip 3 Pintu", "Produk jadi", 4_600_000, 0, true, 6, 8),
        ("FG-004", "Rak Buku Minimalis", "Produk jadi", 1_950_000, 0, true, 10, 12), ("FG-005", "Meja Rapat 8 Orang", "Produk jadi", 8_900_000, 0, true, 3, 4),
        ("TG-001", "Lampu Meja LED", "Barang dagang", 285_000, 165_000, false, 30, 60), ("TG-002", "Karpet Kantor 2x3 m", "Barang dagang", 1_250_000, 780_000, false, 10, 20), ("TG-003", "Papan Tulis Kaca", "Barang dagang", 1_650_000, 1_050_000, false, 8, 12),
        ("RM-001", "Kayu Jati Grade A (lembar)", "Bahan baku", 0, 420_000, false, 60, 120), ("RM-002", "Multipleks 18 mm", "Bahan baku", 0, 235_000, false, 60, 100), ("RM-003", "Rangka Besi Kursi", "Bahan baku", 0, 310_000, false, 25, 50),
        ("RM-004", "Busa dan Kain Pelapis (set)", "Bahan baku", 0, 145_000, false, 25, 50), ("RM-005", "Cat dan Pelitur (liter)", "Bahan baku", 0, 95_000, false, 40, 80), ("RM-006", "Set Baut dan Engsel", "Bahan baku", 0, 48_000, false, 80, 150)
    ];

    private async Task MastersAsync(DateOnly start, CancellationToken ct)
    {
        foreach (var a in await db.Set<Account>().AsNoTracking().ToListAsync(ct)) _account[a.Code] = a.Id;
        foreach (var (code, name, city) in new[] { ("JKT", "Kantor Pusat Jakarta", "Jakarta"), ("SBY", "Cabang Surabaya", "Surabaya"), ("BDG", "Cabang Bandung", "Bandung") }) await MasterAsync("branches", new { code, name, city }, ct);
        foreach (var (code, name, city) in new[] { ("WH-JKT", "Gudang Utama Cakung", "Jakarta"), ("WH-SBY", "Gudang Surabaya", "Surabaya"), ("WH-TOKO", "Toko Kemang", "Jakarta") }) _warehouse[code] = await MasterAsync("warehouses", new { code, name, city }, ct);
        var barcode = 899100100000;
        foreach (var i in Items)
            _item[i.Code] = await MasterAsync("items", new { code = i.Code, name = i.Name, category = i.Category, inShop = i.Category == "Barang dagang", uom = i.Code is "RM-005" ? "LTR" : "PCS", barcode = (++barcode).ToString(), salesPrice = i.Sell, purchasePrice = i.Buy > 0 ? i.Buy : Math.Round(i.Sell * 0.55m), taxCode = "PPN", costing = i.Code.StartsWith("TG") ? "Fifo" : "Average", isManufactured = i.Made, reorderPoint = i.Reorder, reorderQty = i.Batch, leadTimeDays = i.Made ? 7 : 14 }, ct);
        foreach (var (code, name, price) in new[] { ("SV-001", "Jasa Pemasangan", 250_000m), ("SV-002", "Desain Interior (per ruang)", 3_500_000m) })
            _item[code] = await MasterAsync("items", new { code, name, type = "Service", category = "Jasa", uom = "JOB", salesPrice = price, taxCode = "PPN" }, ct);

        string[] customers = ["PT Graha Cipta Mandiri|Jakarta", "PT Sentosa Abadi Teknologi|Jakarta", "CV Mitra Karya|Bandung", "PT Nusantara Properti|Surabaya", "Universitas Harapan Bangsa|Yogyakarta", "PT Bank Artha Raya|Jakarta", "Hotel Puri Melati|Denpasar", "PT Logistik Cepat|Semarang", "Klinik Sehat Keluarga|Bandung", "PT Kreasi Digital Nusantara|Jakarta", "CV Sumber Rejeki|Malang", "PT Energi Hijau Lestari|Balikpapan"];
        for (var i = 0; i < customers.Length; i++)
        {
            var p = customers[i].Split('|');
            var code = $"C-{i + 1:000}";
            _partner[code] = await MasterAsync("partners", new { code, name = p[0], city = p[1], isCustomer = true, taxId = $"00123456780{i + 1:00}000", address = $"Jl. Contoh No. {i * 7 + 3}, {p[1]}", email = $"pembelian{i + 1}@pelanggan.example", phone = $"021-5550{i + 100}", paymentTermDays = i % 3 == 0 ? 14 : 30, creditLimit = i == 10 ? 60_000_000m : 1_500_000_000m }, ct);
        }
        // The portal user sees the first customer.
        if (await db.Set<User>().FirstOrDefaultAsync(u => u.UserName == "pelanggan", ct) is { } portal) { portal.PartnerId = _partner["C-001"]; await db.SaveChangesAsync(ct); }
        string[] vendors = ["PT Kayu Jati Perkasa|Blora", "CV Logam Jaya|Tangerang", "PT Kimia Warna Indonesia|Bekasi", "PT Cahaya Elektrik|Jakarta", "Toko Karpet Sentral|Bandung"];
        for (var i = 0; i < vendors.Length; i++)
        {
            var p = vendors[i].Split('|');
            var code = $"V-{i + 1:000}";
            _partner[code] = await MasterAsync("partners", new { code, name = p[0], city = p[1], isCustomer = false, isVendor = true, taxId = $"00198765430{i + 1:00}000", address = $"Kawasan Industri Blok {(char)('A' + i)}, {p[1]}", email = $"sales{i + 1}@pemasok.example", phone = $"021-7770{i + 100}", paymentTermDays = 30 }, ct);
        }
        await MasterAsync("sales-people", new { code = "SP-01", name = "Sari Wulandari", userName = "sales", ratePct = 1.5m, basis = "Paid" }, ct);
        await MasterAsync("price-lists", new { code = "PL-PROYEK", name = "Harga proyek", validFrom = start, lines = new[] { new { itemId = _item["FG-001"], minQty = 5, price = 3_600_000m }, new { itemId = _item["FG-002"], minQty = 10, price = 1_325_000m }, new { itemId = _item["FG-004"], minQty = 5, price = 1_800_000m } } }, ct);

        Guid cutting = await MasterAsync("work-centers", new { code = "WC-01", name = "Pemotongan", hourlyRate = 85_000m, hoursPerDay = 16 }, ct), assembly = await MasterAsync("work-centers", new { code = "WC-02", name = "Perakitan", hourlyRate = 65_000m, hoursPerDay = 24 }, ct), finishing = await MasterAsync("work-centers", new { code = "WC-03", name = "Finishing", hourlyRate = 70_000m, hoursPerDay = 16 }, ct);
        var routing = await MasterAsync("routings", new { code = "RT-KAYU", name = "Rute furnitur kayu", lines = new object[] { new { operation = "Potong dan serut", workCenterId = cutting, setupHours = 1, hoursPerUnit = 0.75m }, new { operation = "Rakit", workCenterId = assembly, setupHours = 0.5m, hoursPerUnit = 1.5m }, new { operation = "Amplas dan pelitur", workCenterId = finishing, setupHours = 0.5m, hoursPerUnit = 1m } } }, ct);
        async Task Recipe(string item, bool inspect, params (string Item, decimal Qty)[] materials) => await MasterAsync("boms", new { code = "BOM-" + item, name = Items.First(i => i.Code == item).Name, itemId = _item[item], routingId = routing, requireInspection = inspect, lines = materials.Select(m => new { itemId = _item[m.Item], qty = m.Qty, scrapPct = m.Item is "RM-001" or "RM-002" ? 5 : 0 }) }, ct);
        await Recipe("FG-001", false, ("RM-001", 3), ("RM-005", 0.8m), ("RM-006", 2));
        await Recipe("FG-002", false, ("RM-003", 1), ("RM-004", 1), ("RM-005", 0.2m), ("RM-006", 1));
        await Recipe("FG-003", false, ("RM-002", 5), ("RM-001", 1), ("RM-005", 1), ("RM-006", 4));
        await Recipe("FG-004", false, ("RM-002", 3), ("RM-005", 0.5m), ("RM-006", 2));
        await Recipe("FG-005", true, ("RM-001", 7), ("RM-002", 2), ("RM-005", 1.5m), ("RM-006", 4));

        var departments = new Dictionary<string, Guid>();
        foreach (var (code, name) in new[] { ("DIR", "Direksi"), ("FIN", "Keuangan"), ("SAL", "Penjualan"), ("PRD", "Produksi"), ("LOG", "Gudang dan logistik"), ("HRD", "SDM dan umum") }) departments[code] = await MasterAsync("departments", new { code, name }, ct);
        string[] staff = ["Ratna Wulandari|DIR|Direktur|K/2|45000000|5000000", "Hendra Gunawan|FIN|Manajer keuangan|K/1|22000000|2500000", "Siti Rahma|FIN|Akuntan|TK/0|9500000|1000000", "Bayu Pratama|SAL|Manajer penjualan|K/0|20000000|2500000", "Dewi Lestari|SAL|Staf penjualan|TK/0|7500000|1500000", "Fajar Nugroho|SAL|Staf penjualan|TK/1|7200000|1500000",
            "Agus Setiawan|LOG|Staf pembelian|K/1|8000000|1000000", "Joko Susilo|LOG|Kepala gudang|K/3|8500000|1200000", "Slamet Riyadi|LOG|Staf gudang|K/2|5900000|600000", "Rudi Hartono|PRD|Kepala produksi|K/2|12500000|1500000", "Wahyu Hidayat|PRD|Operator mesin|TK/0|6200000|700000", "Eko Prasetyo|PRD|Tukang kayu|K/1|6500000|800000", "Dian Kurnia|PRD|Operator finishing|TK/0|6000000|700000", "Tono Sutrisno|PRD|Perakit|K/0|6000000|700000",
            "Maya Anggraini|HRD|Manajer SDM|TK/0|15000000|1500000", "Putri Ayu|SAL|Kasir|TK/0|5500000|500000"];
        for (var i = 0; i < staff.Length; i++)
        {
            var p = staff[i].Split('|');
            await MasterAsync("employees", new { code = $"E-{i + 1:000}", name = p[0], userName = Users.FirstOrDefault(u => u.Name == p[0]).User, departmentId = departments[p[1]], position = p[2], taxStatus = p[3], baseSalary = decimal.Parse(p[4]), allowance = decimal.Parse(p[5]), joinedOn = start.AddYears(-1 - i % 5).AddDays(i * 11), nationalId = $"31740000000000{i + 1:00}", bankAccount = $"00000{i + 1:000}", email = $"karyawan{i + 1}@demo.bagus-erp.example" }, ct);
        }
        foreach (var (code, name, cost, life, asset, accumulated) in new[] { ("FA-001", "Mesin CNC router", 480_000_000m, 96, "1510", "1511"), ("FA-002", "Kompresor dan spray booth", 96_000_000m, 60, "1510", "1511"), ("FA-003", "Truk box", 385_000_000m, 96, "1520", "1521") })
            await MasterAsync("fixed-assets", new { code, name, acquiredOn = start, cost, salvage = cost * 0.1m, lifeMonths = life, assetAccountId = _account[asset], accumulatedAccountId = _account[accumulated], expenseAccountId = _account["6310"] }, ct);
        foreach (var (account, amount) in new[] { ("4110", 5_200_000_000m), ("6110", 2_700_000_000m), ("6210", 300_000_000m), ("6220", 120_000_000m), ("6230", 180_000_000m), ("6240", 90_000_000m) })
            await MasterAsync("budgets", new { code = $"B-{account}", name = $"Anggaran {account}", accountId = _account[account], year = ctx.Today.Year, amount }, ct);

        string[] rack = ["FG-001", "FG-002", "FG-003", "FG-004", "FG-005", "TG-001", "TG-002", "TG-003", "RM-001", "RM-002", "RM-003", "RM-004", "RM-005", "RM-006"];
        for (int x = 0, n = 0; x < 6; x++) for (var z = 0; z < 5; z++) for (var y = 0; y < 3; y++, n++)
            await MasterAsync("bins", new { code = $"{(char)('A' + x)}-{z + 1:00}-{y + 1}", name = $"Rak {(char)('A' + x)}{z + 1} tingkat {y + 1}", warehouseId = _warehouse["WH-JKT"], itemId = n % 11 == 10 ? (Guid?)null : _item[rack[(x * 5 + z) % rack.Length]], x, y, z, capacity = rack[(x * 5 + z) % rack.Length].StartsWith("RM") ? 190 : 34 }, ct);

        await JournalAsync("finance", start, "Setoran modal", ct, ("1120", 3_500_000_000), ("3110", -3_500_000_000));
        await JournalAsync("finance", start, "Pencairan pinjaman bank", ct, ("1120", 1_000_000_000), ("2510", -1_000_000_000));
        await JournalAsync("finance", start, "Pembelian aset tetap", ct, ("1510", 576_000_000), ("1520", 385_000_000), ("1120", -961_000_000));
        await JournalAsync("finance", start, "Pengisian kas kecil", ct, ("1110", 25_000_000), ("1120", -25_000_000));
    }

    private Task<JournalEntry> JournalAsync(string user, DateOnly date, string description, CancellationToken ct, params (string Account, decimal Amount)[] lines) =>
        AddAsync(user, new JournalEntry { Date = date, Description = description, Lines = [.. lines.Select(l => new JournalLine { AccountId = _account[l.Account], Debit = Math.Max(l.Amount, 0), Credit = Math.Max(-l.Amount, 0) })] }, ct);

    private static TradeLine Line(Guid item, decimal qty, decimal price = 0, decimal discount = 0) => new() { ItemId = item, Qty = qty, UnitPrice = price, DiscountPct = discount };

    private async Task MonthAsync(DateOnly month, DateOnly start, DateOnly today, CancellationToken ct)
    {
        var end = month.AddMonths(1).AddDays(-1) is var last && last > today ? today : last;
        DateOnly Day(int d) => month.AddDays(d - 1) is var x && x > end ? end : x;
        var n = (month.Year - start.Year) * 12 + month.Month - start.Month;
        var growth = 1m + n * 0.035m;
        var main = _warehouse["WH-JKT"];

        // Buy: raw material and trade goods
        (string Vendor, (string Item, decimal Qty)[] Lines)[] purchases =
        [
            ("V-001", [("RM-001", 106), ("RM-002", 92)]), ("V-002", [("RM-003", 24), ("RM-006", 130)]), ("V-003", [("RM-005", 48), ("RM-004", 24)]), ("V-004", [("TG-001", 40)]), ("V-005", [("TG-002", 18), ("TG-003", 20)])
        ];
        for (var i = 0; i < purchases.Length; i++)
        {
            var (vendor, lines) = purchases[i];
            var ordered = Day(1 + i);
            var po = await AddAsync("purchasing", new PurchaseOrder
            {
                Date = ordered, DueDate = ordered.AddDays(7), PartnerId = _partner[vendor], WarehouseId = main,
                Lines = [.. lines.Select(l => Line(_item[l.Item], Math.Ceiling(l.Qty * Scale * growth * (n == 0 ? 1.5m : 1m)), Math.Round(Items.First(x => x.Code == l.Item).Buy * (1 + (_random.Next(-3, 5) + n * 0.4m) / 100), 0)))]
            }, ct);
            var gr = await FollowAsync<GoodsReceipt>("gudang", po, "purchase-orders", "goods-receipts", Day(3 + i + _random.Next(0, 7)), ct);
            await FollowAsync<PurchaseInvoice>("akuntan", gr, "goods-receipts", "purchase-invoices", gr.Date, ct);
        }

        // Make
        foreach (var (item, qty) in new[] { ("FG-001", 13m), ("FG-002", 20m), ("FG-003", 8m), ("FG-004", 12m), ("FG-005", 4m) })
        {
            var bom = await db.Set<Bom>().Where(b => b.Code == "BOM-" + item).Select(b => b.Id).FirstAsync(ct);
            var date = Day(_random.Next(13, 19));
            var wo = await AddAsync("produksi", new WorkOrder { Date = date, BomId = bom, Qty = Math.Ceiling(qty * Scale * growth), WarehouseId = main, PlannedStart = Day(12), PlannedEnd = date }, ct, false);
            if (item == "FG-005") await AddAsync("produksi", new Inspection { Date = date, WorkOrderId = wo.Id, SampleSize = 3, Defects = n == 4 ? 1 : 0, Allowed = 1 }, ct);
            await TryAsync(async () => await CompleteAsync(wo, ct));
        }

        // Sell
        string[] goods = ["FG-001", "FG-002", "FG-002", "FG-003", "FG-004", "FG-004", "FG-005", "TG-001", "TG-001", "TG-002", "TG-003"];
        var orders = (int)(13 * growth);
        for (var i = 0; i < orders; i++)
        {
            var customer = $"C-{(_random.Next(10) < 5 ? _random.Next(1, 6) : _random.Next(1, 13)):000}";
            var date = Day(1 + i * 26 / orders + _random.Next(0, 3));
            var lines = Enumerable.Range(0, _random.Next(1, 4)).Select(_ => Pick(goods)).Distinct().Select(g => Line(_item[g], Scale * (g is "FG-005" ? Between(1, 2) : g.StartsWith("TG") ? Between(2, 9) : Between(1, 6)), 0, _random.Next(5) == 0 ? 5 : 0)).ToList();
            if (_random.Next(4) == 0) lines.Add(Line(_item["SV-001"], Between(1, 4)));
            if (_random.Next(9) == 0) lines.Add(Line(_item["SV-002"], 1));
            await TryAsync(async () =>
            {
                var order = new SalesOrder { Date = date, DueDate = date.AddDays(7), PartnerId = _partner[customer], WarehouseId = main, Lines = lines };
                if (i % 6 == 0)
                {
                    var quote = await AddAsync("sales", new Quotation { Date = date, PartnerId = order.PartnerId, WarehouseId = main, Lines = lines }, ct);
                    order = await FollowAsync<SalesOrder>("sales", quote, "quotations", "sales-orders", date, ct);
                }
                else await AddAsync("sales", order, ct);
                if (month.AddMonths(1) > today && i >= orders - 3) return; // leave a few orders open
                var delivery = await FollowAsync<Delivery>("gudang", order, "sales-orders", "deliveries", Day(date.Day + _random.Next(1, 5)), ct);
                await FollowAsync<SalesInvoice>("akuntan", delivery, "deliveries", "sales-invoices", delivery.Date, ct);
            });
            db.ChangeTracker.Clear();
        }
        for (var i = 0; i < 4; i++)
            await TryAsync(async () =>
            {
                As("kasir");
                await pos.CheckoutAsync(new PosSale(main, _account["1110"], [new(_item["TG-001"], Between(1, 2))], 5_000_000), ct);
            });

        await SettleAsync(end, ct);
        await JournalAsync("akuntan", Day(2), "Sewa kantor dan toko", ct, ("6210", 25_000_000), ("1120", -25_000_000));
        var power = Between(82, 110) * 100_000;
        await JournalAsync("akuntan", Day(20), "Listrik, air dan internet", ct, ("6220", power), ("1120", -power));
        var ads = Between(90, 190) * 100_000;
        await JournalAsync("akuntan", Day(15), "Iklan digital dan pameran", ct, ("6230", ads), ("1120", -ads));
        if (end == month.AddMonths(1).AddDays(-1))
        {
            var payroll = await AddAsync("hrd", new PayrollRun { Date = end, Year = month.Year, Month = month.Month }, ct);
            await JournalAsync("finance", end, $"Transfer gaji {month:MM/yyyy}", ct, ("2310", payroll.Net), ("1120", -payroll.Net));
            await depreciation.RunAsync(month.Year, month.Month, ct);
        }
    }

    private async Task TryAsync(Func<Task> work)
    {
        try { await work(); }
        catch (BusinessRuleException e) { log.LogDebug("Demo step skipped: {Message}", e.Message); db.ChangeTracker.Clear(); }
    }

    /// <summary>Pays what is due, with a few customers paying late.</summary>
    private async Task SettleAsync(DateOnly end, CancellationToken ct)
    {
        foreach (var i in await db.Set<OpenItem>().AsNoTracking().Where(i => i.Active && i.DueDate <= end).OrderBy(i => i.Id).ToListAsync(ct))
        {
            var receive = i.Kind == OpenItemKind.Receivable;
            if (receive && _random.Next(100) < 28) continue;
            var date = i.DueDate.AddDays(_random.Next(0, 6)) is var d && d > end ? end : d;
            await AddAsync("akuntan", new Payment
            {
                Date = date, Direction = receive ? PaymentDirection.Receive : PaymentDirection.Pay, PartnerId = i.PartnerId, AccountId = _account["1120"], Amount = i.Amount - i.Paid, Reference = i.Code,
                Lines = [new PaymentLine { LineNo = 1, OpenItemId = i.Id, Amount = i.Amount - i.Paid }]
            }, ct);
            db.ChangeTracker.Clear();
        }
    }

    /// <summary>Documents waiting for someone, so every role has something to do after signing in.</summary>
    private async Task OpenWorkAsync(DateOnly today, CancellationToken ct)
    {
        var main = _warehouse["WH-JKT"];
        ctx.IsSystem = true;
        var big = await AddAsync("sales", new SalesOrder { Date = today, DueDate = today.AddDays(14), PartnerId = _partner["C-006"], WarehouseId = main, Lines = [Line(_item["FG-001"], 24), Line(_item["FG-005"], 3), Line(_item["SV-001"], 10)] }, ct, false);
        await documents.ApplyAsync(big, DocumentAction.Submit, null, ct);
        await collaboration.CommentAsync("sales-orders", big.Id, "Pelanggan minta pengiriman bertahap, minggu pertama 10 meja dulu.", ct);
        var po = await AddAsync("purchasing", new PurchaseOrder { Date = today, DueDate = today.AddDays(10), PartnerId = _partner["V-001"], WarehouseId = main, Lines = [Line(_item["RM-001"], 220)] }, ct, false);
        await documents.ApplyAsync(po, DocumentAction.Submit, null, ct);
        var journal = await AddAsync("akuntan", new JournalEntry { Date = today, Description = "Beban perjalanan dinas", Lines = [new() { AccountId = _account["6240"], Debit = 3_750_000 }, new() { AccountId = _account["1110"], Credit = 3_750_000 }] }, ct, false);
        await documents.ApplyAsync(journal, DocumentAction.Submit, null, ct);
        await AddAsync("finance", new CommissionRun { Date = today, Until = new DateOnly(today.Year, today.Month, 1).AddDays(-1) }, ct, false);
        await AddAsync("sales", new Quotation { Date = today, PartnerId = _partner["C-007"], WarehouseId = main, Lines = [Line(_item["FG-004"], 12), Line(_item["TG-002"], 6)] }, ct, false);
        await AddAsync("gudang", new PurchaseRequisition { Date = today, NeededBy = today.AddDays(12), Purpose = "Isi ulang stok toko", Lines = [new() { ItemId = _item["TG-001"], Qty = 60 }, new() { ItemId = _item["TG-003"], Qty = 12 }] }, ct);
        await TryAsync(async () => await AddAsync("gudang", new StockTransfer { Date = today, FromWarehouseId = main, ToWarehouseId = _warehouse["WH-TOKO"], Lines = [new() { ItemId = _item["TG-001"], Qty = 8 }, new() { ItemId = _item["FG-002"], Qty = 2 }] }, ct));
        var bom = await db.Set<Bom>().Where(b => b.Code == "BOM-FG-003").Select(b => b.Id).FirstAsync(ct);
        await CompleteAsync(await AddAsync("produksi", new WorkOrder { Date = today, BomId = bom, Qty = 6, WarehouseId = main, PlannedStart = today, PlannedEnd = today.AddDays(5) }, ct, false), ct, false);

        var level = (await stock.LevelsAsync(main, ct)).First(l => l.Code == "RM-006");
        await AddAsync("gudang", new StockCount { Date = today, WarehouseId = main, Lines = [new() { ItemId = level.ItemId, CountedQty = Math.Max(0, level.Qty - 4) }] }, ct);

        var staff = await db.Set<Employee>().AsNoTracking().OrderBy(e => e.Code).ToListAsync(ct);
        for (int back = 14; back > 0; back--)
        {
            var date = today.AddDays(-back);
            if (date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) continue;
            await AddAsync("hrd", new AttendanceSheet { Date = date, Lines = [.. staff.Select(e => new AttendanceLine { EmployeeId = e.Id, Attendance = _random.Next(20) switch { 0 => AttendanceStatus.Sick, 1 or 2 => AttendanceStatus.Late, _ => AttendanceStatus.Present }, Overtime = e.Code is "E-011" or "E-012" or "E-013" ? _random.Next(0, 3) : 0 })] }, ct);
        }
        var leave = await AddAsync("hrd", new LeaveRequest { Date = today, EmployeeId = staff[4].Id, From = NextMonday(today).AddDays(7), To = NextMonday(today).AddDays(9), Notes = "Acara keluarga" }, ct, false);
        await documents.ApplyAsync(leave, DocumentAction.Submit, null, ct);
        await AddAsync("hrd", new LeaveRequest { Date = today, EmployeeId = staff[10].Id, From = NextMonday(today), To = NextMonday(today).AddDays(1) }, ct);

        // A bank statement with one line the books do not know yet
        var bank = _account["1120"];
        var recent = await db.Set<JournalEntry>().AsNoTracking().Where(j => j.PostedAt != null && j.Lines.Any(l => l.AccountId == bank)).OrderByDescending(j => j.Date).Take(6).ToListAsync(ct);
        await AddAsync("akuntan", new BankStatement { Date = today, AccountId = bank, Lines = [.. recent.Select(j => new BankStatementLine { Date = j.Date, Description = j.Description, Amount = j.Lines.Where(l => l.AccountId == bank).Sum(l => l.Debit - l.Credit) }), new BankStatementLine { Date = today, Description = "Biaya administrasi bank", Amount = -15_000 }] }, ct, false);
        _ = subledger;
    }

    private static DateOnly NextMonday(DateOnly d) => d.AddDays(((int)DayOfWeek.Monday - (int)d.DayOfWeek + 7) % 7 is var n && n == 0 ? 7 : n);

    private async Task CrmAsync(DateOnly today, CancellationToken ct)
    {
        As("salesmgr");
        string[] leads = ["Furnitur kantor cabang baru|PT Asuransi Sejahtera|New|185000000", "Ruang kelas lantai 3|SMA Cendekia|New|92000000", "Renovasi lobi|Hotel Puri Melati|Qualified|260000000", "Co-working space Dago|CV Ruang Kolaborasi|Qualified|148000000", "Kursi auditorium|Universitas Harapan Bangsa|Proposal|415000000", "Paket meja rapat|PT Energi Hijau Lestari|Proposal|97000000", "Interior kafe|Kopi Senja|Negotiation|76000000",
            "Kontrak tahunan furnitur|PT Bank Artha Raya|Negotiation|880000000", "Ruang direksi|PT Logistik Cepat|Won|134000000", "Rak arsip|Klinik Sehat Keluarga|Won|58000000", "Meja resepsionis|PT Mandala Prima|Lost|45000000"];
        foreach (var l in leads)
        {
            var p = l.Split('|');
            await MasterAsync("leads", new { name = p[0], companyName = p[1], stage = p[2], amount = decimal.Parse(p[3]), probability = p[2] switch { "New" => 10, "Qualified" => 30, "Proposal" => 50, "Negotiation" => 75, "Won" => 100, _ => 0 }, expectedClose = today.AddDays(_random.Next(5, 75)), source = Pick(["Pameran", "Situs web", "Referensi", "Telepon"]) }, ct);
        }
        foreach (var (name, status, priority, customer) in new[] { ("Engsel lemari longgar", "Open", "High", "C-001"), ("Permintaan faktur pajak ulang", "InProgress", "Normal", "C-006"), ("Jadwal pemasangan ulang", "Waiting", "Normal", "C-004"), ("Warna meja tidak sesuai", "Open", "Urgent", "C-010"), ("Tanya garansi kursi", "Closed", "Low", "C-003"), ("Unit kurang satu", "Closed", "High", "C-002") })
            await MasterAsync("tickets", new { name, status, priority, partnerId = _partner[customer] }, ct);
        foreach (var (name, customer, offset, tasks) in new[] { ("Penataan kantor Graha Cipta", "C-001", -30, new[] { "Survei lokasi", "Desain tata letak", "Produksi", "Pengiriman", "Pemasangan" }), ("Perpustakaan kampus", "C-005", -12, ["Pengukuran", "Gambar kerja", "Produksi rak", "Pemasangan"]), ("Pindah gudang Surabaya", "C-004", 4, ["Rencana", "Pemindahan stok", "Uji coba"]) })
        {
            var id = await MasterAsync("projects", new { name, partnerId = _partner[customer], start = today.AddDays(offset), end = today.AddDays(offset + tasks.Length * 9), budget = Between(8, 25) * 10_000_000, hourlyRate = 275_000m, taxCode = "PPN" }, ct);
            for (var i = 0; i < tasks.Length; i++)
            {
                DateOnly from = today.AddDays(offset + i * 8), to = from.AddDays(9);
                await MasterAsync("project-tasks", new { name = tasks[i], projectId = id, start = from, end = to, state = to < today ? "Done" : from <= today ? "Doing" : "Todo" }, ct);
            }
            if (offset < 0) await AddAsync("salesmgr", new Timesheet { Date = today, ProjectId = id, Lines = [new() { Date = today.AddDays(-3), Description = "Koordinasi lapangan", Hours = 4 }, new() { Date = today.AddDays(-2), Description = "Revisi gambar", Hours = 6 }] }, ct);
        }
    }

    private async Task PlatformAsync(DateOnly today, CancellationToken ct)
    {
        As("admin");
        await MasterAsync("workflows", new
        {
            name = "Beri tahu penjualan tentang pesanan besar", trigger = "Event", eventPattern = "sales-orders.approved", condition = "total > 100000000",
            steps = """[{"kind":"Function","name":"saldo","target":"finance-partner-balance","input":{"partnerId":"{partnerId}"}},{"kind":"Notify","target":"role:Sales Manager","input":{"title":"Pesanan {docNo} senilai {total}. Piutang lewat jatuh tempo: {saldo_receivableOverdue}"}}]"""
        }, ct);
        await MasterAsync("workflows", new
        {
            name = "Ingatkan pesanan yang belum dikirim", trigger = "Schedule", frequency = "Daily", hour = 8, source = "sales-orders", filter = "status=Approved", condition = "days(date, today()) > 14",
            steps = """[{"kind":"Notify","target":"role:Warehouse","input":{"title":"Pesanan {docNo} sudah disetujui lebih dari 14 hari"}}]"""
        }, ct);
        As("admin");
        foreach (var (code, name, location, rule, baseline, unit) in new[] { ("DRY-01", "Oven pengering kayu", "Pabrik", "temperature > 75 or humidity > 60", 62.0, "t"), ("HUM-01", "Kelembapan gudang bahan", "WH-JKT", "humidity > 70", 55.0, "h"), ("CNC-01", "Getaran mesin CNC", "Pabrik", "vibration > 8", 4.2, "v") })
        {
            var id = await MasterAsync("devices", new { code, name, location, alarmRule = rule }, ct);
            for (var i = 60; i > 0; i--)
            {
                var wave = Math.Round(baseline + Math.Sin(i / 6.0) * baseline * 0.06 + _random.NextDouble() * baseline * 0.04, 1);
                db.Add(new Reading { TenantId = ctx.TenantId, DeviceId = id, At = DateTime.UtcNow.AddMinutes(-i * 5), Data = unit switch { "t" => $$"""{"temperature":{{J(wave)}},"humidity":{{J(Math.Round(38 + wave / 10, 1))}}}""", "h" => $$"""{"humidity":{{J(wave)}},"temperature":{{J(Math.Round(27 + wave / 40, 1))}}}""", _ => $$"""{"vibration":{{J(wave)}},"rpm":{{_random.Next(11800, 12200)}}}""" } });
            }
        }
        await db.SaveChangesAsync(ct);
        static string J(double v) => v.ToString(System.Globalization.CultureInfo.InvariantCulture);

        await designer.AddCustomFieldAsync("partners", new DynamicField("segmen", "Segmen", FieldKind.Choice, false, ["Korporasi", "UMKM", "Pendidikan", "Perhotelan"]), ct);
        await designer.SaveDefinitionAsync("vehicle-logs", "Log kendaraan",
            [new("plate", "Nomor polisi", FieldKind.Text, true), new("date", "Tanggal", FieldKind.Date, true), new("startKm", "KM awal", FieldKind.Integer, true), new("endKm", "KM akhir", FieldKind.Integer, true), new("fuel", "BBM (liter)", FieldKind.Decimal), new("distance", "Jarak (km)", FieldKind.Decimal, Formula: "endKm - startKm")],
            "endKm >= startKm", "KM akhir harus lebih besar dari KM awal.", ct);
        var km = 48_200;
        for (var i = 5; i > 0; i--) { var next = km + _random.Next(60, 240); await designer.SaveAsync("vehicle-logs", null, new JsonObject { ["plate"] = "B 1234 XYZ", ["date"] = today.AddDays(-i).ToString("yyyy-MM-dd"), ["startKm"] = km, ["endKm"] = next, ["fuel"] = Between(12, 35) }, ct); km = next; }

        var byCustomer = await reports.SaveAsync(null, "Penjualan per pelanggan", new("sales-invoices", [], [new("status", "=", "Posted")], ["partnerId"], [new("total", "sum", "Total")], [], "sum_total", true), ct);
        var byItem = await reports.SaveAsync(null, "Kuantitas terjual per barang", new("sales-invoices.lines", [], [new("status", "=", "Posted")], ["itemId"], [new("qty", "sum", "Qty")], [], "sum_qty", true), ct);
        var leads = await reports.SaveAsync(null, "Prospek per sumber", new("leads", [], [], ["source"], [new("amount", "sum", "Nilai"), new("amount", "count", "Jumlah")], [], "sum_amount", true), ct);
        await dashboards.SaveAsync(null, "Tim penjualan", [new(byCustomer, "Penjualan per pelanggan", ChartKind.Bar), new(byItem, "Kuantitas per barang", ChartKind.Column), new(leads, "Prospek per sumber", ChartKind.Pie)], ct);
    }

    private async Task SecondCompanyAsync(DateOnly today, CancellationToken ct)
    {
        As("admin");
        var first = ctx.CompanyId;
        ctx.CompanyId = await MasterAsync("companies", new { code = "BKR", name = "PT Bagus Kopi Retail", currency = "IDR", city = "Bandung", taxId = "0012345678999000", address = "Jl. Dago No. 10, Bandung" }, ct);
        db.ChangeTracker.Clear();
        await MasterAsync("warehouses", new { code = "WH-BDG", name = "Gudang Bandung", city = "Bandung" }, ct);
        await JournalAsync("admin", today.AddDays(-20), "Setoran modal", ct, ("1121", 250_000_000), ("3110", -250_000_000));
        await AddAsync("admin", new SalesInvoice { Date = today.AddDays(-5), PartnerId = _partner["C-007"], Lines = [Line(_item["SV-002"], 2)] }, ct);
        ctx.CompanyId = first;
        db.ChangeTracker.Clear();
    }
}
