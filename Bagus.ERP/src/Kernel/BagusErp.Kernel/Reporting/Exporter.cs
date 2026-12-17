using System.Globalization;
using BagusErp.Abstractions;
using BagusErp.Kernel.Documents;
using BagusErp.Kernel.Localization;
using ClosedXML.Excel;
using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Shapes.Charts;
using MigraDoc.DocumentObjectModel.Tables;
using MigraDoc.Rendering;
using PdfSharp.Fonts;

namespace BagusErp.Kernel.Reporting;

public enum ExportFormat { Xlsx, Csv, Pdf }

/// <summary>Turns tables and dashboards into PDF, Excel and CSV files. Charts are native vector (PDF) or editable (Excel) charts.</summary>
public sealed class Exporter(Localizer l)
{
    private const string Credit = "Dibuat oleh Gravicode Studios dipimpin oleh Kang Fadhil";
    private static readonly string[] Palette = ["#2B59C3", "#C9772B", "#008F86", "#8A4FBF", "#C2416B", "#6B8E23"];

    static Exporter() => GlobalFontSettings.FontResolver ??= new EmbeddedFonts();

    private sealed class EmbeddedFonts : IFontResolver
    {
        public FontResolverInfo? ResolveTypeface(string family, bool bold, bool italic) => new(bold ? "Bold" : "Regular", false, italic);
        public byte[]? GetFont(string face)
        {
            using var s = typeof(Exporter).Assembly.GetManifestResourceStream($"PlusJakartaSans-{face}.ttf")!;
            var data = new byte[s.Length];
            s.ReadExactly(data);
            return data;
        }
    }

