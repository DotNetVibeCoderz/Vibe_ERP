using System.Collections;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using BagusErp.Abstractions;
using BagusErp.Kernel.Data;
using BagusErp.Kernel.Metadata;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;

namespace BagusErp.Kernel.Documents;

public enum FileFormat { Xlsx, Csv }
public sealed record ImportError(int Row, string Message);
public sealed record ImportResult(int Rows, int Created, int Updated, bool Applied, IReadOnlyList<ImportError> Errors);
public sealed record ExportFile(string FileName, string ContentType, byte[] Data);

/// <summary>
/// Excel/CSV import and export for every master data type, derived from its fields. Rows are matched on Code, references use the
/// code of the other record, and lines (price lists, BOMs, routings) live on a second sheet. An import is applied completely or not at all.
/// </summary>
public sealed class DataTransferService(ErpDbContext db, ErpContext ctx, TypeRegistry types, RecordBinder binder, EntityService entities)
{
    public const int MaxRows = 50_000;
    private const string LinesSheet = "Lines";
    public const string XlsxType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    private static FieldDescriptor[] Columns(FieldDescriptor[] fields, ErpContext ctx) =>
        [.. fields.Where(f => !f.Meta.ReadOnly && !f.Meta.Hidden && (f.Meta.Permission is null || ctx.Can(f.Meta.Permission)))];

    private ErpTypeDescriptor MasterType(string key)
    {
        var type = types.Get(key);
        return type.IsDocument ? throw new ValidationException($"'{key}' is not master data.") : type;
    }

    /// <summary>Empty file with the expected columns plus a sheet that explains them.</summary>
    public async Task<ExportFile> TemplateAsync(string key, FileFormat format, CancellationToken ct = default)
    {
        var type = MasterType(key);
        ctx.Require(type.Permission("read"));
        return await BuildAsync(type, [], format, $"{type.Key}-template", true, ct);
    }

    public async Task<ExportFile> ExportAsync(string key, FileFormat format, ListQuery? query = null, CancellationToken ct = default)
    {
        var type = MasterType(key);
        ctx.Require(type.Permission("read"));
        ctx.Require(type.Permission("export"));
        var found = await entities.ProjectAsync(type, [], (query ?? new ListQuery()) with { Take = MaxRows, Skip = 0 }, ct);
        var records = new List<MasterEntity>(found.Items.Count);
        foreach (var chunk in found.Items.Select(r => (Guid)r["id"]!).Chunk(500)) records.AddRange(await LoadAsync(type, chunk, ct));
        return await BuildAsync(type, records, format, $"{type.Key}-{DateTime.UtcNow:yyyyMMdd}", false, ct);
    }

    private async Task<List<MasterEntity>> LoadAsync(ErpTypeDescriptor type, Guid[] ids, CancellationToken ct)
    {
        var list = new List<MasterEntity>();
        foreach (var id in ids) list.Add((MasterEntity)await entities.LoadAsync(type, id, ct));
        return list;
    }

