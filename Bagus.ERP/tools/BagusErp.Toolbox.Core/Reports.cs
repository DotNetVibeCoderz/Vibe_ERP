using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;
using MigraDoc.Rendering;
using PdfSharp.Fonts;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace BagusErp.Toolbox;

public enum ReportFormat { Pdf, Word }

/// <summary>A report in sections of text and tables, written the same way to PDF and to Word.</summary>
public sealed record ReportSection(string Title, List<string> Paragraphs, List<string[]>? Table = null, string[]? Header = null);
public sealed record ReportDocument(string Title, string Subtitle, List<ReportSection> Sections);

public static class Reports
{
    public const string Credit = "Dibuat oleh Gravicode Studios dipimpin oleh Kang Fadhil";
    private const string Ink = "#16254A", Soga = "#C9772B", Line = "#D5DCE8";

    static Reports() => GlobalFontSettings.FontResolver ??= new EmbeddedFonts();

    private sealed class EmbeddedFonts : IFontResolver
    {
        public FontResolverInfo? ResolveTypeface(string family, bool bold, bool italic) => new(bold ? "Bold" : "Regular", false, italic);
        public byte[]? GetFont(string face)
        {
            using var s = typeof(Reports).Assembly.GetManifestResourceStream($"Fonts.PlusJakartaSans-{face}.ttf")!;
            var data = new byte[s.Length];
            s.ReadExactly(data);
            return data;
        }
    }

    /// <summary>The report of a check, with the AI's view when there is one.</summary>
    public static ReportDocument FromCheck(CheckResult r, AiAnalysis? ai = null)
    {
        var sections = new List<ReportSection>();
        var counts = r.Findings.GroupBy(f => f.Severity).ToDictionary(g => g.Key, g => g.Count());
        sections.Add(new("Summary", [
            $"Score {r.Score} of 100. {counts.GetValueOrDefault(Severity.Critical)} critical, {counts.GetValueOrDefault(Severity.Warning)} warnings, {counts.GetValueOrDefault(Severity.Info)} notes.",
            r.Installation is { } i ? $"Bagus ERP {i.Version} ({i.Kind}, {i.Provider}{(i.Demo ? ", demo" : "")}). Settings in {i.SettingsPath}, data in {i.DataDir}." : "No Bagus ERP installation was found."]));
        if (ai is not null)
            sections.Add(new($"AI analysis ({ai.Model})", [ai.Summary, $"Urgency: {ai.Urgency}.", .. ai.Causes.Select(c => $"Likely cause ({c.Confidence}): {c.Title}. {c.Evidence}")],
                [.. ai.Actions.Select((a, k) => new[] { (k + 1).ToString(), a.Title, a.Detail, a.FixId ?? "" })], ["#", "Action", "How", "Fix"]));
        sections.Add(new("Findings", r.Findings.Count == 0 ? ["Nothing to report."] : [],
            [.. r.Findings.Select(f => new[] { f.Severity.ToString(), f.Area.ToString(), f.Title, f.Detail, f.FixId ?? "" })], ["Severity", "Area", "Finding", "Detail", "Fix"]));
        if (r.Profile is { } p)
            sections.Add(new("System", [], [
                ["Host", p.Host], ["System", p.Os], ["Processors", $"{p.Cpus}, load {p.Load:N2}"], ["Memory", $"{Checks.Bytes(p.MemoryTotal - p.MemoryAvailable)} used of {Checks.Bytes(p.MemoryTotal)}"],
                ["Up for", $"{p.UptimeHours:N0} hours"], ["Service", p.ServiceState], ["Health", $"{p.HealthStatus} in {p.HealthMs:N0} ms"], ["Database", Checks.Bytes(p.DatabaseBytes)], ["Data folder", Checks.Bytes(p.DataBytes)],
                ["Runtimes", string.Join(", ", p.Runtimes)], .. p.Disks.Select(d => new[] { $"Disk {d.Mount}", $"{d.Percent:N0}% of {Checks.Bytes(d.Size)}" })], ["Item", "Value"]));
        if (r.Logs is { } l)
            sections.Add(new($"Log of the last {l.Hours} hours", [$"{l.Lines:N0} lines, {l.Errors:N0} errors, {l.Warnings:N0} warnings."],
                [.. l.Groups.Take(20).Select(g => new[] { g.Level, g.Count.ToString(), g.Example.Length > 220 ? g.Example[..220] + "…" : g.Example })], ["Level", "Times", "Message"]));
        return new($"Server report: {r.Server}", $"{r.At.ToLocalTime():dd MMMM yyyy HH:mm} · Bagus Toolbox", sections);
    }

    public static byte[] Render(ReportDocument d, ReportFormat format) => format == ReportFormat.Pdf ? Pdf(d) : Word(d);

