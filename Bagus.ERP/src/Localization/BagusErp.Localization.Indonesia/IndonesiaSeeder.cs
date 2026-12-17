using System.Globalization;
using System.Text.Json.Nodes;
using BagusErp.Abstractions;
using BagusErp.Finance.Contracts;
using BagusErp.Kernel.Documents;

namespace BagusErp.Localization.Indonesia;

/// <summary>Chart of accounts, tax rules and PPh 21 tables. Starting values only: have them verified before production use.</summary>
public sealed class IndonesiaSeeder(EntityService entities) : IDataSeeder
{
    public int Order => 10;

    private static readonly string[] Accounts =
    [
        "1110|Kas|Asset|cash||cash", "1120|Bank BCA|Asset|bank||cash", "1121|Bank Mandiri|Asset|||cash", "1210|Piutang usaha|Asset|receivable", "1240|Uang muka karyawan|Asset|employee-advance", "1250|Piutang pinjaman karyawan|Asset|employee-loan", "1220|Uang muka pembelian|Asset|vendor-advance",
        "1310|Persediaan|Asset|inventory", "1320|Barang dalam proses|Asset|wip", "1410|PPN masukan|Asset|vat-in", "1420|PPh dibayar di muka|Asset|wht-prepaid", "1430|Biaya dibayar di muka|Asset|prepaid-expense",
        "1510|Peralatan dan mesin|Asset||Investing", "1511|Akumulasi penyusutan peralatan|Asset||Investing", "1520|Kendaraan|Asset||Investing", "1521|Akumulasi penyusutan kendaraan|Asset||Investing",
        "2110|Utang usaha|Liability|payable", "2120|Barang diterima belum difaktur|Liability|grni", "2130|Uang muka pelanggan|Liability|customer-advance", "2210|PPN keluaran|Liability|vat-out",
        "2220|Utang PPh 21|Liability|pph21-payable", "2230|Utang PPh 23|Liability|wht-payable", "2240|Utang PPnBM|Liability|luxury-tax-payable", "2340|Utang komisi penjualan|Liability|commission-payable", "2350|Utang kepada karyawan|Liability|employee-payable", "2410|Pendapatan diterima di muka|Liability|deferred-revenue", "2310|Utang gaji|Liability|salary-payable", "2320|Utang BPJS|Liability|bpjs-payable", "2510|Pinjaman bank|Liability|loan-payable|Financing",
        "3110|Modal disetor|Equity||Financing", "3210|Saldo laba|Equity|retained-earnings|Financing",
        "4110|Penjualan barang|Revenue|sales", "4120|Pendapatan jasa|Revenue|service-revenue",
        "5110|Harga pokok penjualan|Expense|cogs", "5120|Selisih harga pembelian|Expense|price-variance", "5130|Selisih persediaan|Expense|stock-adjustment", "5140|Biaya konversi dibebankan|Expense|overhead-absorbed",
        "6110|Beban gaji|Expense|salary-expense", "6120|Beban BPJS|Expense|bpjs-expense", "6210|Beban sewa|Expense", "6220|Beban listrik dan air|Expense", "6230|Beban pemasaran|Expense",
        "6235|Beban komisi penjualan|Expense|commission-expense", "6240|Beban operasional lain|Expense|expense", "6250|Selisih kas|Expense|cash-over-short", "6310|Beban penyusutan|Expense", "7110|Selisih kurs|Expense|fx", "7210|Beban bunga|Expense|interest-expense", "7120|Selisih kurs belum direalisasi|Expense|fx-unrealised"
    ];