    private async Task<ExportFile> BuildAsync(ErpTypeDescriptor type, List<MasterEntity> records, FileFormat format, string name, bool withHelp, CancellationToken ct)
    {
        var fields = Columns(type.Fields, ctx);
        var custom = await binder.CustomFieldsAsync(type.Key, ct);
        var refs = new RefCodes(entities);
        string[] header = [.. fields.Select(f => f.Name), .. custom.Select(c => c.Name)];
        var rows = new List<object?[]>(records.Count);
        foreach (var r in records)
        {
            var extra = r.CustomData is null ? null : JsonNode.Parse(r.CustomData) as JsonObject;
            var row = new object?[header.Length];
            for (var i = 0; i < fields.Length; i++) row[i] = await refs.ToCellAsync(fields[i], fields[i].Property.GetValue(r), ct);
            for (var i = 0; i < custom.Count; i++) row[fields.Length + i] = extra?[custom[i].Name]?.ToString();
            rows.Add(row);
        }
        if (format == FileFormat.Csv) return new ExportFile(name + ".csv", "text/csv", Csv.Write(header, rows));

        using var book = new XLWorkbook();
        Fill(book.AddWorksheet("Data"), header, [.. fields.Select(f => f.Meta.Required), .. custom.Select(c => c.Required)], rows);
        if (type.LinesProperty is not null)
        {
            var lineFields = Columns(type.LineFields, ctx);
            var lines = new List<object?[]>();
            foreach (var r in records)
                foreach (var l in ((IEnumerable)type.LinesProperty.GetValue(r)!).Cast<DocumentLine>().OrderBy(l => l.LineNo))
                {
                    var row = new object?[lineFields.Length + 1];
                    row[0] = r.Code;
                    for (var i = 0; i < lineFields.Length; i++) row[i + 1] = await refs.ToCellAsync(lineFields[i], lineFields[i].Property.GetValue(l), ct);
                    lines.Add(row);
                }
            Fill(book.AddWorksheet(LinesSheet), ["parentCode", .. lineFields.Select(f => f.Name)], [true, .. lineFields.Select(f => f.Meta.Required)], lines);
        }
        if (withHelp)
        {
            var help = fields.Select(f => new object?[] { f.Name, f.Meta.Label, f.Kind.ToString(), f.Meta.Required ? "yes" : "", f.Meta.Ref is { } k ? $"Code from '{k}'" : string.Join(" | ", f.Choices) })
                .Concat(custom.Select(c => new object?[] { c.Name, c.Label, c.Kind.ToString(), c.Required ? "yes" : "", string.Join(" | ", c.Choices ?? []) })).ToList();
            Fill(book.AddWorksheet("Help"), ["column", "label", "type", "required", "values"], new bool[5], help);
        }
        using var ms = new MemoryStream();
        book.SaveAs(ms);
        return new ExportFile(name + ".xlsx", XlsxType, ms.ToArray());
    }

    private static void Fill(IXLWorksheet sheet, string[] header, bool[] required, List<object?[]> rows)
    {
        for (var c = 0; c < header.Length; c++)
        {
            var cell = sheet.Cell(1, c + 1);
            cell.Value = header[c];
            cell.Style.Font.Bold = true;
            cell.Style.Fill.BackgroundColor = XLColor.FromHtml(required[c] ? "#FDE68A" : "#E5E7EB");
        }
        for (var r = 0; r < rows.Count; r++)
            for (var c = 0; c < header.Length; c++) sheet.Cell(r + 2, c + 1).Value = ToCell(rows[r][c]);
        sheet.SheetView.FreezeRows(1);
        for (var c = 1; c <= header.Length; c++) sheet.Column(c).Width = Math.Clamp(header[c - 1].Length + 4, 12, 40);
    }

    internal static XLCellValue ToCell(object? v) => v switch
    {
        null => Blank.Value,
        bool b => b,
        decimal d => d,
        int i => i,
        DateOnly d => d.ToDateTime(TimeOnly.MinValue),
        DateTime d => d,
        _ => Convert.ToString(v, CultureInfo.InvariantCulture)
    };

