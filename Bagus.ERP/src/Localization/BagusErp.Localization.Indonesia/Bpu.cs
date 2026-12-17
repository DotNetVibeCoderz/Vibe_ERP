using System.Globalization;
using System.Text;
using System.Xml;
using BagusErp.Abstractions;
using BagusErp.Finance.Contracts;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Documents;
using BagusErp.Kernel.Platform;
using Microsoft.EntityFrameworkCore;

namespace BagusErp.Localization.Indonesia;

/// <summary>Builds the bulk upload XML for withholding slips (bukti potong unifikasi, BPU) in Coretax. Validate it against the current DJP template before filing.</summary>
public sealed class BpuService(ErpDbContext db, ErpContext ctx, IWithholdingQueries slips)
{
    public async Task<ExportFile> ExportAsync(DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        ctx.Require("indonesia.bpu.export");
        var id = ctx.CompanyId;
        var tin = EFakturService.Digits((await db.Set<Company>().AsNoTracking().FirstAsync(c => c.Id == id, ct)).TaxId);
        if (tin.Length != 16) throw new BusinessRuleException("The company needs a 16-digit tax ID (NPWP).");
        var found = await slips.SlipsAsync(from, to, true, ct);
        if (found.Count == 0) throw new BusinessRuleException("There are no issued withholding slips in this period.");
        if (found.FirstOrDefault(s => string.IsNullOrWhiteSpace(s.ObjectCode)) is { } bare) throw new BusinessRuleException($"{bare.Number}: tax rule {bare.TaxCode} has no tax object code. Enter it as the transaction code of the rule.");
        var ids = found.Select(s => s.PartnerId).Distinct().ToArray();
        var partners = await db.Set<Partner>().AsNoTracking().Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);
        if (found.Select(s => partners[s.PartnerId]).FirstOrDefault(p => EFakturService.Digits(p.TaxId).Length != 16) is { } unknown) throw new BusinessRuleException($"{unknown.Name} needs a 16-digit tax ID (NPWP) or NIK for Coretax.");
        return new ExportFile($"bpu-{from:yyyyMMdd}-{to:yyyyMMdd}.xml", "application/xml", Build(tin, found, partners));
    }

    public static byte[] Build(string tin, IReadOnlyList<WithholdingInfo> slips, IReadOnlyDictionary<Guid, Partner> partners)
    {
        using var ms = new MemoryStream();
        using (var x = XmlWriter.Create(ms, new XmlWriterSettings { Indent = true, Encoding = new UTF8Encoding(false) }))
        {
            void E(string name, string? value) => x.WriteElementString(name, value ?? "");
            static string N(decimal v) => v.ToString("0.##", CultureInfo.InvariantCulture);
            x.WriteStartElement("BpuBulk");
            x.WriteAttributeString("xmlns", "xsi", null, "http://www.w3.org/2001/XMLSchema-instance");
            E("TIN", tin);
            x.WriteStartElement("ListOfBpu");
            foreach (var s in slips)
            {
                var other = EFakturService.Digits(partners[s.PartnerId].TaxId);
                x.WriteStartElement("Bpu");
                E("TaxPeriodMonth", s.Date.Month.ToString(CultureInfo.InvariantCulture)); E("TaxPeriodYear", s.Date.Year.ToString(CultureInfo.InvariantCulture));
                E("CounterpartTin", other); E("IDPlaceOfBusinessActivityOfIncomeRecipient", other + "000000");
                E("TaxCertificate", "N/A"); E("TaxObjectCode", s.ObjectCode);
                E("TaxBase", N(s.Base)); E("Rate", N(s.Rate));
                E("Document", "PaymentProof"); E("DocumentNumber", s.DocumentNo); E("DocumentDate", s.Date.ToString("yyyy-MM-dd"));
                E("IDPlaceOfBusinessActivity", tin + "000000"); E("GovTreasurerOpt", "N/A"); E("SP2DNumber", ""); E("WithholdingDate", s.Date.ToString("yyyy-MM-dd"));
                x.WriteEndElement();
            }
            x.WriteEndElement();
            x.WriteEndElement();
        }
        return ms.ToArray();
    }
}
