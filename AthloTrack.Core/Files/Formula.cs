using System.Globalization;

namespace AthloTrack.Core.Files;

/// <summary>
/// Excel formulas, for files saved without their results (Excel, Google Sheets and LibreOffice save
/// them; some other programs don't). What coaches' sheets use: arithmetic (+ − * / ^ %, &amp;),
/// comparisons, cell references and ranges on the same sheet, and SUM, AVERAGE, MIN, MAX, COUNT,
/// COUNTA, ROUND, ROUNDUP, ROUNDDOWN, MROUND, CEILING, FLOOR, INT, ABS, SQRT, IF, AND, OR, NOT.
/// Anything else (another sheet, other functions) gives no value: the cell stays empty.
/// </summary>
public static class Formula
{
    private sealed class Unsupported : Exception;

    /// <summary>A sheet's values and formulas; formulas are calculated once, on demand.</summary>
    public sealed class Sheet(IReadOnlyDictionary<(int Row, int Col), object> values,
        IReadOnlyDictionary<(int Row, int Col), string> formulas)
    {
        private readonly Dictionary<(int, int), object?> _done = new();
        private readonly HashSet<(int, int)> _busy = new();

        /// <summary>The cell's value: double, string, bool, or null (empty, or a formula that can't be calculated).</summary>
        public object? ValueAt(int row, int col)
        {
            var value = Get(row, col);
            return value is Failed ? null : value;
        }

        /// <summary>As <see cref="ValueAt"/>, but a formula that failed is <see cref="Failed"/>: it fails those using it too.</summary>
        internal object? Get(int row, int col)
        {
            if (values.TryGetValue((row, col), out var v)) return v;
            if (!formulas.TryGetValue((row, col), out var text)) return null;
            if (_done.TryGetValue((row, col), out var known)) return known;
            if (!_busy.Add((row, col))) throw new Unsupported(); // a circular reference
            object? result;
            try
            {
                result = new Parser(text, this).Run();
            }
            catch (Exception ex) when (ex is Unsupported or FormatException or OverflowException or DivideByZeroException)
            {
                result = Failed.Instance;
            }
            _busy.Remove((row, col));
            _done[(row, col)] = result;
            return result;
        }
    }

    /// <summary>A formula that couldn't be calculated (Excel's #VALUE!, #REF!, …).</summary>
    private sealed class Failed
    {
        public static readonly Failed Instance = new();
    }

    /// <summary>A range's cells, for functions.</summary>
    private sealed record Range(List<object?> Cells);

    private sealed class Parser(string text, Sheet sheet)
    {
        private int _at;

        public object? Run()
        {
            var value = Comparison();
            Skip();
            if (_at < text.Length) throw new Unsupported();
            return value is Range ? throw new Unsupported() : value;
        }

        // ---- grammar: comparison > & > + − > * / > ^ > unary > % > primary ----

        private object? Comparison()
        {
            var left = Concat();
            Skip();
            foreach (var op in new[] { "<>", "<=", ">=", "=", "<", ">" })
            {
                if (!text.AsSpan(_at).StartsWith(op)) continue;
                _at += op.Length;
                var right = Concat();
                return Compare(left, right, op);
            }
            return left;
        }

        private object? Concat()
        {
            var left = Additive();
            while (Accept('&')) left = Text(left) + Text(Additive());
            return left;
        }

        private object? Additive()
        {
            var left = Term();
            while (true)
            {
                if (Accept('+')) left = Num(left) + Num(Term());
                else if (Accept('-')) left = Num(left) - Num(Term());
                else return left;
            }
        }

        private object? Term()
        {
            var left = Power();
            while (true)
            {
                if (Accept('*')) left = Num(left) * Num(Power());
                else if (Accept('/'))
                {
                    var d = Num(Power());
                    if (d == 0) throw new DivideByZeroException();
                    left = Num(left) / d;
                }
                else return left;
            }
        }

        private object? Power()
        {
            var left = Unary();
            while (Accept('^')) left = Math.Pow(Num(left), Num(Unary()));
            return left;
        }

        private object? Unary()
        {
            if (Accept('-')) return -Num(Unary());
            if (Accept('+')) return Num(Unary());
            var value = Primary();
            while (Accept('%')) value = Num(value) / 100;
            return value;
        }