    public async Task<ImportResult> ImportAsync(string key, Stream file, FileFormat format, bool dryRun, CancellationToken ct = default)
    {
        var type = MasterType(key);
        if (type.Meta.ReadOnly) throw new BusinessRuleException($"{type.Meta.Title} cannot be edited directly.");
        ctx.Require(type.Permission("import"));
        ctx.Require(type.Permission("create"));
        ctx.Require(type.Permission("update"));

        using var buffer = new MemoryStream();
        await file.CopyToAsync(buffer, ct);
        buffer.Position = 0;
        Sheet data; Sheet? lines = null; var commaDecimals = false;
        if (format == FileFormat.Csv) (data, commaDecimals) = Csv.Read(buffer);
        else
        {
            XLWorkbook book;
            try { book = new XLWorkbook(buffer); }
            catch (Exception e) when (e is not OutOfMemoryException) { throw new ValidationException("The file is not a valid Excel workbook."); }
            using (book)
            {
                data = Sheet.From(book.Worksheets.First());
                if (book.TryGetWorksheet(LinesSheet, out var ls)) lines = Sheet.From(ls);
            }
        }
        if (data.Rows.Count == 0) throw new ValidationException("The file has no rows.");
        if (data.Rows.Count > MaxRows) throw new ValidationException($"The file has more than {MaxRows} rows.");

        var fields = Columns(type.Fields, ctx);
        var custom = await binder.CustomFieldsAsync(type.Key, ct);
        var map = MapHeader(data.Header, fields, custom);
        var codeColumn = Array.FindIndex(map, m => m.Field?.Name == "code");
        if (codeColumn < 0) throw new ValidationException("The file needs a 'code' column.");
        var lineFields = Columns(type.LineFields, ctx);
        var linesByCode = lines is null || type.LinesProperty is null ? null : lines.Rows.Where(r => Text(r.Cells[0]) != "").ToLookup(r => Text(r.Cells[0]), StringComparer.OrdinalIgnoreCase);
        var lineMap = linesByCode is null ? [] : MapHeader(lines!.Header[1..], lineFields, []);

        var refs = new RefCodes(entities);
        var existing = await refs.IdsAsync(type.Key, ct);
        var errors = new List<ImportError>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int created = 0, updated = 0;

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        foreach (var row in data.Rows)
        {
            try
            {
                var code = Text(row.Cells[codeColumn]);
                if (code == "") throw new ValidationException("Code is empty.");
                if (!seen.Add(code)) throw new ValidationException($"Code '{code}' appears more than once in the file.");
                var input = await ToJsonAsync(map, row.Cells, refs, commaDecimals, ct);
                if (linesByCode?[code] is { } own && own.Any())
                {
                    var arr = new JsonArray();
                    foreach (var l in own) arr.Add((JsonNode)await ToJsonAsync(lineMap, l.Cells[1..], refs, commaDecimals, ct));
                    input["lines"] = arr;
                }
                var isNew = !existing.TryGetValue(code, out var id);
                var entity = isNew ? (AuditableEntity)Activator.CreateInstance(type.ClrType)! : await entities.LoadAsync(type, id, ct);
                await entities.WriteAsync(type, entity, input, isNew, ct);
                if (isNew) created++; else updated++;
            }
            catch (ErpException e) { errors.Add(new ImportError(row.Number, e.Message)); }
            if (errors.Count >= 200) break;
        }
        var apply = errors.Count == 0 && !dryRun;
        if (apply)
        {
            await entities.SaveUniqueAsync(ct);
            await tx.CommitAsync(ct);
        }
        db.ChangeTracker.Clear();
        return new ImportResult(data.Rows.Count, created, updated, apply, errors);
    }

    private sealed record Target(FieldDescriptor? Field, DynamicField? Custom);

    private static Target[] MapHeader(string[] header, FieldDescriptor[] fields, List<DynamicField> custom) =>
        [.. header.Select(h =>
        {
            if (h.Length == 0) return new Target(null, null);
            var f = Array.Find(fields, x => x.Name.Equals(h, StringComparison.OrdinalIgnoreCase) || x.Meta.Label.Equals(h, StringComparison.OrdinalIgnoreCase));
            var c = f is null ? custom.Find(x => x.Name.Equals(h, StringComparison.OrdinalIgnoreCase) || x.Label.Equals(h, StringComparison.OrdinalIgnoreCase)) : null;
            return f is null && c is null ? throw new ValidationException($"Unknown column '{h}'.") : new Target(f, c);
        })];

    private static string Text(object? v) => Convert.ToString(v, CultureInfo.InvariantCulture)?.Trim() ?? "";

