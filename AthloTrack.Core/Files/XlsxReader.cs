using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;

namespace AthloTrack.Core.Files;

/// <summary>An Excel file that can't be shown. The message is for the user.</summary>
public sealed class XlsxException(string message, Exception? inner = null) : Exception(message, inner);

public enum CellAlign { Auto, Left, Center, Right }

/// <summary>One cell as Excel shows it: the formatted text and its look.</summary>
public sealed record XlsxCell(string Text, bool IsNumber = false, bool Bold = false, bool Italic = false,
    uint? Fill = null, uint? Color = null, CellAlign Align = CellAlign.Auto, bool Wrap = false, double FontSize = 11,
    XlsxBorders? Borders = null);

/// <summary>A border line: its thickness in pixels at 100% and its colour (0xRRGGBB).</summary>
public sealed record XlsxLine(double Width, uint Color);

/// <summary>A cell's own border lines (null: none on that side).</summary>
public sealed record XlsxBorders(XlsxLine? Left, XlsxLine? Right, XlsxLine? Top, XlsxLine? Bottom);

/// <summary>Cells merged into one: rows <see cref="Row"/>…+<see cref="Rows"/>, columns likewise (0-based).</summary>
public sealed record XlsxMerge(int Row, int Column, int Rows, int Columns);

/// <summary>A sheet, without its hidden rows and columns.</summary>
public sealed class XlsxSheet
{
    public string Name { get; init; } = string.Empty;

    /// <summary>[row][column]; null is an empty cell.</summary>
    public IReadOnlyList<XlsxCell?[]> Rows { get; init; } = [];

    public int ColumnCount { get; init; }

    /// <summary>Each column's width in Excel's units (characters of the default font).</summary>
    public IReadOnlyList<double> ColumnWidths { get; init; } = [];

    /// <summary>Each row's height in points.</summary>
    public IReadOnlyList<double> RowHeights { get; init; } = [];

    public IReadOnlyList<XlsxMerge> Merges { get; init; } = [];

    /// <summary>Rows and columns frozen in Excel (they stay put while scrolling).</summary>
    public int FrozenRows { get; init; }
    public int FrozenColumns { get; init; }

    /// <summary>Only the first <see cref="XlsxReader.MaxRows"/> rows / <see cref="XlsxReader.MaxColumns"/> columns are kept.</summary>
    public bool Truncated { get; init; }

    public bool IsEmpty => Rows.Count == 0;
}

public sealed class XlsxWorkbook
{
    public IReadOnlyList<XlsxSheet> Sheets { get; init; } = [];
}

/// <summary>
/// Reads an Excel .xlsx file for showing (no library: the zip and its XML, like DocxImport). Values
/// are Excel's last calculated ones, formatted as Excel shows them in Greek: dates dd/MM/yyyy,
/// decimals with a comma; a formula saved without its value (by programs other than Excel) is
/// calculated here (<see cref="Formula"/>). Bold, italic, fill and font colours, alignment, borders
/// and merged cells are kept; hidden sheets, rows and columns are left out.
/// A cell's colour can come, in Excel's order, from a table's style (XlsxTableStyles.cs), its own
/// format or its row's or column's, a number format («[Green]»), and conditional formatting
/// (XlsxConditional.cs).
/// </summary>
public static partial class XlsxReader
{
    public const int MaxRows = 2000;
    public const int MaxColumns = 60;
    public const double DefaultColumnWidth = 8.43;
    public const double DefaultRowHeight = 15;

    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace Pr = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";

