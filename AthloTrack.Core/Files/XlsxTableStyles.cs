using System.IO.Compression;
using System.Xml.Linq;

namespace AthloTrack.Core.Files;

// «Μορφοποίηση ως πίνακα»: the colours of a table's header, stripes, total row and first/last column.
// They aren't on the cells: the sheet names a style, Excel's own (TableStyleMedium7) or the workbook's.
public static partial class XlsxReader
{
    private sealed record Table(int Row, int Col, int LastRow, int LastCol, int HeaderRows, int TotalRows, string? Style,
        bool FirstColumn, bool LastColumn, bool RowStripes, bool ColumnStripes);

    private static IReadOnlyList<Table> Tables(ZipArchive zip, string sheetPath, XElement root)
    {
        var parts = root.Element(S + "tableParts")?.Elements(S + "tablePart").ToList();
        if (parts is null or { Count: 0 }) return [];

        var slash = sheetPath.LastIndexOf('/');
        var folder = sheetPath[..slash];
        var targets = Relationships(zip, $"{folder}/_rels/{sheetPath[(slash + 1)..]}.rels");
        var tables = new List<Table>();
        foreach (var part in parts)
        {
            if (part.Attribute(R + "id")?.Value is not { } id || !targets.TryGetValue(id, out var target)) continue;
            if (Load(zip, Resolve(folder, target))?.Root is not { } t) continue;
            var range = (t.Attribute("ref")?.Value ?? string.Empty).Split(':');
            if (Reference(range[0]) is not { } from || Reference(range[^1]) is not { } to) continue;
            var info = t.Element(S + "tableStyleInfo");
            bool On(string name) => info?.Attribute(name)?.Value is "1" or "true";
            tables.Add(new Table(from.Row, from.Col, to.Row, to.Col,
                (int)(Number(t.Attribute("headerRowCount")?.Value) ?? 1), (int)(Number(t.Attribute("totalsRowCount")?.Value) ?? 0),
                info?.Attribute("name")?.Value, On("showFirstColumn"), On("showLastColumn"), On("showRowStripes"), On("showColumnStripes")));
        }
        return tables;
    }

    /// <summary>«../tables/table1.xml» from the sheet's folder, as a zip path.</summary>
    private static string Resolve(string folder, string target)
    {
        if (target.StartsWith('/')) return target.TrimStart('/');
        var path = folder.Split('/').ToList();
        foreach (var step in target.Split('/'))
        {
            if (step == "..") path.RemoveAt(path.Count - 1);
            else if (step != ".") path.Add(step);
        }
        return string.Join('/', path);
    }

    /// <summary>The table's colours, where the cell has none of its own.</summary>
    private static void ApplyTable(Table table, Dictionary<(int Row, int Col), XlsxCell> cells, Styles styles,
        HashSet<int> hiddenRows, int maxRow, int maxCol)
    {
        if (table.Style is not { } name) return;
        var parts = styles.TableStyles.GetValueOrDefault(name) ?? BuiltInTableStyle(name, styles.Theme);
        if (parts is null) return;

        var stripe = 0; // the visible data row: hidden ones don't count, as in Excel
        for (var r = table.Row; r <= Math.Min(table.LastRow, maxRow); r++)
        {
            var header = r < table.Row + table.HeaderRows;
            var total = r > table.LastRow - table.TotalRows;
            var data = !header && !total;
            for (var c = table.Col; c <= Math.Min(table.LastCol, maxCol); c++)
            {
                // From the weakest part to the strongest.
                var look = new Look();
                void Add(string part)
                {
                    if (parts.TryGetValue(part, out var p))
                        look = new Look(p.Look.Fill ?? look.Fill, p.Look.Color ?? look.Color, p.Look.Bold ?? look.Bold, p.Look.Italic ?? look.Italic);
                }
                void Stripe(string first, string second, int index)
                {
                    var one = parts.TryGetValue(first, out var a) ? a.Size : 1;
                    var two = parts.TryGetValue(second, out var b) ? b.Size : 1;
                    Add(index % (one + two) < one ? first : second);
                }
                Add("wholeTable");
                if (data && table.ColumnStripes) Stripe("firstColumnStripe", "secondColumnStripe", c - table.Col);
                if (data && table.RowStripes) Stripe("firstRowStripe", "secondRowStripe", stripe);
                if (table.LastColumn && c == table.LastCol) Add("lastColumn");
                if (table.FirstColumn && c == table.Col) Add("firstColumn");
                if (header) Add("headerRow");
                if (total) Add("totalRow");
                if (look == new Look()) continue;

                var cell = cells.GetValueOrDefault((r, c));
                if (cell is null && look.Fill is null) continue;
                cell ??= new XlsxCell(string.Empty);
                cells[(r, c)] = cell with
                {
                    Fill = cell.Fill ?? look.Fill,
                    Color = cell.Color is null || cell.Color == styles.DefaultColor ? look.Color ?? cell.Color : cell.Color,
                    Bold = cell.Bold || look.Bold == true,
                    Italic = cell.Italic || look.Italic == true,
                };
            }
            if (data && !hiddenRows.Contains(r)) stripe++;
        }
    }