    private static byte[] Pdf(ReportDocument d)
    {
        var doc = new Document();
        doc.Styles[StyleNames.Normal]!.Font.Name = "Plus Jakarta Sans";
        doc.Styles[StyleNames.Normal]!.Font.Size = 9.5;
        doc.Styles[StyleNames.Normal]!.Font.Color = Color.Parse(Ink);
        var s = doc.AddSection();
        s.PageSetup = doc.DefaultPageSetup.Clone();
        (s.PageSetup.PageFormat, s.PageSetup.LeftMargin, s.PageSetup.RightMargin, s.PageSetup.TopMargin) = (PageFormat.A4, Unit.FromCentimeter(1.8), Unit.FromCentimeter(1.8), Unit.FromCentimeter(1.6));
        var band = s.AddParagraph("BAGUS TOOLBOX");
        (band.Format.Font.Bold, band.Format.Font.Size, band.Format.Font.Color, band.Format.Shading.Color) = (true, 8, Colors.White, Color.Parse(Soga));
        band.Format.LeftIndent = Unit.FromPoint(4);
        var title = s.AddParagraph(d.Title);
        (title.Format.Font.Size, title.Format.Font.Bold, title.Format.SpaceBefore) = (18, true, Unit.FromPoint(10));
        var sub = s.AddParagraph(d.Subtitle);
        (sub.Format.Font.Color, sub.Format.SpaceAfter) = (Color.Parse("#5B6683"), Unit.FromPoint(12));
        foreach (var section in d.Sections)
        {
            var h = s.AddParagraph(section.Title);
            (h.Format.Font.Size, h.Format.Font.Bold, h.Format.SpaceBefore, h.Format.SpaceAfter) = (12.5, true, Unit.FromPoint(12), Unit.FromPoint(4));
            h.Format.Borders.Bottom.Color = Color.Parse(Line);
            foreach (var p in section.Paragraphs) s.AddParagraph(p).Format.SpaceAfter = Unit.FromPoint(3);
            if (section.Table is { Count: > 0 } rows && section.Header is { } header)
            {
                var t = s.AddTable();
                (t.Borders.Color, t.Borders.Width, t.Format.Font.Size) = (Color.Parse(Line), 0.5, 8.5);
                var width = (21 - 3.6) / header.Length;
                var widths = header.Length switch { 2 => new[] { 4.5, 12.9 }, 3 => [2, 1.6, 13.8], 4 => [1, 4.5, 9.4, 2.5], 5 => [2, 2.3, 4.8, 6, 2.3], _ => Enumerable.Repeat(width, header.Length).ToArray() };
                foreach (var w in widths) t.AddColumn(Unit.FromCentimeter(w));
                var head = t.AddRow();
                (head.HeadingFormat, head.Shading.Color, head.Format.Font.Bold) = (true, Color.Parse("#EEF2F7"), true);
                for (var k = 0; k < header.Length; k++) head.Cells[k].AddParagraph(header[k]);
                foreach (var row in rows)
                {
                    var r = t.AddRow();
                    for (var k = 0; k < header.Length && k < row.Length; k++)
                    {
                        var para = r.Cells[k].AddParagraph(row[k]);
                        if (k == 0 && row[k] is "Critical" or "Warning") para.Format.Font.Color = Color.Parse(row[k] == "Critical" ? "#C2362F" : "#B07A12");
                    }
                    r.TopPadding = r.BottomPadding = Unit.FromPoint(2);
                }
            }
        }
        var foot = s.Footers.Primary.AddParagraph($"{Credit} · page ");
        foot.AddPageField();
        (foot.Format.Font.Size, foot.Format.Font.Color) = (7.5, Color.Parse("#5B6683"));
        var renderer = new PdfDocumentRenderer { Document = doc };
        renderer.RenderDocument();
        using var m = new MemoryStream();
        renderer.PdfDocument.Save(m, false);
        return m.ToArray();
    }

    private static byte[] Word(ReportDocument d)
    {
        using var m = new MemoryStream();
        using (var doc = WordprocessingDocument.Create(m, WordprocessingDocumentType.Document))
        {
            var main = doc.AddMainDocumentPart();
            var body = new W.Body();
            main.Document = new W.Document(body);
            W.Paragraph P(string text, int size = 20, bool bold = false, string color = "16254A", int after = 80) =>
                new(new W.ParagraphProperties(new W.SpacingBetweenLines { After = after.ToString() }),
                    new W.Run(new W.RunProperties(new W.RunFonts { Ascii = "Plus Jakarta Sans", HighAnsi = "Plus Jakarta Sans" }, bold ? new W.Bold() : null!, new W.Color { Val = color }, new W.FontSize { Val = size.ToString() }) { }, new W.Text(text) { Space = SpaceProcessingModeValues.Preserve }));
            body.Append(P("BAGUS TOOLBOX", 16, true, "C9772B"), P(d.Title, 36, true), P(d.Subtitle, 18, false, "5B6683", 240));
            foreach (var section in d.Sections)
            {
                body.Append(P(section.Title, 25, true, "16254A", 60));
                foreach (var p in section.Paragraphs) body.Append(P(p));
                if (section.Table is { Count: > 0 } rows && section.Header is { } header)
                {
                    var border = new W.TableBorders(
                        new W.TopBorder { Val = W.BorderValues.Single, Size = 4, Color = "D5DCE8" }, new W.BottomBorder { Val = W.BorderValues.Single, Size = 4, Color = "D5DCE8" },
                        new W.InsideHorizontalBorder { Val = W.BorderValues.Single, Size = 4, Color = "D5DCE8" });
                    var table = new W.Table(new W.TableProperties(border, new W.TableWidth { Type = W.TableWidthUnitValues.Pct, Width = "5000" }));
                    W.TableRow Row(string[] cells, bool head) => new([.. cells.Select(c => new W.TableCell(
                        new W.TableCellProperties(head ? new W.Shading { Fill = "EEF2F7", Val = W.ShadingPatternValues.Clear } : null!), P(c, 17, head, "16254A", 0)))]);
                    table.Append(Row(header, true));
                    foreach (var r in rows) table.Append(Row([.. r.Concat(Enumerable.Repeat("", Math.Max(0, header.Length - r.Length))).Take(header.Length)], false));
                    body.Append(table, P("", 10, false, "16254A", 120));
                }
            }
            body.Append(P(Credit, 14, false, "5B6683"));
            main.Document.Save();
        }
        return m.ToArray();
    }
}