    // Upper bound:rate. PP 58/2023, monthly average effective rates.
    private const string TerA = "5.4:0 5.65:0.25 5.95:0.5 6.3:0.75 6.75:1 7.5:1.25 8.55:1.5 9.65:1.75 10.05:2 10.35:2.25 10.7:2.5 11.05:3 11.6:3.5 12.5:4 13.75:5 15.1:6 16.95:7 19.75:8 24.15:9 26.45:10 28:11 30.05:12 32.4:13 35.4:14 39.1:15 43.85:16 47.8:17 51.4:18 56.3:19 62.2:20 68.6:21 77.5:22 89:23 103:24 125:25 157:26 206:27 337:28 454:29 550:30 695:31 910:32 1400:33 *:34";
    private const string TerB = "6.2:0 6.5:0.25 6.85:0.5 7.3:0.75 9.2:1 10.75:1.5 11.25:2 11.6:2.5 12.6:3 13.6:4 14.95:5 16.4:6 18.45:7 21.85:8 26:9 27.7:10 29.35:11 31.45:12 33.95:13 37.1:14 41.1:15 45.8:16 49.5:17 53.8:18 58.5:19 64:20 71:21 80:22 93:23 109:24 129:25 163:26 211:27 374:28 459:29 555:30 704:31 957:32 1405:33 *:34";
    private const string TerC = "6.6:0 6.95:0.25 7.35:0.5 7.8:0.75 8.85:1 9.8:1.25 10.95:1.5 11.2:1.75 12.05:2 12.95:3 14.15:4 15.55:5 17.05:6 19.5:7 22.7:8 26.6:9 28.1:10 30.1:11 32.6:12 35.4:13 38.9:14 43:15 47.4:16 51.2:17 55.8:18 60.4:19 66.7:20 74.5:21 83.2:22 95.6:23 110:24 134:25 169:26 221:27 390:28 463:29 561:30 709:31 965:32 1419:33 *:34";
    private const string Article17 = "60:5 250:15 500:25 5000:30 *:35";

    public static List<TaxBracket> Parse(string table) => [.. table.Split(' ').Select(x => x.Split(':')).Select(x =>
        new TaxBracket(x[0] == "*" ? null : decimal.Parse(x[0], CultureInfo.InvariantCulture) * 1_000_000, decimal.Parse(x[1], CultureInfo.InvariantCulture)))];

    public static readonly IReadOnlyDictionary<string, List<TaxBracket>> Tables = new Dictionary<string, List<TaxBracket>> { ["TER-A"] = Parse(TerA), ["TER-B"] = Parse(TerB), ["TER-C"] = Parse(TerC), ["PPH17-OP"] = Parse(Article17) };

    public async Task SeedReferenceAsync(CancellationToken ct)
    {
        foreach (var a in Accounts)
        {
            var p = a.Split('|');
            string At(int i) => i < p.Length ? p[i] : "";
            await entities.SaveAsync("accounts", null, new JsonObject { ["code"] = p[0], ["name"] = p[1], ["type"] = p[2], ["systemKey"] = At(3) == "" ? null : At(3), ["cashFlow"] = At(4) == "" ? "Operating" : At(4), ["isCash"] = At(5) == "cash" }, null, ct);
        }
        JsonObject Rate(string from, decimal rate, int num = 1, int den = 1, decimal noId = 0) => new() { ["noTaxIdSurcharge"] = noId, ["effectiveFrom"] = from, ["rate"] = rate, ["baseNumerator"] = num, ["baseDenominator"] = den };
        await TaxAsync("PPN", "PPN barang/jasa non-mewah", "Vat", "04", Rate("2022-04-01", 11), Rate("2025-01-01", 12, 11, 12));
        await TaxAsync("PPN-MEWAH", "PPN barang mewah", "Vat", "01", Rate("2022-04-01", 11), Rate("2025-01-01", 12));
        await TaxAsync("PPN-EKSPOR", "PPN ekspor 0%", "Vat", null, Rate("2010-04-01", 0));
        await TaxAsync("NON-PPN", "Tidak kena PPN", "Vat", "08", Rate("2010-04-01", 0));
        await TaxAsync("PPH23", "PPh 23 jasa", "Withholding", null, Rate("2009-01-01", 2, noId: 100));
        await TaxAsync("PPH4-2", "PPh 4(2) sewa bangunan", "Withholding", null, Rate("2018-01-02", 10));
        foreach (var (code, rows) in Tables)
        {
            var from = code.StartsWith("TER") ? "2024-01-01" : "2022-01-01";
            await entities.SaveAsync("tax-tables", null, new JsonObject
            {
                ["code"] = code, ["name"] = code.StartsWith("TER") ? $"PPh 21 tarif efektif rata-rata {code[^1]}" : "PPh Pasal 17 orang pribadi",
                ["lines"] = new JsonArray([.. rows.Select(b => (JsonNode)new JsonObject { ["effectiveFrom"] = from, ["upTo"] = b.UpTo, ["rate"] = b.Rate })])
            }, null, ct);
        }
        Task TaxAsync(string code, string name, string kind, string? trx, params JsonObject[] rates) => entities.SaveAsync("tax-rules", null,
            new JsonObject { ["code"] = code, ["name"] = name, ["kind"] = kind, ["transactionCode"] = trx, ["lines"] = new JsonArray([.. rates.Select(r => (JsonNode)r)]) }, null, ct);
    }
}