    public static XlsxWorkbook Read(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes, writable: false);
        return Read(stream);
    }

    public static XlsxWorkbook Read(Stream stream)
    {
        ZipArchive zip;
        try
        {
            zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
        }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentException or IOException)
        {
            throw new XlsxException("Μόνο αρχεία Excel .xlsx (όχι το παλιό .xls).", ex);
        }

        using (zip)
        {
            try
            {
                return ReadZip(zip);
            }
            catch (XlsxException)
            {
                throw;
            }
            catch (Exception ex) when (ex is System.Xml.XmlException or InvalidDataException or FormatException or IOException)
            {
                throw new XlsxException("Το αρχείο Excel δεν διαβάζεται (ίσως είναι κατεστραμμένο).", ex);
            }
        }
    }

    private static XlsxWorkbook ReadZip(ZipArchive zip)
    {
        var workbook = Load(zip, "xl/workbook.xml") ?? throw new XlsxException("Μόνο αρχεία Excel .xlsx.");
        var targets = Relationships(zip, "xl/_rels/workbook.xml.rels");
        var strings = SharedStrings(Load(zip, "xl/sharedStrings.xml"));
        var theme = ThemeColors(Load(zip, "xl/theme/theme1.xml"));
        var styles = new Styles(Load(zip, "xl/styles.xml"), theme);
        var date1904 = workbook.Root?.Element(S + "workbookPr")?.Attribute("date1904")?.Value is "1" or "true";

        var sheets = new List<XlsxSheet>();
        foreach (var sheet in workbook.Root?.Element(S + "sheets")?.Elements(S + "sheet") ?? [])
        {
            if (sheet.Attribute("state")?.Value is "hidden" or "veryHidden") continue;
            var id = sheet.Attribute(R + "id")?.Value;
            if (id is null || !targets.TryGetValue(id, out var target)) continue;
            var path = PartPath(target);
            var doc = Load(zip, path);
            if (doc?.Root is null) continue; // a chart sheet
            sheets.Add(ReadSheet(sheet.Attribute("name")?.Value ?? "Φύλλο", doc.Root, strings, styles, date1904,
                Tables(zip, path, doc.Root)));
        }
        if (sheets.Count == 0) throw new XlsxException("Το αρχείο Excel δεν έχει φύλλα για εμφάνιση.");
        return new XlsxWorkbook { Sheets = sheets };
    }

    // ---- a sheet ----

    private static XlsxSheet ReadSheet(string name, XElement root, IReadOnlyList<string> strings, Styles styles, bool date1904,
        IReadOnlyList<Table> tables)
    {
        var cells = new Dictionary<(int Row, int Col), XlsxCell>();
        // For formulas: each cell's value (double, string or bool), and formulas saved without one.
        var values = new Dictionary<(int Row, int Col), object>();
        var formulas = new Dictionary<(int Row, int Col), (string Text, Style Style)>();
        // Cells the file lists (one without a format of its own doesn't take its row's or column's),
        // and whole rows' formats.
        var listed = new HashSet<(int Row, int Col)>();
        var rowStyles = new Dictionary<int, Style>();
        var hiddenRows = new HashSet<int>();
        var heights = new Dictionary<int, double>();
        var maxRow = -1;
        var maxCol = -1;
        var truncated = false;

        var format = root.Element(S + "sheetFormatPr");
        var defaultWidth = Number(format?.Attribute("defaultColWidth")?.Value)
            ?? (Number(format?.Attribute("baseColWidth")?.Value) is { } b ? b + 0.71 : DefaultColumnWidth);
        var defaultHeight = Number(format?.Attribute("defaultRowHeight")?.Value) ?? DefaultRowHeight;

        var nextRow = 0;
        foreach (var row in root.Element(S + "sheetData")?.Elements(S + "row") ?? [])
        {
            var r = (int?)Number(row.Attribute("r")?.Value) - 1 ?? nextRow;
            nextRow = r + 1;
            if (r >= MaxRows) { truncated = true; break; }
            if (row.Attribute("hidden")?.Value is "1" or "true") hiddenRows.Add(r);
            if (row.Attribute("customHeight")?.Value is "1" or "true" && Number(row.Attribute("ht")?.Value) is { } ht) heights[r] = ht;
            if (row.Attribute("customFormat")?.Value is "1" or "true" && Number(row.Attribute("s")?.Value) is { } rs) rowStyles[r] = styles.Get((int)rs);

            var nextCol = 0;
            foreach (var c in row.Elements(S + "c"))
            {
                var col = Reference(c.Attribute("r")?.Value)?.Col ?? nextCol;
                nextCol = col + 1;
                if (col >= MaxColumns) { truncated = true; continue; }
                listed.Add((r, col));
                var cell = Cell(c, strings, styles, date1904, out var raw, out var formula);
                if (raw is not null) values[(r, col)] = raw;
                if (formula is not null) formulas[(r, col)] = formula.Value;
                if (cell is null && formula is null) continue;
                if (cell is not null) cells[(r, col)] = cell;
                maxRow = Math.Max(maxRow, r);
                maxCol = Math.Max(maxCol, col);
            }
        }

        var calc = new Formula.Sheet(values, formulas.ToDictionary(f => f.Key, f => f.Value.Text));

        // Formulas without a saved value: calculated from the other cells.
        if (formulas.Count > 0)
        {
            foreach (var ((r, col), (text, style)) in formulas)
            {
                var result = calc.ValueAt(r, col);
                var shown = result switch
                {
                    double d => NumberFormat.Format(d, style.FormatCode, date1904, out _),
                    bool yes => yes ? "ΑΛΗΘΕΣ" : "ΨΕΥΔΕΣ",
                    string t => t,
                    _ => string.Empty,
                };
                if (shown.Length == 0 && style.Fill is null && style.Borders is null) continue;
                cells[(r, col)] = new XlsxCell(shown, result is double, style.Bold, style.Italic, style.Fill,
                    result is double n ? NumberFormat.Color(n, style.FormatCode) ?? style.Color : style.Color,
                    style.Align, style.Wrap, style.FontSize, style.Borders);
            }
        }

        // Colours set elsewhere than on the cell itself.
        foreach (var table in tables)
        {
            maxRow = Math.Max(maxRow, Math.Min(table.LastRow, MaxRows - 1));
            maxCol = Math.Max(maxCol, Math.Min(table.LastCol, MaxColumns - 1));
        }
        FillFromRowsAndColumns(root, cells, listed, rowStyles, styles, maxRow, maxCol);
        foreach (var table in tables) ApplyTable(table, cells, styles, hiddenRows, maxRow, maxCol);
        ApplyConditionalFormats(root, cells, calc, styles, maxRow, maxCol);

        var merges = new List<XlsxMerge>();
        foreach (var m in root.Element(S + "mergeCells")?.Elements(S + "mergeCell") ?? [])
        {
            var parts = (m.Attribute("ref")?.Value ?? string.Empty).Split(':');
            if (parts.Length != 2 || Reference(parts[0]) is not { } from || Reference(parts[1]) is not { } to) continue;
            if (from.Row >= MaxRows || from.Col >= MaxColumns || !cells.ContainsKey((from.Row, from.Col))) continue;
            merges.Add(new XlsxMerge(from.Row, from.Col, Math.Min(to.Row, MaxRows - 1) - from.Row + 1,
                Math.Min(to.Col, MaxColumns - 1) - from.Col + 1));
        }

        // Columns: widths and hidden ones.
        var widths = new Dictionary<int, double>();
        var hiddenCols = new HashSet<int>();
        foreach (var c in root.Element(S + "cols")?.Elements(S + "col") ?? [])
        {
            var min = (int)(Number(c.Attribute("min")?.Value) ?? 1) - 1;
            var max = Math.Min((int)(Number(c.Attribute("max")?.Value) ?? min + 1) - 1, MaxColumns - 1);
            var width = Number(c.Attribute("width")?.Value);
            var hidden = c.Attribute("hidden")?.Value is "1" or "true";
            for (var i = min; i <= max; i++)
            {
                if (width is { } w) widths[i] = w;
                if (hidden) hiddenCols.Add(i);
            }
        }

        foreach (var m in merges)
        {
            maxRow = Math.Max(maxRow, m.Row + m.Rows - 1);
            maxCol = Math.Max(maxCol, m.Column + m.Columns - 1);
        }

        // Frozen panes.
        var pane = root.Element(S + "sheetViews")?.Element(S + "sheetView")?.Element(S + "pane");
        var frozen = pane?.Attribute("state")?.Value is "frozen" or "frozenSplit";
        var frozenRows = frozen ? (int)(Number(pane!.Attribute("ySplit")?.Value) ?? 0) : 0;
        var frozenCols = frozen ? (int)(Number(pane!.Attribute("xSplit")?.Value) ?? 0) : 0;

        // Keep only what's visible, and renumber.
        var rowMap = new int[maxRow + 1];
        var colMap = new int[maxCol + 1];
        var rowCount = 0;
        var colCount = 0;
        var rowHeights = new List<double>();
        var colWidths = new List<double>();
        for (var r = 0; r <= maxRow; r++)
        {
            rowMap[r] = hiddenRows.Contains(r) ? -1 : rowCount++;
            if (rowMap[r] >= 0) rowHeights.Add(heights.TryGetValue(r, out var h) ? h : defaultHeight);
        }
        for (var c = 0; c <= maxCol; c++)
        {
            var w = widths.TryGetValue(c, out var cw) ? cw : defaultWidth;
            colMap[c] = hiddenCols.Contains(c) || w <= 0 ? -1 : colCount++;
            if (colMap[c] >= 0) colWidths.Add(w);
        }

        var rows = new XlsxCell?[rowCount][];
        for (var i = 0; i < rowCount; i++) rows[i] = new XlsxCell?[colCount];
        foreach (var ((r, c), cell) in cells)
        {
            if (rowMap[r] >= 0 && colMap[c] >= 0) rows[rowMap[r]][colMap[c]] = cell;
        }

        var visibleMerges = new List<XlsxMerge>();
        foreach (var m in merges)
        {
            int Count(int[] map, int from, int length)
            {
                var n = 0;
                for (var i = from; i < from + length && i < map.Length; i++) if (map[i] >= 0) n++;
                return n;
            }
            if (rowMap[m.Row] < 0 || colMap[m.Column] < 0) continue;
            var rs = Count(rowMap, m.Row, m.Rows);
            var cs = Count(colMap, m.Column, m.Columns);
            if (rs * cs > 1) visibleMerges.Add(new XlsxMerge(rowMap[m.Row], colMap[m.Column], rs, cs));
        }

        int Visible(int[] map, int count)
        {
            var n = 0;
            for (var i = 0; i < count && i < map.Length; i++) if (map[i] >= 0) n++;
            return n;
        }

        return new XlsxSheet
        {
            Name = name,
            Rows = rows,
            ColumnCount = colCount,
            ColumnWidths = colWidths,
            RowHeights = rowHeights,
            Merges = visibleMerges,
            FrozenRows = Math.Min(Visible(rowMap, frozenRows), 10),
            FrozenColumns = Math.Min(Visible(colMap, frozenCols), 3),
            Truncated = truncated,
        };
    }

    /// <param name="raw">The value for formulas: double, string or bool (null: empty).</param>
    /// <param name="formula">A formula saved without its value: calculated later.</param>
    /// <summary>A whole row's or column's fill and borders, on the cells the file doesn't list.</summary>
    private static void FillFromRowsAndColumns(XElement root, Dictionary<(int Row, int Col), XlsxCell> cells,
        HashSet<(int Row, int Col)> listed, Dictionary<int, Style> rowStyles, Styles styles, int maxRow, int maxCol)
    {
        var colStyles = new Dictionary<int, Style>();
        foreach (var c in root.Element(S + "cols")?.Elements(S + "col") ?? [])
        {
            if (Number(c.Attribute("style")?.Value) is not { } s) continue;
            var min = (int)(Number(c.Attribute("min")?.Value) ?? 1) - 1;
            var max = Math.Min((int)(Number(c.Attribute("max")?.Value) ?? min + 1) - 1, maxCol);
            for (var i = min; i <= max; i++) colStyles[i] = styles.Get((int)s);
        }
        if (colStyles.Count == 0 && rowStyles.Count == 0) return;
        for (var r = 0; r <= maxRow; r++)
        {
            var ofRow = rowStyles.GetValueOrDefault(r);
            for (var c = 0; c <= maxCol; c++)
            {
                if (listed.Contains((r, c)) || (ofRow ?? colStyles.GetValueOrDefault(c)) is not { } style) continue;
                if (style.Fill is null && style.Borders is null) continue;
                cells[(r, c)] = new XlsxCell(string.Empty, Fill: style.Fill, Borders: style.Borders);
            }
        }
    }

    private static XlsxCell? Cell(XElement c, IReadOnlyList<string> strings, Styles styles, bool date1904,
        out object? raw, out (string Text, Style Style)? formula)
    {
        var style = styles.Get((int)(Number(c.Attribute("s")?.Value) ?? 0));
        var type = c.Attribute("t")?.Value;
        var value = c.Element(S + "v")?.Value;
        string text;
        var isNumber = false;
        var color = style.Color;
        raw = null;
        formula = null;

        if (string.IsNullOrEmpty(value) && type is not ("inlineStr" or "s") && c.Element(S + "f") is { } f
            && !string.IsNullOrWhiteSpace(f.Value))
        {
            formula = (f.Value, style);
            return null;
        }

        switch (type)
        {
            case "s":
                text = int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) && i >= 0 && i < strings.Count
                    ? strings[i] : string.Empty;
                raw = text;
                break;
            case "inlineStr":
                text = c.Element(S + "is") is { } inline ? RichText(inline) : string.Empty;
                raw = text;
                break;
            case "str":
            case "e":
                text = value ?? string.Empty;
                raw = text;
                break;
            case "b":
                text = value == "1" ? "ΑΛΗΘΕΣ" : "ΨΕΥΔΕΣ";
                raw = value == "1";
                break;
            default: // a number (or a date stored as one)
                if (Number(value) is not { } number)
                {
                    text = string.Empty;
                    break;
                }
                text = NumberFormat.Format(number, style.FormatCode, date1904, out _);
                color = NumberFormat.Color(number, style.FormatCode) ?? color;
                isNumber = true;
                raw = number;
                break;
        }

        // An empty cell with only a fill or borders still shows (coloured bands, boxes to fill in).
        if (text.Length == 0 && style.Fill is null && style.Borders is null) return null;
        return new XlsxCell(text, isNumber, style.Bold, style.Italic, style.Fill, color, style.Align, style.Wrap, style.FontSize,
            style.Borders);
    }

    // ---- shared parts ----

    private static IReadOnlyList<string> SharedStrings(XDocument? doc)
    {
        if (doc?.Root is null) return [];
        return doc.Root.Elements(S + "si").Select(RichText).ToList();
    }

    /// <summary>A string item's text: its runs in order, without the phonetic guides (rPh).</summary>
    private static string RichText(XElement item)
    {
        var sb = new StringBuilder();
        foreach (var t in item.Descendants(S + "t"))
        {
            if (t.Parent?.Name == S + "rPh") continue;
            sb.Append(t.Value);
        }
        return sb.ToString().Replace("\r\n", "\n");
    }

    private static Dictionary<string, string> Relationships(ZipArchive zip, string path)
    {
        var map = new Dictionary<string, string>();
        foreach (var r in Load(zip, path)?.Root?.Elements(Pr + "Relationship") ?? [])
        {
            if (r.Attribute("Id")?.Value is { } id && r.Attribute("Target")?.Value is { } target) map[id] = target;
        }
        return map;
    }

    /// <summary>A workbook relationship's target as a zip path: "worksheets/sheet1.xml" or "/xl/worksheets/sheet1.xml".</summary>
    private static string PartPath(string target) =>
        target.StartsWith('/') ? target.TrimStart('/') : "xl/" + target;

    /// <summary>The theme's colours in Excel's theme index order (lt1, dk1, lt2, dk2, accent1–6, hlink, folHlink).</summary>
    private static uint[] ThemeColors(XDocument? doc)
    {
        var scheme = doc?.Root?.Descendants(A + "clrScheme").FirstOrDefault();
        if (scheme is null) return [0xFFFFFF, 0x000000, 0xE7E6E6, 0x44546A, 0x4472C4, 0xED7D31, 0xA5A5A5, 0xFFC000, 0x5B9BD5, 0x70AD47, 0x0563C1, 0x954F72];
        uint Of(string name)
        {
            var e = scheme.Element(A + name);
            var hex = e?.Element(A + "srgbClr")?.Attribute("val")?.Value ?? e?.Element(A + "sysClr")?.Attribute("lastClr")?.Value;
            return uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v) ? v : 0;
        }
        return [Of("lt1"), Of("dk1"), Of("lt2"), Of("dk2"), Of("accent1"), Of("accent2"), Of("accent3"),
            Of("accent4"), Of("accent5"), Of("accent6"), Of("hlink"), Of("folHlink")];
    }

    private static XDocument? Load(ZipArchive zip, string path)
    {
        var entry = zip.GetEntry(path) ?? zip.Entries.FirstOrDefault(e => string.Equals(e.FullName, path, StringComparison.OrdinalIgnoreCase));
        if (entry is null) return null;
        using var s = entry.Open();
        return XDocument.Load(s);
    }

    private static double? Number(string? s) =>
        double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;

    /// <summary>"B12" → row 11, column 1.</summary>
    public static (int Row, int Col)? Reference(string? r)
    {
        if (string.IsNullOrEmpty(r)) return null;
        var col = 0;
        var i = 0;
        for (; i < r.Length && char.IsAsciiLetter(r[i]); i++) col = col * 26 + (char.ToUpperInvariant(r[i]) - 'A' + 1);
        if (i == 0 || i == r.Length || !int.TryParse(r.AsSpan(i), NumberStyles.None, CultureInfo.InvariantCulture, out var row) || row < 1)
            return null;
        return (row - 1, col - 1);
    }

    // ---- styles ----

    private sealed record Style(string FormatCode, bool Bold, bool Italic, uint? Fill, uint? Color, CellAlign Align, bool Wrap,
        double FontSize, XlsxBorders? Borders = null);

    /// <summary>What a conditional or table format changes on a cell; null leaves it as it is.</summary>
    private sealed record Look(uint? Fill = null, uint? Color = null, bool? Bold = null, bool? Italic = null);

    private sealed class Styles
    {
        private static uint? Hex(string? hex) =>
            hex is { Length: >= 6 } && uint.TryParse(hex[^6..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v) ? v : null;

        private static readonly Style Plain = new("General", false, false, null, null, CellAlign.Auto, false, 11);
        private readonly List<Style> _xfs = [];
        private readonly uint[] _palette = Indexed;

        public uint[] Theme { get; }

        /// <summary>The partial formats of conditional formatting and table styles.</summary>
        public IReadOnlyList<Look> Dxfs { get; } = [];

        /// <summary>The workbook's own table styles: each part's look by its name («headerRow», …).</summary>
        public IReadOnlyDictionary<string, Dictionary<string, (Look Look, int Size)>> TableStyles { get; } =
            new Dictionary<string, Dictionary<string, (Look, int)>>();

        /// <summary>The usual text colour: a cell with it has no colour of its own (a table's shows).</summary>
        public uint? DefaultColor { get; }

        public Styles(XDocument? doc, uint[] theme)
        {
            Theme = theme;
            var root = doc?.Root;
            if (root is null) return;

            // A workbook can replace Excel's 64 indexed colours.
            if (root.Element(S + "colors")?.Element(S + "indexedColors") is { } own)
            {
                _palette = (uint[])Indexed.Clone();
                var i = 0;
                foreach (var c in own.Elements(S + "rgbColor"))
                {
                    if (i < _palette.Length && Hex(c.Attribute("rgb")?.Value) is { } v) _palette[i] = v;
                    i++;
                }
            }

            var formats = new Dictionary<int, string>();
            foreach (var f in root.Element(S + "numFmts")?.Elements(S + "numFmt") ?? [])
            {
                if (Number(f.Attribute("numFmtId")?.Value) is { } id) formats[(int)id] = f.Attribute("formatCode")?.Value ?? "General";
            }

            var fonts = (root.Element(S + "fonts")?.Elements(S + "font") ?? []).Select(f => (
                Bold: f.Element(S + "b") is { } b && b.Attribute("val")?.Value is not ("0" or "false"),
                Italic: f.Element(S + "i") is { } it && it.Attribute("val")?.Value is not ("0" or "false"),
                Color: Colour(f.Element(S + "color")),
                Size: Number(f.Element(S + "sz")?.Attribute("val")?.Value) ?? 11)).ToList();

            DefaultColor = fonts.Count > 0 ? fonts[0].Color : null;

            var fills = (root.Element(S + "fills")?.Elements(S + "fill") ?? []).Select(f => FillOf(f, dxf: false)).ToList();

            var borders = (root.Element(S + "borders")?.Elements(S + "border") ?? []).Select(b =>
            {
                XlsxLine? Side(string name) => Line(b.Element(S + name));
                var all = new XlsxBorders(Side("left"), Side("right"), Side("top"), Side("bottom"));
                return all is { Left: null, Right: null, Top: null, Bottom: null } ? null : all;
            }).ToList();

            foreach (var xf in root.Element(S + "cellXfs")?.Elements(S + "xf") ?? [])
            {
                var numFmt = (int)(Number(xf.Attribute("numFmtId")?.Value) ?? 0);
                var border = (int)(Number(xf.Attribute("borderId")?.Value) ?? 0);
                var font = (int)(Number(xf.Attribute("fontId")?.Value) ?? 0);
                var fill = (int)(Number(xf.Attribute("fillId")?.Value) ?? 0);
                var alignment = xf.Element(S + "alignment");
                var f = font < fonts.Count ? fonts[font] : default;
                _xfs.Add(new Style(
                    formats.TryGetValue(numFmt, out var code) ? code : NumberFormat.BuiltIn(numFmt),
                    f.Bold, f.Italic,
                    fill < fills.Count ? fills[fill] : null,
                    f.Color,
                    alignment?.Attribute("horizontal")?.Value switch
                    {
                        "left" => CellAlign.Left,
                        "center" or "centerContinuous" => CellAlign.Center,
                        "right" => CellAlign.Right,
                        _ => CellAlign.Auto,
                    },
                    alignment?.Attribute("wrapText")?.Value is "1" or "true",
                    f.Size > 0 ? f.Size : 11,
                    border < borders.Count ? borders[border] : null));
            }

            Dxfs = (root.Element(S + "dxfs")?.Elements(S + "dxf") ?? []).Select(LookOf).ToList();
            var tableStyles = new Dictionary<string, Dictionary<string, (Look, int)>>();
            foreach (var t in root.Element(S + "tableStyles")?.Elements(S + "tableStyle") ?? [])
            {
                var parts = new Dictionary<string, (Look, int)>();
                foreach (var e in t.Elements(S + "tableStyleElement"))
                {
                    if (e.Attribute("type")?.Value is { } part && Number(e.Attribute("dxfId")?.Value) is { } id && id < Dxfs.Count)
                        parts[part] = (Dxfs[(int)id], Math.Max(1, (int)(Number(e.Attribute("size")?.Value) ?? 1)));
                }
                if (t.Attribute("name")?.Value is { } name) tableStyles[name] = parts;
            }
            TableStyles = tableStyles;
        }

        /// <summary>A partial format («dxf»): only what it sets.</summary>
        public Look LookOf(XElement dxf)
        {
            static bool? On(XElement? e) => e is null ? null : e.Attribute("val")?.Value is not ("0" or "false");
            var font = dxf.Elements().FirstOrDefault(e => e.Name.LocalName == "font");
            var fill = dxf.Elements().FirstOrDefault(e => e.Name.LocalName == "fill");
            return new Look(
                fill is null ? null : FillOf(fill, dxf: true),
                Colour(font?.Element(S + "color")),
                On(font?.Element(S + "b")), On(font?.Element(S + "i")));
        }

        /// <summary>
        /// A fill as one colour. A solid cell fill is its fgColor; in a partial format it is the bgColor.
        /// A pattern shows as its background, a gradient as its first colour.
        /// </summary>
        private uint? FillOf(XElement fill, bool dxf)
        {
            if (fill.Element(S + "gradientFill") is { } gradient)
                return Colour(gradient.Elements(S + "stop").FirstOrDefault()?.Element(S + "color"));
            var p = fill.Element(S + "patternFill");
            var type = p?.Attribute("patternType")?.Value;
            if (p is null || type == "none" || (type is null && !dxf)) return null;
            var fore = Colour(p.Element(S + "fgColor"));
            var back = Colour(p.Element(S + "bgColor"));
            return dxf || type != "solid" ? back ?? fore : fore ?? back;
        }

        /// <summary>One side of a border: thin 1 px, medium 2, thick 3, double 3, hair ½; automatic colour is black.</summary>
        private XlsxLine? Line(XElement? side)
        {
            var width = side?.Attribute("style")?.Value switch
            {
                null or "none" => 0,
                "hair" => 0.5,
                "medium" or "mediumDashed" or "mediumDashDot" or "mediumDashDotDot" or "slantDashDot" => 2,
                "thick" or "double" => 3,
                _ => 1, // thin, dotted, dashed, dashDot, dashDotDot
            };
            return width > 0 ? new XlsxLine(width, Colour(side!.Element(S + "color")) ?? 0x000000) : null;
        }

        public Style Get(int index) => index >= 0 && index < _xfs.Count ? _xfs[index] : Plain;

        /// <summary>An rgb, theme (with tint) or indexed colour as 0xRRGGBB; automatic and system colours are null.</summary>
        public uint? Colour(XElement? e)
        {
            if (e is null || e.Attribute("auto")?.Value is "1" or "true") return null;
            uint? rgb = null;
            if (Hex(e.Attribute("rgb")?.Value) is { } v) rgb = v;
            else if (Number(e.Attribute("theme")?.Value) is { } t && t >= 0 && t < Theme.Length) rgb = Theme[(int)t];
            else if (Number(e.Attribute("indexed")?.Value) is { } ix && ix >= 0 && ix < _palette.Length) rgb = _palette[(int)ix];
            if (rgb is null) return null;
            return Number(e.Attribute("tint")?.Value) is { } tint && tint != 0 ? Tint(rgb.Value, tint) : rgb;
        }

        /// <summary>Excel's tint: lighter (positive) or darker (negative), on the colour's lightness.</summary>
        internal static uint Tint(uint rgb, double tint)
        {
            double r = (rgb >> 16 & 0xFF) / 255.0, g = (rgb >> 8 & 0xFF) / 255.0, b = (rgb & 0xFF) / 255.0;
            var max = Math.Max(r, Math.Max(g, b));
            var min = Math.Min(r, Math.Min(g, b));
            var l = (max + min) / 2;
            double h = 0, s = 0;
            if (max != min)
            {
                var d = max - min;
                s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
                h = max == r ? (g - b) / d + (g < b ? 6 : 0) : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
                h /= 6;
            }
            l = tint < 0 ? l * (1 + tint) : l * (1 - tint) + tint;
            double Hue(double p, double q, double x)
            {
                if (x < 0) x += 1;
                if (x > 1) x -= 1;
                return x < 1 / 6.0 ? p + (q - p) * 6 * x : x < 0.5 ? q : x < 2 / 3.0 ? p + (q - p) * (2 / 3.0 - x) * 6 : p;
            }
            double nr = l, ng = l, nb = l;
            if (s != 0)
            {
                var q = l < 0.5 ? l * (1 + s) : l + s - l * s;
                var p = 2 * l - q;
                nr = Hue(p, q, h + 1 / 3.0);
                ng = Hue(p, q, h);
                nb = Hue(p, q, h - 1 / 3.0);
            }
            uint To(double x) => (uint)Math.Clamp(Math.Round(x * 255), 0, 255);
            return To(nr) << 16 | To(ng) << 8 | To(nb);
        }

        /// <summary>Excel's legacy palette (indexed colours).</summary>
        private static readonly uint[] Indexed =
        [
            0x000000, 0xFFFFFF, 0xFF0000, 0x00FF00, 0x0000FF, 0xFFFF00, 0xFF00FF, 0x00FFFF,
            0x000000, 0xFFFFFF, 0xFF0000, 0x00FF00, 0x0000FF, 0xFFFF00, 0xFF00FF, 0x00FFFF,
            0x800000, 0x008000, 0x000080, 0x808000, 0x800080, 0x008080, 0xC0C0C0, 0x808080,
            0x9999FF, 0x993366, 0xFFFFCC, 0xCCFFFF, 0x660066, 0xFF8080, 0x0066CC, 0xCCCCFF,
            0x000080, 0xFF00FF, 0xFFFF00, 0x00FFFF, 0x800080, 0x800000, 0x008080, 0x0000FF,
            0x00CCFF, 0xCCFFFF, 0xCCFFCC, 0xFFFF99, 0x99CCFF, 0xFF99CC, 0xCC99FF, 0xFFCC99,
            0x3366FF, 0x33CCCC, 0x99CC00, 0xFFCC00, 0xFF9900, 0xFF6600, 0x666699, 0x969696,
            0x003366, 0x339966, 0x003300, 0x333300, 0x993300, 0x993366, 0x333399, 0x333333,
        ];
    }
}

