using BagusErp.Abstractions;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using C = DocumentFormat.OpenXml.Drawing.Charts;
using D = DocumentFormat.OpenXml.Drawing;
using X = DocumentFormat.OpenXml.Drawing.Spreadsheet;

namespace BagusErp.Kernel.Reporting;

/// <summary>Adds native Excel charts to a workbook. ClosedXML can write the data but not charts.</summary>
internal static class XlsxCharts
{
    /// <param name="HeaderRow">Row with the series names; categories start one row below, in column A.</param>
    internal sealed record Source(string Title, ChartKind Kind, string Sheet, int HeaderRow, int Categories, int Series);

    public static byte[] Add(byte[] workbook, IReadOnlyList<Source> charts, string[] palette)
    {
        if (charts.Count == 0) return workbook;
        using var ms = new MemoryStream();
        ms.Write(workbook);
        using (var doc = SpreadsheetDocument.Open(ms, true))
        {
            var wb = doc.WorkbookPart!;
            var sheet = wb.Workbook!.Descendants<Sheet>().First(s => s.Name == charts[0].Sheet);
            var ws = (WorksheetPart)wb.GetPartById(sheet.Id!);
            var drawings = ws.AddNewPart<DrawingsPart>();
            drawings.WorksheetDrawing = new X.WorksheetDrawing();
            for (var i = 0; i < charts.Count; i++)
            {
                var c = charts[i];
                var part = drawings.AddNewPart<ChartPart>();
                part.ChartSpace = Build(c, palette);
                var top = c.HeaderRow - 1;
                drawings.WorksheetDrawing.Append(new X.TwoCellAnchor(
                    new X.FromMarker(new X.ColumnId("6"), new X.ColumnOffset("0"), new X.RowId(top.ToString()), new X.RowOffset("0")),
                    new X.ToMarker(new X.ColumnId("15"), new X.ColumnOffset("0"), new X.RowId((top + 17).ToString()), new X.RowOffset("0")),
                    new X.GraphicFrame(
                        new X.NonVisualGraphicFrameProperties(new X.NonVisualDrawingProperties { Id = (uint)i + 2, Name = $"Chart {i + 1}" }, new X.NonVisualGraphicFrameDrawingProperties()),
                        new X.Transform(new D.Offset { X = 0, Y = 0 }, new D.Extents { Cx = 0, Cy = 0 }),
                        new D.Graphic(new D.GraphicData(new C.ChartReference { Id = drawings.GetIdOfPart(part) }) { Uri = "http://schemas.openxmlformats.org/drawingml/2006/chart" })) { Macro = "" },
                    new X.ClientData()));
            }
            // <drawing> must come after the page setup elements and before the table parts.
            var drawing = new Drawing { Id = ws.GetIdOfPart(drawings) };
            var root = ws.Worksheet!;
            var before = root.ChildElements.FirstOrDefault(e => e is LegacyDrawing or TableParts or ExtensionList);
            if (before is null) root.Append(drawing); else root.InsertBefore(drawing, before);
        }
        return ms.ToArray();
    }