        private object? Primary()
        {
            Skip();
            if (_at >= text.Length) throw new Unsupported();
            var ch = text[_at];

            if (ch == '(')
            {
                _at++;
                var inner = Comparison();
                Expect(')');
                return inner;
            }
            if (ch == '"')
            {
                var end = _at + 1;
                var sb = new System.Text.StringBuilder();
                while (true)
                {
                    if (end >= text.Length) throw new Unsupported();
                    if (text[end] == '"')
                    {
                        if (end + 1 < text.Length && text[end + 1] == '"') { sb.Append('"'); end += 2; continue; }
                        break;
                    }
                    sb.Append(text[end++]);
                }
                _at = end + 1;
                return sb.ToString();
            }
            if (char.IsAsciiDigit(ch) || ch == '.')
            {
                var start = _at;
                while (_at < text.Length && (char.IsAsciiDigit(text[_at]) || text[_at] == '.')) _at++;
                if (_at < text.Length && text[_at] is 'e' or 'E')
                {
                    _at++;
                    if (_at < text.Length && text[_at] is '+' or '-') _at++;
                    while (_at < text.Length && char.IsAsciiDigit(text[_at])) _at++;
                }
                return double.Parse(text.AsSpan(start, _at - start), NumberStyles.Float, CultureInfo.InvariantCulture);
            }
            if (char.IsAsciiLetter(ch) || ch is '$' or '_')
            {
                var start = _at;
                while (_at < text.Length && (char.IsAsciiLetterOrDigit(text[_at]) || text[_at] is '$' or '_' or '.')) _at++;
                var word = text[start.._at];
                if (_at < text.Length && text[_at] == '!') throw new Unsupported(); // another sheet
                Skip();
                if (_at < text.Length && text[_at] == '(')
                {
                    _at++;
                    return Call(word.Replace("_xlfn.", "", StringComparison.OrdinalIgnoreCase).ToUpperInvariant());
                }
                if (word.Equals("TRUE", StringComparison.OrdinalIgnoreCase)) return true;
                if (word.Equals("FALSE", StringComparison.OrdinalIgnoreCase)) return false;
                var from = Cell(word);
                if (Accept(':'))
                {
                    Skip();
                    var start2 = _at;
                    while (_at < text.Length && (char.IsAsciiLetterOrDigit(text[_at]) || text[_at] == '$')) _at++;
                    var to = Cell(text[start2.._at]);
                    var cells = new List<object?>();
                    for (var r = Math.Min(from.Row, to.Row); r <= Math.Max(from.Row, to.Row); r++)
                        for (var c = Math.Min(from.Col, to.Col); c <= Math.Max(from.Col, to.Col); c++)
                            cells.Add(Checked(sheet.Get(r, c)));
                    return new Range(cells);
                }
                return Checked(sheet.Get(from.Row, from.Col));
            }
            throw new Unsupported();
        }

        /// <summary>An error in a cell used by the formula is the formula's error too.</summary>
        private static object? Checked(object? value) => value is Failed ? throw new Unsupported() : value;

        private static (int Row, int Col) Cell(string reference) =>
            XlsxReader.Reference(reference.Replace("$", "")) ?? throw new Unsupported();

        // ---- functions ----

        private object? Call(string name)
        {
            var args = new List<object?>();
            Skip();
            if (!Accept(')'))
            {
                do args.Add(Comparison());
                while (Accept(','));
                Expect(')');
            }

            // In functions over lists, a range's text and empty cells are left out.
            IEnumerable<double> Numbers() => args.SelectMany(a => a is Range r
                ? r.Cells.OfType<double>()
                : a is null ? [] : [Num(a)]);

            double Arg(int i) => i < args.Count ? Num(args[i]) : throw new Unsupported();

