using System.Globalization;
using System.Xml.Linq;

namespace AthloTrack.Core.Files;

// «Μορφοποίηση υπό όρους»: colours Excel works out from the cells' values each time it opens the file.
// Icon sets and data bars are not shown; a rule that can't be worked out is skipped, never guessed.
public static partial class XlsxReader
{
    /// <summary>Extended rules (newer Excel keeps some here, with their format inside).</summary>
    private static readonly XNamespace X14 = "http://schemas.microsoft.com/office/spreadsheetml/2009/9/main";
    private static readonly XNamespace Xm = "http://schemas.microsoft.com/office/excel/2006/main";

    /// <summary>At most this many cell checks, so a huge sheet with many rules still opens quickly.</summary>
    private const int MaxRuleChecks = 400_000;

    private sealed record Area(int Row, int Col, int LastRow, int LastCol);

    private sealed record Rule(XElement Xml, IReadOnlyList<Area> Areas, IReadOnlyList<string> Formulas, Look? Look, int Priority, bool Stop)
    {
        public string Type => Xml.Attribute("type")?.Value ?? string.Empty;
        public string? this[string attribute] => Xml.Attribute(attribute)?.Value;

        /// <summary>The cell the formulas are written for: the first of the rule's range.</summary>
        public (int Row, int Col) First => (Areas.Min(a => a.Row), Areas.Min(a => a.Col));
    }

    private static void ApplyConditionalFormats(XElement root, Dictionary<(int Row, int Col), XlsxCell> cells, Formula.Sheet sheet,
        Styles styles, int maxRow, int maxCol)
    {
        var rules = Rules(root, styles, maxRow, maxCol).OrderBy(r => r.Priority).ToList();
        if (rules.Count == 0) return;

        var looks = new Dictionary<(int Row, int Col), Look>();
        var stopped = new HashSet<(int Row, int Col)>();
        var checks = 0;
        foreach (var rule in rules)
        {
            var test = Test(rule, sheet, styles);
            if (test is null) continue;
            foreach (var area in rule.Areas)
            {
                for (var r = area.Row; r <= area.LastRow; r++)
                {
                    for (var c = area.Col; c <= area.LastCol; c++)
                    {
                        if (++checks > MaxRuleChecks) goto done;
                        if (stopped.Contains((r, c)) || test(r, c) is not { } look) continue;
                        // The first rule to set something wins.
                        looks[(r, c)] = looks.TryGetValue((r, c), out var had)
                            ? new Look(had.Fill ?? look.Fill, had.Color ?? look.Color, had.Bold ?? look.Bold, had.Italic ?? look.Italic)
                            : look;
                        if (rule.Stop) stopped.Add((r, c));
                    }
                }
            }
        }
        done:
        foreach (var (at, look) in looks)
        {
            var cell = cells.GetValueOrDefault(at);
            if (cell is null && look.Fill is null) continue;
            cell ??= new XlsxCell(string.Empty);
            cells[at] = cell with
            {
                Fill = look.Fill ?? cell.Fill,
                Color = look.Color ?? cell.Color,
                Bold = look.Bold ?? cell.Bold,
                Italic = look.Italic ?? cell.Italic,
            };
        }
    }