    private static C.ChartSpace Build(Source s, string[] palette)
    {
        var sheet = $"'{s.Sheet.Replace("'", "''")}'";
        int first = s.HeaderRow + 1, last = s.HeaderRow + s.Categories;
        IEnumerable<OpenXmlElement> Parts(int k)
        {
            var col = (char)('B' + k);
            yield return new C.Index { Val = (uint)k };
            yield return new C.Order { Val = (uint)k };
            yield return new C.SeriesText(new C.StringReference(new C.Formula($"{sheet}!${col}${s.HeaderRow}")));
            var color = new D.SolidFill(new D.RgbColorModelHex { Val = palette[k % palette.Length][1..] });
            if (s.Kind != ChartKind.Pie) yield return s.Kind == ChartKind.Line ? new C.ChartShapeProperties(new D.Outline(color) { Width = 28575 }) : new C.ChartShapeProperties(color);
        }
        C.CategoryAxisData Cat() => new(new C.StringReference(new C.Formula($"{sheet}!$A${first}:$A${last}")));
        C.Values Val(int k) => new(new C.NumberReference(new C.Formula($"{sheet}!${(char)('B' + k)}${first}:${(char)('B' + k)}${last}")));

        OpenXmlCompositeElement plot;
        switch (s.Kind)
        {
            case ChartKind.Line:
                plot = new C.LineChart(new C.Grouping { Val = C.GroupingValues.Standard }, new C.VaryColors { Val = false });
                for (var k = 0; k < s.Series; k++) plot.Append(new C.LineChartSeries([.. Parts(k), new C.Marker(new C.Symbol { Val = C.MarkerStyleValues.None }), Cat(), Val(k)]));
                break;
            case ChartKind.Area:
                plot = new C.AreaChart(new C.Grouping { Val = C.GroupingValues.Standard }, new C.VaryColors { Val = false });
                for (var k = 0; k < s.Series; k++) plot.Append(new C.AreaChartSeries([.. Parts(k), Cat(), Val(k)]));
                break;
            case ChartKind.Pie:
                plot = new C.PieChart(new C.VaryColors { Val = true });
                plot.Append(new C.PieChartSeries([.. Parts(0), Cat(), Val(0)]));
                break;
            default:
                plot = new C.BarChart(new C.BarDirection { Val = s.Kind == ChartKind.Bar ? C.BarDirectionValues.Bar : C.BarDirectionValues.Column }, new C.BarGrouping { Val = C.BarGroupingValues.Clustered }, new C.VaryColors { Val = false });
                for (var k = 0; k < s.Series; k++) plot.Append(new C.BarChartSeries([.. Parts(k), new C.InvertIfNegative { Val = false }, Cat(), Val(k)]));
                plot.Append(new C.GapWidth { Val = 60 });
                break;
        }
        var area = new C.PlotArea(new C.Layout(), plot);
        if (s.Kind != ChartKind.Pie)
        {
            plot.Append(new C.AxisId { Val = 1 }, new C.AxisId { Val = 2 });
            var bar = s.Kind == ChartKind.Bar;
            area.Append(
                new C.CategoryAxis(new C.AxisId { Val = 1 }, new C.Scaling(new C.Orientation { Val = C.OrientationValues.MinMax }), new C.Delete { Val = false },
                    new C.AxisPosition { Val = bar ? C.AxisPositionValues.Left : C.AxisPositionValues.Bottom }, new C.TickLabelPosition { Val = C.TickLabelPositionValues.Low }, new C.CrossingAxis { Val = 2 }, new C.Crosses { Val = C.CrossesValues.AutoZero }),
                new C.ValueAxis(new C.AxisId { Val = 2 }, new C.Scaling(new C.Orientation { Val = C.OrientationValues.MinMax }), new C.Delete { Val = false },
                    new C.AxisPosition { Val = bar ? C.AxisPositionValues.Bottom : C.AxisPositionValues.Left }, new C.MajorGridlines(new C.ChartShapeProperties(new D.Outline(new D.SolidFill(new D.RgbColorModelHex { Val = "E5E7EB" })))),
                    new C.NumberingFormat { FormatCode = "#,##0", SourceLinked = false }, new C.TickLabelPosition { Val = C.TickLabelPositionValues.NextTo }, new C.CrossingAxis { Val = 1 }, new C.Crosses { Val = C.CrossesValues.AutoZero }));
        }
        var chart = new C.Chart(
            new C.Title(new C.ChartText(new C.RichText(new D.BodyProperties(), new D.Paragraph(new D.Run(new D.RunProperties { FontSize = 1200, Bold = true }, new D.Text(s.Title))))), new C.Overlay { Val = false }),
            new C.AutoTitleDeleted { Val = false }, area);
        if (s.Series > 1 || s.Kind == ChartKind.Pie) chart.Append(new C.Legend(new C.LegendPosition { Val = C.LegendPositionValues.Bottom }, new C.Overlay { Val = false }));
        chart.Append(new C.PlotVisibleOnly { Val = true });
        return new C.ChartSpace(new C.RoundedCorners { Val = false }, chart);
    }
}