    private static string FileName(string title, string ext) => string.Concat(title.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '-')).Trim('-') + ext;

    public ExportFile Table(TableModel t, ExportFormat format, string? subtitle = null)
    {
        if (format == ExportFormat.Csv) return new(FileName(t.Title, ".csv"), "text/csv", Csv.Write(t.Columns.Select(c => l[c.Label].Value), t.Rows));
        if (format == ExportFormat.Xlsx)
        {
            using var book = new XLWorkbook();
            WriteTable(book.AddWorksheet("Data"), t, 1);
            return new(FileName(t.Title, ".xlsx"), DataTransferService.XlsxType, Save(book));
        }
        var doc = NewDocument(l[t.Title], subtitle, t.Columns.Length > 6);
        AddTable(doc.LastSection, t, int.MaxValue);
        return new(FileName(t.Title, ".pdf"), "application/pdf", Render(doc));
    }

    public ExportFile Dashboard(DashboardModel d, ExportFormat format, string? company = null)
    {
        var title = l[d.Title].Value;
        var period = $"{company}{(company is null ? "" : " · ")}{d.From:dd MMM yyyy} – {d.To:dd MMM yyyy}";
        return format switch
        {
            ExportFormat.Pdf => new(FileName(title, ".pdf"), "application/pdf", DashboardPdf(d, title, period)),
            ExportFormat.Xlsx => new(FileName(title, ".xlsx"), DataTransferService.XlsxType, DashboardXlsx(d, title, period)),
            _ => throw new ValidationException("Dashboards can be exported as PDF or Excel.")
        };
    }

    /// <summary>One document in the standard layout: the company, the fields, the lines and the totals.</summary>
    public ExportFile Document(PrintModel m)
    {
        var doc = NewDocument($"{m.Title} {m.Number}", null, m.Columns.Length > 7);
        var s = doc.LastSection;
        var c = s.AddParagraph();
        c.AddFormattedText(m.Company.Name, TextFormat.Bold);
        foreach (var x in new[] { m.Company.Address, m.Company.City, string.IsNullOrEmpty(m.Company.TaxId) ? null : "NPWP " + m.Company.TaxId }.Where(x => !string.IsNullOrWhiteSpace(x))) { c.AddLineBreak(); c.AddText(x!); }
        c.Format.SpaceAfter = 10;
        Pairs(s, m.Fields, 4.5, 13, ParagraphAlignment.Left);
        if (m.Columns.Length > 0)
        {
            s.AddParagraph().Format.SpaceAfter = 4;
            AddTable(s, new TableModel("", m.Columns, [.. m.Rows.Select(r => r.Cast<object?>().ToArray())]), int.MaxValue, translate: false);
        }
        if (m.Totals.Length > 0)
        {
            s.AddParagraph().Format.SpaceAfter = 4;
            var width = m.Columns.Length > 7 ? 26.7 : 18.0;
            Pairs(s, m.Totals, width - 4.5, 4.5, ParagraphAlignment.Right);
        }
        return new(FileName($"{m.Title} {m.Number}", ".pdf"), "application/pdf", Render(doc));
    }

    private static void Pairs(Section s, (string Label, string Text)[] rows, double left, double right, ParagraphAlignment align)
    {
        if (rows.Length == 0) return;
        var t = s.AddTable();
        t.AddColumn(Unit.FromCentimeter(left)).Format.Alignment = align;
        t.AddColumn(Unit.FromCentimeter(right)).Format.Alignment = align;
        foreach (var (label, text) in rows)
        {
            var row = t.AddRow();
            row.TopPadding = row.BottomPadding = 1.5;
            row.Cells[0].AddParagraph(label).Format.Font.Color = Colors.Gray;
            row.Cells[1].AddParagraph(text).Format.Font.Bold = align == ParagraphAlignment.Right;
        }
    }

    // Excel

    private byte[] DashboardXlsx(DashboardModel d, string title, string period)
    {
        using var book = new XLWorkbook();
        var s = book.AddWorksheet(Safe(l["Summary"]));
        s.Cell(1, 1).Value = title;
        s.Cell(1, 1).Style.Font.SetBold().Font.SetFontSize(16);
        s.Cell(2, 1).Value = period;
        for (var i = 0; i < d.Kpis.Length; i++)
        {
            s.Cell(4 + i, 1).Value = l[d.Kpis[i].Label].Value;
            s.Cell(4 + i, 2).Value = d.Kpis[i].Value;
            s.Cell(4 + i, 2).Style.NumberFormat.Format = d.Kpis[i].Format.StartsWith('P') ? "0.0%" : "#,##0";
            s.Cell(4 + i, 2).Style.Font.SetBold();
        }
        s.Cell(6 + d.Kpis.Length, 1).Value = Credit;
        s.Column(1).Width = 42;
        s.Column(2).Width = 22;

        // Chart data sits on its own sheet, and the charts reference those cells so they stay editable.
        var refs = new List<XlsxCharts.Source>();
        if (d.Charts.Length > 0)
        {
            var name = Safe(l["Charts"]);
            var data = book.AddWorksheet(name);
            var row = 1;
            foreach (var c in d.Charts)
            {
                data.Cell(row, 1).Value = l[c.Title].Value;
                data.Cell(row, 1).Style.Font.SetBold();
                for (var k = 0; k < c.Series.Length; k++) data.Cell(row + 1, k + 2).Value = l[c.Series[k].Name].Value;
                for (var i = 0; i < c.Categories.Length; i++)
                {
                    data.Cell(row + 2 + i, 1).Value = l[c.Categories[i]].Value;
                    for (var k = 0; k < c.Series.Length; k++)
                    {
                        data.Cell(row + 2 + i, k + 2).Value = c.Series[k].Values[i];
                        data.Cell(row + 2 + i, k + 2).Style.NumberFormat.Format = "#,##0";
                    }
                }
                if (c.Categories.Length > 0) refs.Add(new(l[c.Title], c.Kind, name, row + 1, c.Categories.Length, c.Series.Length));
                row += Math.Max(c.Categories.Length + 4, 20);
            }
            data.Column(1).Width = 32;
            data.Columns(2, 5).Width = 18;
        }
        foreach (var t in d.Tables) WriteTable(book.AddWorksheet(Safe(l[t.Title])), t, 1);
        return XlsxCharts.Add(Save(book), refs, Palette);
    }

    private static string Safe(string name) => string.Concat(name.Where(c => !@"[]:*?/\".Contains(c))) is var s && s.Length > 31 ? s[..31] : s;

    private void WriteTable(IXLWorksheet s, TableModel t, int top)
    {
        for (var c = 0; c < t.Columns.Length; c++)
        {
            var h = s.Cell(top, c + 1);
            h.Value = l[t.Columns[c].Label].Value;
            h.Style.Font.SetBold().Fill.SetBackgroundColor(XLColor.FromHtml("#E3EAF8"));
        }
        for (var r = 0; r < t.Rows.Count; r++)
            for (var c = 0; c < t.Columns.Length; c++)
            {
                var cell = s.Cell(top + r + 1, c + 1);
                cell.Value = DataTransferService.ToCell(t.Rows[r][c]);
                if (t.Columns[c].Numeric) cell.Style.NumberFormat.Format = "#,##0.##";
                else if (t.Rows[r][c] is DateOnly) cell.Style.NumberFormat.Format = "yyyy-mm-dd";
            }
        s.SheetView.FreezeRows(top);
        for (var c = 0; c < t.Columns.Length; c++) s.Column(c + 1).Width = t.Columns[c].Numeric ? 18 : 24;
    }

    private static byte[] Save(XLWorkbook book)
    {
        using var ms = new MemoryStream();
        book.SaveAs(ms);
        return ms.ToArray();
    }

    // PDF

    private byte[] DashboardPdf(DashboardModel d, string title, string period)
    {
        var doc = NewDocument(title, period, true);
        var s = doc.LastSection;
        if (d.Kpis.Length > 0)
        {
            const int perRow = 4;
            var t = s.AddTable();
            for (var i = 0; i < perRow; i++) t.AddColumn(Unit.FromCentimeter(26.7 / perRow));
            for (var i = 0; i < d.Kpis.Length; i += perRow)
            {
                var row = t.AddRow();
                for (var c = 0; c < perRow && i + c < d.Kpis.Length; c++)
                {
                    var k = d.Kpis[i + c];
                    var p = row.Cells[c].AddParagraph(l[k.Label]);
                    p.Format.Font.Size = 8;
                    p.Format.Font.Color = Colors.Gray;
                    p.Format.SpaceBefore = 6;
                    var v = row.Cells[c].AddParagraph(k.Value.ToString(k.Format, CultureInfo.CurrentCulture));
                    v.Format.Font.Size = 15;
                    v.Format.Font.Bold = true;
                    v.Format.SpaceAfter = 6;
                }
            }
        }
        for (var i = 0; i < d.Charts.Length; i += 2)
        {
            var t = s.AddTable();
            t.AddColumn(Unit.FromCentimeter(13.3));
            t.AddColumn(Unit.FromCentimeter(13.3));
            var row = t.AddRow();
            row.KeepWith = 0;
            for (var c = 0; c < 2 && i + c < d.Charts.Length; c++)
            {
                var m = d.Charts[i + c];
                var p = row.Cells[c].AddParagraph(l[m.Title]);
                p.Format.Font.Bold = true;
                p.Format.SpaceBefore = 10;
                p.Format.SpaceAfter = 4;
                if (m.Categories.Length == 0 || m.Series.All(x => x.Values.All(v => v == 0))) { row.Cells[c].AddParagraph(l["No data in this period."]); continue; }
                row.Cells[c].Add(PdfChart(m));
            }
        }
        foreach (var t in d.Tables)
        {
            var p = s.AddParagraph(l[t.Title]);
            p.Format.Font.Bold = true;
            p.Format.SpaceBefore = 14;
            p.Format.SpaceAfter = 4;
            p.Format.KeepWithNext = true;
            AddTable(s, t, 40);
        }
        return Render(doc);
    }

    private Chart PdfChart(ChartModel m)
    {
        var chart = new Chart(m.Kind switch { ChartKind.Bar => ChartType.Bar2D, ChartKind.Line => ChartType.Line, ChartKind.Area => ChartType.Area2D, ChartKind.Pie => ChartType.Pie2D, _ => ChartType.Column2D })
        { Width = Unit.FromCentimeter(12.8), Height = Unit.FromCentimeter(6.4) };
        chart.Format.Font.Size = 7;
        for (var k = 0; k < m.Series.Length; k++)
        {
            var series = chart.SeriesCollection.AddSeries();
            series.Name = l[m.Series[k].Name];
            series.Add([.. m.Series[k].Values.Select(v => (double)v)]);
            if (m.Kind == ChartKind.Pie)
                for (var i = 0; i < m.Categories.Length; i++) series.Elements.Cast<Point>().ElementAt(i).FillFormat.Color = Color.Parse(Palette[i % Palette.Length]);
            else
            {
                series.FillFormat.Color = Color.Parse(Palette[k % Palette.Length]);
                series.LineFormat.Color = Color.Parse(Palette[k % Palette.Length]);
                series.LineFormat.Width = 1.5;
                series.MarkerStyle = MarkerStyle.None;
            }
        }
        chart.XValues.AddXSeries().Add([.. m.Categories.Select(c => l[c].Value is var s && s.Length > 18 ? s[..17] + "…" : s)]);
        if (m.Kind != ChartKind.Pie)
        {
            var max = m.Series.SelectMany(s => s.Values).Select(Math.Abs).DefaultIfEmpty().Max();
            chart.YAxis.TickLabels.Format = max >= 1 ? "#,##0" : "0.##";
            chart.YAxis.HasMajorGridlines = true;
            chart.YAxis.MajorGridlines.LineFormat.Color = Colors.LightGray;
            chart.XAxis.MajorTickMark = TickMarkType.None;
        }
        if (m.Series.Length > 1 || m.Kind == ChartKind.Pie) chart.RightArea.AddLegend();
        return chart;
    }

    private static MigraDoc.DocumentObjectModel.Document NewDocument(string title, string? subtitle, bool landscape)
    {
        var doc = new MigraDoc.DocumentObjectModel.Document { Info = { Title = title, Author = "Bagus ERP" } };
        doc.Styles["Normal"]!.Font.Name = "Plus Jakarta Sans";
        doc.Styles["Normal"]!.Font.Size = 9;
        var s = doc.AddSection();
        s.PageSetup = doc.DefaultPageSetup.Clone();
        s.PageSetup.PageFormat = PageFormat.A4;
        s.PageSetup.Orientation = landscape ? Orientation.Landscape : Orientation.Portrait;
        s.PageSetup.LeftMargin = s.PageSetup.RightMargin = Unit.FromCentimeter(1.5);
        s.PageSetup.TopMargin = Unit.FromCentimeter(1.5);
        s.PageSetup.BottomMargin = Unit.FromCentimeter(1.8);
        var h = s.AddParagraph(title);
        h.Format.Font.Size = 17;
        h.Format.Font.Bold = true;
        h.Format.Font.Color = Color.Parse("#16254A");
        if (subtitle is not null) s.AddParagraph(subtitle).Format.SpaceAfter = 10;
        var f = s.Footers.Primary.AddParagraph($"Bagus ERP · {Credit} · ");
        f.AddPageField();
        f.AddText(" / ");
        f.AddNumPagesField();
        f.Format.Font.Size = 7;
        f.Format.Font.Color = Colors.Gray;
        return doc;
    }

    /// <summary>Text needs more room than numbers.</summary>
    private static double Share(TableColumn c) => c.Numeric ? 1 : 1.5;

    private void AddTable(Section s, TableModel t, int maxRows, bool translate = true)
    {
        var table = s.AddTable();
        var width = (s.PageSetup.Orientation == Orientation.Landscape ? 26.7 : 18.0) / t.Columns.Sum(Share);
        foreach (var c in t.Columns) table.AddColumn(Unit.FromCentimeter(width * Share(c))).Format.Alignment = c.Numeric ? ParagraphAlignment.Right : ParagraphAlignment.Left;
        var h = table.AddRow();
        h.HeadingFormat = true;
        h.Format.Font.Bold = true;
        h.Shading.Color = Color.Parse("#E3EAF8");
        for (var c = 0; c < t.Columns.Length; c++) h.Cells[c].AddParagraph(l[t.Columns[c].Label]);
        foreach (var r in t.Rows.Take(maxRows))
        {
            var row = table.AddRow();
            row.Borders.Bottom.Color = Colors.LightGray;
            row.Borders.Bottom.Width = 0.25;
            row.TopPadding = row.BottomPadding = 2;
            for (var c = 0; c < t.Columns.Length; c++) row.Cells[c].AddParagraph(translate ? Display(r[c]) : (string)r[c]!);
        }
        if (t.Rows.Count > maxRows) s.AddParagraph($"+ {t.Rows.Count - maxRows:N0}");
    }

    private string Display(object? v) => v switch
    {
        null => "",
        decimal d => d.ToString("#,##0.##", CultureInfo.CurrentCulture),
        DateOnly d => d.ToString("dd MMM yyyy", CultureInfo.CurrentCulture),
        bool b => b ? "✓" : "",
        string s => l[s].Value,
        _ => v.ToString() ?? ""
    };

    private static byte[] Render(MigraDoc.DocumentObjectModel.Document doc)
    {
        var r = new PdfDocumentRenderer { Document = doc };
        r.RenderDocument();
        using var ms = new MemoryStream();
        r.PdfDocument.Save(ms, false);
        return ms.ToArray();
    }
}