    private static IEnumerable<Rule> Rules(XElement root, Styles styles, int maxRow, int maxCol)
    {
        foreach (var block in root.Elements(S + "conditionalFormatting"))
        {
            var areas = Areas(block.Attribute("sqref")?.Value, maxRow, maxCol);
            if (areas.Count == 0) continue;
            foreach (var x in block.Elements(S + "cfRule"))
            {
                var look = Number(x.Attribute("dxfId")?.Value) is { } id && id >= 0 && id < styles.Dxfs.Count ? styles.Dxfs[(int)id] : null;
                yield return Make(x, areas, x.Elements(S + "formula").Select(f => f.Value).ToList(), look);
            }
        }
        foreach (var block in root.Element(S + "extLst")?.Descendants(X14 + "conditionalFormatting") ?? [])
        {
            var areas = Areas(block.Element(Xm + "sqref")?.Value, maxRow, maxCol);
            if (areas.Count == 0) continue;
            foreach (var x in block.Elements(X14 + "cfRule"))
            {
                var look = x.Element(X14 + "dxf") is { } dxf ? styles.LookOf(dxf) : null;
                yield return Make(x, areas, x.Elements(Xm + "f").Select(f => f.Value).ToList(), look);
            }
        }

        static Rule Make(XElement x, IReadOnlyList<Area> areas, IReadOnlyList<string> formulas, Look? look) =>
            new(x, areas, formulas, look, (int)(Number(x.Attribute("priority")?.Value) ?? int.MaxValue),
                x.Attribute("stopIfTrue")?.Value is "1" or "true");
    }