    private static async Task<JsonObject> ToJsonAsync(Target[] map, object?[] cells, RefCodes refs, bool commaDecimals, CancellationToken ct)
    {
        var o = new JsonObject();
        JsonObject? extra = null;
        for (var i = 0; i < map.Length; i++)
        {
            var (field, custom) = map[i];
            var kind = field?.Kind ?? custom?.Kind;
            if (kind is null) continue;
            var cell = i < cells.Length ? cells[i] : null;
            var text = Text(cell);
            JsonNode? node;
            if (text == "") node = null;
            else node = kind switch
            {
                FieldKind.Decimal or FieldKind.Integer => JsonValue.Create(cell is decimal d ? d : ParseNumber(text, commaDecimals)),
                FieldKind.Bool => JsonValue.Create(cell is bool b ? b : text.ToLowerInvariant() is "true" or "yes" or "ya" or "y" or "1"),
                FieldKind.Date => JsonValue.Create((cell is DateTime dt ? DateOnly.FromDateTime(dt) : ParseDate(text)).ToString("yyyy-MM-dd")),
                FieldKind.Reference when !field!.Meta.RefByCode => JsonValue.Create((await refs.IdsAsync(field.Meta.Ref!, ct)).TryGetValue(text, out var id) ? id : throw new ValidationException($"'{text}' was not found in '{field.Meta.Ref}'.")),
                FieldKind.Reference => (await refs.IdsAsync(field!.Meta.Ref!, ct)).ContainsKey(text) ? JsonValue.Create(text) : throw new ValidationException($"'{text}' was not found in '{field.Meta.Ref}'."),
                _ => JsonValue.Create(text)
            };
            if (kind == FieldKind.Integer && node is not null && cell is not null)
            {
                var n = node.GetValue<decimal>();
                node = n == Math.Truncate(n) ? JsonValue.Create((int)n) : throw new ValidationException($"'{text}' is not a whole number.");
            }
            if (field is not null) o[field.Name] = node; else (extra ??= [])[custom!.Name] = node;
        }
        if (extra is not null) o["custom"] = extra;
        return o;
    }

    private static decimal ParseNumber(string text, bool commaDecimals) =>
        decimal.TryParse(text, NumberStyles.Number, commaDecimals ? CultureInfo.GetCultureInfo("id-ID") : CultureInfo.InvariantCulture, out var v) ? v : throw new ValidationException($"'{text}' is not a number.");

    private static DateOnly ParseDate(string text) =>
        DateOnly.TryParseExact(text, ["yyyy-MM-dd", "dd/MM/yyyy", "d/M/yyyy", "dd-MM-yyyy"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : throw new ValidationException($"'{text}' is not a date (use YYYY-MM-DD).");

    /// <summary>Code ↔ id maps, loaded once per referenced type.</summary>
    private sealed class RefCodes(EntityService entities)
    {
        private readonly Dictionary<string, Dictionary<string, Guid>> _ids = [];
        private readonly Dictionary<string, Dictionary<Guid, string>> _codes = [];

        public async Task<Dictionary<string, Guid>> IdsAsync(string key, CancellationToken ct)
        {
            if (_ids.TryGetValue(key, out var map)) return map;
            map = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
            foreach (var x in await entities.LookupAllAsync(key, ct)) map[x.Code] = x.Id;
            return _ids[key] = map;
        }

        public async Task<object?> ToCellAsync(FieldDescriptor f, object? value, CancellationToken ct)
        {
            if (value is Enum e) return e.ToString();
            if (f.Meta.Ref is null || f.Meta.RefByCode || value is not Guid id) return value;
            if (!_codes.TryGetValue(f.Meta.Ref, out var codes)) _codes[f.Meta.Ref] = codes = (await IdsAsync(f.Meta.Ref, ct)).ToDictionary(kv => kv.Value, kv => kv.Key);
            return codes.GetValueOrDefault(id);
        }
    }
}

internal sealed record SheetRow(int Number, object?[] Cells);

internal sealed record Sheet(string[] Header, List<SheetRow> Rows)
{
    public static Sheet From(IXLWorksheet ws)
    {
        var range = ws.RangeUsed() ?? throw new ValidationException("The file has no rows.");
        var width = range.ColumnCount();
        var header = range.Row(1).Cells(1, width).Select(c => c.GetString().Trim()).ToArray();
        var rows = new List<SheetRow>();
        foreach (var r in range.Rows().Skip(1))
        {
            var cells = r.Cells(1, width).Select(c => Read(c.Value)).ToArray();
            if (cells.Any(c => c is not null and not "")) rows.Add(new SheetRow(r.RowNumber(), cells));
        }
        return new Sheet(header, rows);
    }

    private static object? Read(XLCellValue v) =>
        v.IsBlank ? null : v.IsNumber ? (decimal)v.GetNumber() : v.IsBoolean ? v.GetBoolean() : v.IsDateTime ? v.GetDateTime() : v.ToString(CultureInfo.InvariantCulture);
}

public static class Csv
{
    /// <summary>UTF-8 with BOM so Excel detects the encoding. Text that Excel would run as a formula is prefixed with an apostrophe.</summary>
    public static byte[] Write(IEnumerable<string> header, IEnumerable<object?[]> rows)
    {
        var sb = new StringBuilder();
        sb.AppendJoin(',', header.Select(Quote)).Append("\r\n");
        foreach (var r in rows) sb.AppendJoin(',', r.Select(Format)).Append("\r\n");
        return [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(sb.ToString())];
    }

    private static string Format(object? v) => v switch
    {
        null => "",
        bool b => b ? "true" : "false",
        DateOnly d => d.ToString("yyyy-MM-dd"),
        DateTime d => d.ToString("yyyy-MM-dd HH:mm:ss"),
        string s => Quote(s.Length > 0 && s[0] is ('=' or '+' or '-' or '@' or '\t') ? "'" + s : s),
        IFormattable f => f is decimal m ? m.ToString("0.########", CultureInfo.InvariantCulture) : f.ToString(null, CultureInfo.InvariantCulture),
        _ => Quote(v.ToString() ?? "")
    };

    private static string Quote(string s) => s.AsSpan().IndexOfAny(",\"\r\n") >= 0 ? $"\"{s.Replace("\"", "\"\"")}\"" : s;