/// <summary>Excel's number formats, as far as showing a value goes (Greek: comma decimals, dd/MM/yyyy).</summary>
public static class NumberFormat
{
    private static readonly CultureInfo Greek = CultureInfo.GetCultureInfo("el-GR");

    public static string BuiltIn(int id) => id switch
    {
        1 => "0",
        2 => "0.00",
        3 => "#,##0",
        4 => "#,##0.00",
        9 => "0%",
        10 => "0.00%",
        11 => "0.00E+00",
        14 => "dd/mm/yyyy",
        15 => "d-mmm-yy",
        16 => "d-mmm",
        17 => "mmm-yy",
        18 => "h:mm AM/PM",
        19 => "h:mm:ss AM/PM",
        20 => "h:mm",
        21 => "h:mm:ss",
        22 => "dd/mm/yyyy h:mm",
        37 or 38 => "#,##0 ;(#,##0)",
        39 or 40 => "#,##0.00;(#,##0.00)",
        45 => "mm:ss",
        46 => "[h]:mm:ss",
        47 => "mm:ss.0",
        48 => "##0.0E+0",
        49 => "@",
        _ => "General",
    };

    public static string Format(double value, string code, bool date1904, out bool isDate)
    {
        isDate = false;
        // The positive section only (negatives keep their minus sign).
        var section = FirstSection(code, value);
        var plain = Plain(section);

        if (plain is "general" or "" or "@") return General(value);

        if (IsDateFormat(plain))
        {
            isDate = true;
            return Date(value, plain, section.Contains("[h", StringComparison.OrdinalIgnoreCase), date1904);
        }

        if (plain.Contains('e')) return value.ToString("0.00E+00", Greek);

        var percent = plain.Contains('%');
        var v = percent ? value * 100 : value;
        var decimals = Decimals(plain);
        var grouping = plain.Contains(',') && plain.IndexOf(',') < (plain.IndexOf('.') < 0 ? plain.Length : plain.IndexOf('.'));
        var pattern = (grouping ? "#,##0" : "0") + (decimals > 0 ? "." + new string('0', decimals) : string.Empty);
        var text = v.ToString(pattern, Greek);
        if (section.Contains('€')) text += " €";
        else if (section.Contains('$')) text = "$" + text;
        return percent ? text + "%" : text;
    }