    /// <summary>«A1:B20 D4», no further than the cells that are shown.</summary>
    private static List<Area> Areas(string? sqref, int maxRow, int maxCol)
    {
        var areas = new List<Area>();
        foreach (var part in (sqref ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var ends = part.Split(':');
            if (Reference(ends[0]) is not { } from || Reference(ends[^1]) is not { } to) continue;
            areas.Add(new Area(from.Row, from.Col, Math.Min(to.Row, maxRow), Math.Min(to.Col, maxCol)));
        }
        return areas;
    }

    /// <summary>What the rule gives a cell (null: nothing), or null when the rule isn't supported.</summary>
    private static Func<int, int, Look?>? Test(Rule rule, Formula.Sheet sheet, Styles styles)
    {
        if (rule.Type == "colorScale") return ColourScale(rule, sheet, styles);
        if (rule.Look is not { } look) return null;
        Func<int, int, Look?> When(Func<int, int, bool> holds) => (r, c) => holds(r, c) ? look : null;

        // A formula that mentions no cell gives the same for all of them.
        var constants = new Dictionary<string, (bool Ok, object? Value)>();
        bool Value(int i, int r, int c, out object? value)
        {
            value = null;
            if (i >= rule.Formulas.Count) return false;
            var text = rule.Formulas[i];
            if (constants.TryGetValue(text, out var known))
            {
                value = known.Value;
                return known.Ok;
            }
            var ok = Formula.TryEvaluate(text, sheet, rule.First, (r, c), out value);
            if (text.StartsWith('"') && text.IndexOf('"', 1) == text.Length - 1 || Number(text) is not null) constants[text] = (ok, value);
            return ok;
        }
        string TextAt(int r, int c) => sheet.ValueAt(r, c) switch
        {
            string s => s,
            double d => Math.Round(d, 10).ToString("0.##########", CultureInfo.InvariantCulture),
            bool b => b ? "TRUE" : "FALSE",
            _ => string.Empty,
        };
        const StringComparison NoCase = StringComparison.CurrentCultureIgnoreCase;

        switch (rule.Type)
        {
            case "expression":
                return When((r, c) => Value(0, r, c, out var v) && v is true or double and not 0d);

            case "cellIs":
                return When((r, c) =>
                {
                    var cell = sheet.ValueAt(r, c);
                    if (cell is string error && Formula.IsErrorText(error)) return false;
                    if (!Value(0, r, c, out var a)) return false;
                    bool Is(string op, object? to) => Formula.Matches(cell, to, op);
                    switch (rule["operator"])
                    {
                        case "lessThan": return Is("<", a);
                        case "lessThanOrEqual": return Is("<=", a);
                        case "equal": return Is("=", a);
                        case "notEqual": return Is("<>", a);
                        case "greaterThanOrEqual": return Is(">=", a);
                        case "greaterThan": return Is(">", a);
                        case "between" or "notBetween":
                            if (!Value(1, r, c, out var b)) return false;
                            if (Formula.Matches(a, b, ">")) (a, b) = (b, a);
                            return (Is(">=", a) && Is("<=", b)) == (rule["operator"] == "between");
                        default: return false;
                    }
                });

            // These carry their text as an attribute.
            case "containsText" when rule["text"] is { } t: return When((r, c) => TextAt(r, c).Contains(t, NoCase));
            case "notContainsText" when rule["text"] is { } t: return When((r, c) => !TextAt(r, c).Contains(t, NoCase));
            case "beginsWith" when rule["text"] is { } t: return When((r, c) => TextAt(r, c).StartsWith(t, NoCase));
            case "endsWith" when rule["text"] is { } t: return When((r, c) => TextAt(r, c).EndsWith(t, NoCase));
            case "containsText" or "notContainsText" or "beginsWith" or "endsWith":
                return When((r, c) => Value(0, r, c, out var v) && v is true);
            case "containsBlanks": return When((r, c) => TextAt(r, c).Trim().Length == 0);
            case "notContainsBlanks": return When((r, c) => TextAt(r, c).Trim().Length > 0);
            case "containsErrors": return When((r, c) => Formula.IsErrorText(TextAt(r, c)));
            case "notContainsErrors": return When((r, c) => !Formula.IsErrorText(TextAt(r, c)));

            case "duplicateValues" or "uniqueValues":
                var counts = All(rule, sheet).Where(v => v is not null and not "").GroupBy(Key).ToDictionary(g => g.Key, g => g.Count());
                return When((r, c) => sheet.ValueAt(r, c) is { } v and not ""
                    && counts.GetValueOrDefault(Key(v)) > 1 == (rule.Type == "duplicateValues"));

            case "top10":
            {
                var numbers = Numbers(rule, sheet);
                if (numbers.Count == 0) return null;
                var rank = Number(rule["rank"]) ?? 10;
                var count = rule["percent"] is "1" or "true" ? (int)Math.Max(1, Math.Floor(numbers.Count * rank / 100)) : (int)rank;
                count = Math.Clamp(count, 1, numbers.Count);
                var bottom = rule["bottom"] is "1" or "true";
                var limit = bottom ? numbers[count - 1] : numbers[^count];
                return When((r, c) => sheet.ValueAt(r, c) is double d && (bottom ? d <= limit : d >= limit));
            }

            case "aboveAverage":
            {
                var numbers = Numbers(rule, sheet);
                if (numbers.Count == 0) return null;
                var limit = numbers.Average();
                var above = rule["aboveAverage"] is not ("0" or "false");
                if (Number(rule["stdDev"]) is { } deviations && numbers.Count > 1)
                    limit += (above ? 1 : -1) * deviations * Math.Sqrt(numbers.Sum(n => Math.Pow(n - numbers.Average(), 2)) / (numbers.Count - 1));
                var equal = rule["equalAverage"] is "1" or "true";
                return When((r, c) => sheet.ValueAt(r, c) is double d && (above ? d > limit : d < limit) || equal && sheet.ValueAt(r, c) is double e && e == limit);
            }

            case "timePeriod":
            {
                var today = Formula.Now().Date;
                var week = today.AddDays(-(int)today.DayOfWeek); // Excel's weeks start on Sunday
                var month = new DateTime(today.Year, today.Month, 1);
                (DateTime From, DateTime To)? period = rule["timePeriod"] switch
                {
                    "today" => (today, today),
                    "yesterday" => (today.AddDays(-1), today.AddDays(-1)),
                    "tomorrow" => (today.AddDays(1), today.AddDays(1)),
                    "last7Days" => (today.AddDays(-6), today),
                    "thisWeek" => (week, week.AddDays(6)),
                    "lastWeek" => (week.AddDays(-7), week.AddDays(-1)),
                    "nextWeek" => (week.AddDays(7), week.AddDays(13)),
                    "thisMonth" => (month, month.AddMonths(1).AddDays(-1)),
                    "lastMonth" => (month.AddMonths(-1), month.AddDays(-1)),
                    "nextMonth" => (month.AddMonths(1), month.AddMonths(2).AddDays(-1)),
                    _ => null,
                };
                if (period is not { } p) return null;
                return When((r, c) => sheet.ValueAt(r, c) is double d && Math.Floor(d) >= Formula.Serial(p.From) && Math.Floor(d) <= Formula.Serial(p.To));
            }

            default: return null; // icon sets, data bars
        }
    }

    private static IEnumerable<object?> All(Rule rule, Formula.Sheet sheet)
    {
        foreach (var a in rule.Areas)
            for (var r = a.Row; r <= a.LastRow; r++)
                for (var c = a.Col; c <= a.LastCol; c++) yield return sheet.ValueAt(r, c);
    }

    private static object Key(object? value) => value is string s ? s.ToUpperInvariant() : value!;

    /// <summary>The numbers in the rule's range, smallest first.</summary>
    private static List<double> Numbers(Rule rule, Formula.Sheet sheet) => All(rule, sheet).OfType<double>().Order().ToList();

    // ---- colour scales ----

    private static Func<int, int, Look?>? ColourScale(Rule rule, Formula.Sheet sheet, Styles styles)
    {
        var numbers = Numbers(rule, sheet);
        var scale = rule.Xml.Elements().FirstOrDefault(e => e.Name.LocalName == "colorScale");
        if (scale is null || numbers.Count == 0) return null;
        var colours = scale.Elements().Where(e => e.Name.LocalName == "color").Select(styles.Colour).ToList();
        var stops = new List<(double At, uint Colour)>();
        foreach (var (point, i) in scale.Elements().Where(e => e.Name.LocalName == "cfvo").Select((e, i) => (e, i)))
        {
            if (i >= colours.Count || colours[i] is not { } colour) return null;
            var text = point.Attribute("val")?.Value ?? point.Element(Xm + "f")?.Value;
            double? at = point.Attribute("type")?.Value switch
            {
                "min" or "autoMin" => numbers[0],
                "max" or "autoMax" => numbers[^1],
                "percent" when Number(text) is { } p => numbers[0] + (numbers[^1] - numbers[0]) * p / 100,
                "percentile" when Number(text) is { } p => Percentile(numbers, p / 100),
                "num" or "formula" when text is not null && Formula.TryEvaluate(text, sheet, rule.First, rule.First, out var v) && v is double d => d,
                _ => null,
            };
            if (at is null) return null;
            stops.Add((at.Value, colour));
        }
        if (stops.Count < 2) return null;

        return (r, c) =>
        {
            if (sheet.ValueAt(r, c) is not double value) return null;
            if (value <= stops[0].At) return new Look(stops[0].Colour);
            for (var i = 1; i < stops.Count; i++)
            {
                if (value > stops[i].At) continue;
                var span = stops[i].At - stops[i - 1].At;
                return new Look(Mix(stops[i - 1].Colour, stops[i].Colour, span <= 0 ? 1 : (value - stops[i - 1].At) / span));
            }
            return new Look(stops[^1].Colour);
        };
    }

    private static double Percentile(List<double> sorted, double p)
    {
        var at = Math.Clamp(p, 0, 1) * (sorted.Count - 1);
        var low = (int)Math.Floor(at);
        var high = Math.Min(low + 1, sorted.Count - 1);
        return sorted[low] + (sorted[high] - sorted[low]) * (at - low);
    }

    private static uint Mix(uint from, uint to, double by)
    {
        uint Channel(int shift)
        {
            double a = from >> shift & 0xFF, b = to >> shift & 0xFF;
            return (uint)Math.Clamp(Math.Round(a + (b - a) * by), 0, 255) << shift;
        }
        return Channel(16) | Channel(8) | Channel(0);
    }
}