    /// <summary>Reads comma or semicolon separated text. Semicolons imply the Indonesian number format.</summary>
    internal static (Sheet Sheet, bool CommaDecimals) Read(Stream stream)
    {
        using var reader = new StreamReader(stream, Encoding.UTF8, true);
        var text = reader.ReadToEnd();
        var firstLine = text.AsSpan(0, text.IndexOf('\n') is var i and >= 0 ? i : text.Length);
        var separator = firstLine.Count(';') > firstLine.Count(',') ? ';' : ',';
        var records = new List<(int Line, List<string> Cells)>();
        var cell = new StringBuilder();
        var cells = new List<string>();
        bool quoted = false; int line = 1, start = 1;
        void EndCell() { cells.Add(cell.ToString()); cell.Clear(); }
        void EndRow() { EndCell(); if (cells.Any(c => c.Length > 0)) records.Add((start, cells)); cells = []; }
        for (var p = 0; p < text.Length; p++)
        {
            var c = text[p];
            if (c == '\n') line++;
            if (quoted)
            {
                if (c != '"') cell.Append(c);
                else if (p + 1 < text.Length && text[p + 1] == '"') { cell.Append('"'); p++; }
                else quoted = false;
            }
            else if (c == '"' && cell.Length == 0) quoted = true;
            else if (c == separator) EndCell();
            else if (c == '\n') { EndRow(); start = line; }
            else if (c != '\r') cell.Append(c);
        }
        if (cell.Length > 0 || cells.Count > 0) EndRow();
        if (quoted) throw new ValidationException("A quoted value in the CSV file is not closed.");
        if (records.Count == 0) throw new ValidationException("The file has no rows.");
        var header = records[0].Cells.Select(h => h.Trim()).ToArray();
        var rows = records.Skip(1).Select(r => new SheetRow(r.Line, [.. r.Cells.Select(Unescape)])).ToList();
        return (new Sheet(header, rows), separator == ';');
    }

    private static object? Unescape(string s) => s.Length > 1 && s[0] == '\'' && s[1] is ('=' or '+' or '-' or '@') ? s[1..] : s;
}
