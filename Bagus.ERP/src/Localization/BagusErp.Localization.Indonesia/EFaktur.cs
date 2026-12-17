using System.Globalization;
using System.Text;
using System.Xml;
using BagusErp.Abstractions;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Documents;
using BagusErp.Kernel.Platform;
using BagusErp.Sales.Contracts;
using Microsoft.EntityFrameworkCore;

namespace BagusErp.Localization.Indonesia;

/// <summary>Builds the bulk upload XML for output tax invoices in Coretax. Validate it against the current DJP template before filing.</summary>
public sealed class EFakturService(ErpDbContext db, ErpContext ctx, ISalesQueries sales)
{
    public async Task<ExportFile> ExportAsync(DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        ctx.Require("indonesia.efaktur.export");
        var id = ctx.CompanyId;
        var seller = await db.Set<Company>().AsNoTracking().FirstAsync(c => c.Id == id, ct);
        var tin = Digits(seller.TaxId);
        if (tin.Length != 16) throw new BusinessRuleException("The company needs a 16-digit tax ID (NPWP).");
        var invoices = await sales.TaxInvoicesAsync(from, to, ct);
        if (invoices.Count == 0) throw new BusinessRuleException("There are no taxed invoices in this period.");
        var ids = invoices.Select(i => i.PartnerId).Distinct().ToArray();
        var partners = await db.Set<Partner>().AsNoTracking().Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);
        return new ExportFile($"efaktur-{from:yyyyMMdd}-{to:yyyyMMdd}.xml", "application/xml", Build(tin, invoices, partners));
    }

    internal static string Digits(string? s) => string.Concat((s ?? "").Where(char.IsAsciiDigit));

    public static byte[] Build(string tin, IReadOnlyList<TaxInvoice> invoices, IReadOnlyDictionary<Guid, Partner> partners)
    {
        using var ms = new MemoryStream();
        using (var x = XmlWriter.Create(ms, new XmlWriterSettings { Indent = true, Encoding = new UTF8Encoding(false) }))
        {
            void E(string name, string? value) => x.WriteElementString(name, value ?? "");
            static string N(decimal v) => v.ToString("0.##", CultureInfo.InvariantCulture);
            x.WriteStartElement("TaxInvoiceBulk");
            x.WriteAttributeString("xmlns", "xsi", null, "http://www.w3.org/2001/XMLSchema-instance");
            x.WriteAttributeString("xsi", "noNamespaceSchemaLocation", null, "TaxInvoice.xsd");
            E("TIN", tin);
            x.WriteStartElement("ListOfTaxInvoice");
            foreach (var i in invoices)
            {
                var p = partners[i.PartnerId];
                var buyer = Digits(p.TaxId);
                var known = buyer.Length == 16;
                x.WriteStartElement("TaxInvoice");
                E("TaxInvoiceDate", i.Date.ToString("yyyy-MM-dd"));
                E("TaxInvoiceOpt", "Normal");
                // 04: base is the "other value" 11/12; 01: full price (luxury goods).
                E("TrxCode", i.Lines.Any(l => l.TaxBase != l.Net) ? "04" : "01");
                E("AddInfo", ""); E("CustomDoc", ""); E("CustomDocMonthYear", "");
                E("RefDesc", i.DocNo);
                E("FacilityStamp", "");
                E("SellerIDTKU", tin + "000000");
                E("BuyerTin", known ? buyer : "0000000000000000");
                E("BuyerDocument", known ? "TIN" : "Other ID");
                E("BuyerCountry", "IDN");
                E("BuyerDocumentNumber", known ? "-" : p.Code);
                E("BuyerName", p.Name);
                E("BuyerAdress", string.IsNullOrWhiteSpace(p.Address) ? p.City ?? "-" : p.Address); // the misspelling is part of the DJP schema
                E("BuyerEmail", p.Email);
                E("BuyerIDTKU", known ? buyer + "000000" : "000000");
                x.WriteStartElement("ListOfGoodService");
                foreach (var l in i.Lines)
                {
                    x.WriteStartElement("GoodService");
                    E("Opt", l.IsStock ? "A" : "B");
                    E("Code", "000000");
                    E("Name", l.Name);
                    E("Unit", l.IsStock ? "UM.0018" : "UM.0030");
                    E("Price", N(l.Price)); E("Qty", N(l.Qty)); E("TotalDiscount", N(l.Discount));
                    E("TaxBase", N(l.Net)); E("OtherTaxBase", N(l.TaxBase)); E("VATRate", "12"); E("VAT", N(l.Tax));
                    E("STLGRate", l.LuxuryTax == 0 ? "0" : N(Math.Round(l.LuxuryTax / l.Net * 100, 2))); E("STLG", N(l.LuxuryTax));
                    x.WriteEndElement();
                }
                x.WriteEndElement();
                x.WriteEndElement();
            }
            x.WriteEndElement();
            x.WriteEndElement();
        }
        return ms.ToArray();
    }
}