    /// <summary>Like Excel's General: up to 10 decimals, no float noise.</summary>
    private static string General(double value)
    {
        var abs = Math.Abs(value);
        if (abs != 0 && (abs >= 1e11 || abs < 1e-9)) return value.ToString("0.#####E+00", Greek);
        return Math.Round(value, 10).ToString("0.##########", Greek);
    }

    /// <summary>The text colour a format sets: «[Green]0;[Red]-0», «[Color10]». Null: none.</summary>
    public static uint? Color(double value, string code)
    {
        if (!code.Contains('[')) return null;
        foreach (System.Text.RegularExpressions.Match m in Bracket.Matches(FirstSection(code, value)))
        {
            var name = m.Groups[1].Value.ToLowerInvariant();
            uint? colour = name switch
            {
                "black" => 0x000000,
                "blue" => 0x0000FF,
                "cyan" => 0x00FFFF,
                "green" or "color10" or "color 10" => name == "green" ? 0x00FF00u : 0x008000u,
                "magenta" => 0xFF00FF,
                "red" => 0xFF0000,
                "yellow" => 0xFFFF00,
                "white" => 0xFFFFFF,
                _ => null,
            };
            if (colour is not null) return colour;
        }
        return null;
    }

    private static readonly System.Text.RegularExpressions.Regex Bracket = new(@"\[([^\]]+)\]");
    private static readonly System.Text.RegularExpressions.Regex Condition = new(@"\[(<=|>=|<>|<|>|=)\s*(-?[0-9.]+)\]");