    /// <summary>
    /// Excel's 60 table styles. Each family repeats in seven colours: black, then the theme's six
    /// accents (TableStyleMedium7 is accent 6, green in Office's theme).
    /// </summary>
    private static Dictionary<string, (Look Look, int Size)>? BuiltInTableStyle(string name, uint[] theme)
    {
        const string prefix = "TableStyle";
        if (!name.StartsWith(prefix)) return null;
        var family = name[prefix.Length..].TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9');
        if (!int.TryParse(name[(prefix.Length + family.Length)..], out var number) || number < 1) return null;

        uint white = theme[0], black = theme[1];
        uint Tint(uint colour, double by) => Styles.Tint(colour, by);
        var grey = Tint(white, -0.15);

        var group = (number - 1) / 7;
        var index = (number - 1) % 7;
        var neutral = index == 0;
        var colour = neutral ? black : theme[3 + index];
        var pale = neutral ? grey : Tint(colour, 0.8);
        var light = neutral ? Tint(white, -0.35) : Tint(colour, 0.6);

        Look? whole = null, head = null, total = null, edge = null, stripe = null;
        switch (family)
        {
            case "Light" when group == 0:
                var ink = neutral ? black : Tint(colour, -0.25);
                (whole, head, total, edge, stripe) = (new(Color: ink), new(Color: ink, Bold: true), new(Color: ink, Bold: true), new(Bold: true), new(pale));
                break;
            case "Light" when group == 1:
                (head, total, edge) = (new(colour, white, true), new(Bold: true), new(Bold: true));
                break;
            case "Light" when group == 2:
                (head, total, edge, stripe) = (new(Bold: true), new(Bold: true), new(Bold: true), new(pale));
                break;
            case "Medium" when group == 0:
                (head, total, edge, stripe) = (new(colour, white, true), new(Bold: true), new(Bold: true), new(pale));
                break;
            case "Medium" when group == 1:
                var solid = new Look(colour, white, true);
                (whole, head, total, edge, stripe) = (new(pale), solid, solid, solid, new(light));
                break;
            case "Medium" when group == 2:
                (head, total, edge, stripe) = (new(colour, white, true), new(Bold: true), new(colour, white, true), new(grey));
                break;
            case "Medium" when group == 3:
                (whole, head, total, edge, stripe) = (new(pale), new(Bold: true), new(Bold: true), new(Bold: true), new(light));
                break;
            case "Dark" when group == 0:
                var ground = neutral ? Tint(black, 0.45) : colour;
                var deep = neutral ? Tint(black, 0.25) : Tint(colour, -0.25);
                (whole, head, total, edge, stripe) = (new(ground, white), new(black, white, true),
                    new(neutral ? Tint(black, 0.15) : Tint(colour, -0.5), white, true), new(deep, white, true), new(deep));
                break;
            case "Dark" when number <= 11: // 8: black; 9–11: two accents each
                var body = index == 0 ? black : theme[4 + (index - 1) * 2];
                var top = index == 0 ? black : theme[5 + (index - 1) * 2];
                (whole, head, total, edge, stripe) = (new(index == 0 ? grey : Tint(body, 0.8)), new(top, white, true), new(Bold: true),
                    new(Bold: true), new(index == 0 ? Tint(white, -0.35) : Tint(body, 0.6)));
                break;
            default:
                return null;
        }

        var parts = new Dictionary<string, (Look, int)>();
        void Put(string part, Look? look)
        {
            if (look is not null) parts[part] = (look, 1);
        }
        Put("wholeTable", whole);
        Put("headerRow", head);
        Put("totalRow", total);
        Put("firstColumn", edge);
        Put("lastColumn", edge);
        Put("firstRowStripe", stripe);
        Put("firstColumnStripe", stripe);
        return parts;
    }
}