            switch (name)
            {
                case "SUM": return Numbers().Sum();
                case "AVERAGE":
                {
                    var list = Numbers().ToList();
                    return list.Count == 0 ? throw new DivideByZeroException() : list.Average();
                }
                case "MIN": return Numbers().DefaultIfEmpty(0).Min();
                case "MAX": return Numbers().DefaultIfEmpty(0).Max();
                case "COUNT": return (double)args.Sum(a => a is Range r ? r.Cells.Count(c => c is double) : a is double ? 1 : 0);
                case "COUNTA":
                    return (double)args.Sum(a => a is Range r ? r.Cells.Count(c => c is not null and not "") : a is null ? 0 : 1);
                case "ROUND": return Round(Arg(0), args.Count > 1 ? (int)Arg(1) : 0, MidpointRounding.AwayFromZero);
                case "ROUNDUP": return Round(Arg(0), args.Count > 1 ? (int)Arg(1) : 0, MidpointRounding.AwayFromZero, up: true);
                case "ROUNDDOWN": return Round(Arg(0), args.Count > 1 ? (int)Arg(1) : 0, MidpointRounding.ToZero);
                case "MROUND":
                {
                    var m = Arg(1);
                    return m == 0 ? 0d : Math.Round(Arg(0) / m, MidpointRounding.AwayFromZero) * m;
                }
                case "CEILING" or "CEILING.MATH":
                {
                    var step = args.Count > 1 ? Arg(1) : 1;
                    return step == 0 ? 0d : Math.Ceiling(Arg(0) / step) * step;
                }
                case "FLOOR" or "FLOOR.MATH":
                {
                    var step = args.Count > 1 ? Arg(1) : 1;
                    return step == 0 ? 0d : Math.Floor(Arg(0) / step) * step;
                }
                case "INT": return Math.Floor(Arg(0));
                case "ABS": return Math.Abs(Arg(0));
                case "SQRT": return Arg(0) < 0 ? throw new Unsupported() : Math.Sqrt(Arg(0));
                case "IF":
                    if (args.Count < 2) throw new Unsupported();
                    return Truth(args[0]) ? Plain(args[1]) : args.Count > 2 ? Plain(args[2]) : false;
                case "AND": return args.All(Truth);
                case "OR": return args.Any(Truth);
                case "NOT": return args.Count == 1 ? !Truth(args[0]) : throw new Unsupported();
                default: throw new Unsupported();
            }
        }

        private static double Round(double value, int digits, MidpointRounding mode, bool up = false)
        {
            var scale = Math.Pow(10, digits);
            // Float noise first (2.675 × 100 = 267.49999…, 0.29 × 100 = 28.99999…): Excel rounds what it shows.
            var x = Math.Round(value * scale, 9);
            var r = up ? (x < 0 ? Math.Floor(x) : Math.Ceiling(x)) : Math.Round(x, mode);
            return r / scale;
        }

        // ---- values ----

        private static object? Plain(object? value) => value is Range ? throw new Unsupported() : value;

        private static double Num(object? value) => value switch
        {
            null => 0,
            double d => d,
            bool b => b ? 1 : 0,
            string s when s.Length == 0 => 0,
            string s when double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) => d,
            _ => throw new Unsupported(), // text in arithmetic (#VALUE!), or a range
        };

        private static string Text(object? value) => value switch
        {
            null => string.Empty,
            double d => Math.Round(d, 10).ToString("0.##########", CultureInfo.GetCultureInfo("el-GR")),
            bool b => b ? "ΑΛΗΘΕΣ" : "ΨΕΥΔΕΣ",
            string s => s,
            _ => throw new Unsupported(),
        };

        private static bool Truth(object? value) => value switch
        {
            bool b => b,
            null => false,
            string s when s.Length == 0 => false,
            _ => Num(value) != 0,
        };

        private static bool Compare(object? left, object? right, string op)
        {
            int order;
            if (left is string || right is string)
                order = string.Compare(Text(left), Text(right), StringComparison.CurrentCultureIgnoreCase);
            else
                order = Num(left).CompareTo(Num(right));
            return op switch
            {
                "=" => order == 0,
                "<>" => order != 0,
                "<" => order < 0,
                ">" => order > 0,
                "<=" => order <= 0,
                _ => order >= 0,
            };
        }

        // ---- reading ----

        private void Skip()
        {
            while (_at < text.Length && char.IsWhiteSpace(text[_at])) _at++;
        }

        private bool Accept(char ch)
        {
            Skip();
            if (_at < text.Length && text[_at] == ch)
            {
                _at++;
                return true;
            }
            return false;
        }

        private void Expect(char ch)
        {
            if (!Accept(ch)) throw new Unsupported();
        }
    }
}