    private static string FirstSection(string code, double value)
    {
        var sections = Split(code);
        // «[>=5][Green]0;[Red]0»: the first section whose condition holds, else the last one.
        if (sections.Count > 1 && Condition.IsMatch(code))
        {
            foreach (var s in sections)
            {
                if (Condition.Match(s) is not { Success: true } m) return s;
                if (Formula.Matches(value, double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture), m.Groups[1].Value)) return s;
            }
            return sections[^1];
        }
        if (value < 0 && sections.Count > 1) return sections[1];
        if (value == 0 && sections.Count > 2) return sections[2];
        return sections[0];
    }

    private static List<string> Split(string code)
    {
        var parts = new List<string>();
        var sb = new StringBuilder();
        var quoted = false;
        foreach (var ch in code)
        {
            if (ch == '"') quoted = !quoted;
            if (ch == ';' && !quoted)
            {
                parts.Add(sb.ToString());
                sb.Clear();
                continue;
            }
            sb.Append(ch);
        }
        parts.Add(sb.ToString());
        return parts;
    }

    /// <summary>The format without quoted text, escapes, [colours]/[$-locale] and padding: what decides its kind.</summary>
    private static string Plain(string section)
    {
        var sb = new StringBuilder();
        for (var i = 0; i < section.Length; i++)
        {
            var ch = section[i];
            if (ch == '"')
            {
                var end = section.IndexOf('"', i + 1);
                i = end < 0 ? section.Length : end;
                continue;
            }
            if (ch is '\\' or '_' or '*') { i++; continue; }
            if (ch == '[')
            {
                var end = section.IndexOf(']', i + 1);
                var inside = end < 0 ? string.Empty : section[(i + 1)..end].ToLowerInvariant();
                // [h], [mm], [ss]: elapsed time; keep them as time letters.
                if (inside.Length > 0 && inside.All(c => c is 'h' or 'm' or 's')) sb.Append(inside);
                i = end < 0 ? section.Length : end;
                continue;
            }
            sb.Append(char.ToLowerInvariant(ch));
        }
        return sb.ToString().Trim();
    }

    private static bool IsDateFormat(string plain) => plain.Any(c => c is 'd' or 'y' or 'h' or 's') ||
        (plain.Contains('m') && !plain.Any(c => c is '0' or '#'));

    private static int Decimals(string plain)
    {
        var dot = plain.IndexOf('.');
        if (dot < 0) return 0;
        var n = 0;
        for (var i = dot + 1; i < plain.Length && plain[i] is '0' or '#' or '?'; i++) n++;
        return n;
    }

    private static string Date(double serial, string plain, bool elapsed, bool date1904)
    {
        var hasDate = plain.Contains('d') || plain.Contains('y') || (plain.Contains('m') && !plain.Contains('h') && !plain.Contains('s'));
        var hasTime = plain.Contains('h') || plain.Contains('s');
        // Elapsed time ([h]:mm): hours beyond a day.
        if (elapsed)
        {
            var total = TimeSpan.FromDays(serial);
            var hours = (int)Math.Floor(total.TotalHours);
            return plain.Contains('s') ? $"{hours}:{total.Minutes:00}:{total.Seconds:00}" : $"{hours}:{total.Minutes:00}";
        }
        DateTime at;
        try
        {
            at = (date1904 ? new DateTime(1904, 1, 1) : new DateTime(1899, 12, 30)).AddDays(serial);
        }
        catch (ArgumentOutOfRangeException)
        {
            return General(serial);
        }
        // Times are shown to the second only if the format has seconds.
        var time = plain.Contains('s') ? at.ToString("HH:mm:ss", Greek) : at.ToString("HH:mm", Greek);
        if (hasDate && hasTime) return at.ToString("dd/MM/yyyy", Greek) + " " + time;
        if (hasTime) return plain.Contains('h') ? time : at.ToString("mm:ss", Greek);
        if (!plain.Contains('d')) return at.ToString("MM/yyyy", Greek); // mmm-yy
        if (!plain.Contains('y')) return at.ToString("dd/MM", Greek); // d-mmm
        return at.ToString("dd/MM/yyyy", Greek);
    }
}
