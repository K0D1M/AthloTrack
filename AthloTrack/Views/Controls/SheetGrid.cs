using System;
using System.Collections.Generic;
using System.Globalization;
using AthloTrack.Core.Files;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.VisualTree;

namespace AthloTrack.Views.Controls;

/// <summary>
/// An Excel sheet drawn as Excel shows it: white paper, grey grid, cells with their fills, fonts and
/// alignment, merged cells, text running on into empty neighbours. Placed in a ScrollViewer; only the
/// visible cells are drawn, and Excel's frozen rows/columns stay put while scrolling.
/// </summary>
public sealed class SheetGrid : Control
{
    public static readonly StyledProperty<XlsxSheet?> SheetProperty =
        AvaloniaProperty.Register<SheetGrid, XlsxSheet?>(nameof(Sheet));

    public static readonly StyledProperty<double> ZoomProperty =
        AvaloniaProperty.Register<SheetGrid, double>(nameof(Zoom), 1.0);

    public XlsxSheet? Sheet
    {
        get => GetValue(SheetProperty);
        set => SetValue(SheetProperty, value);
    }

    /// <summary>1 = Excel's 100%.</summary>
    public double Zoom
    {
        get => GetValue(ZoomProperty);
        set => SetValue(ZoomProperty, value);
    }

    static SheetGrid()
    {
        AffectsMeasure<SheetGrid>(SheetProperty, ZoomProperty);
        AffectsRender<SheetGrid>(SheetProperty, ZoomProperty);
    }

    private static readonly IBrush Paper = Brushes.White;
    private static readonly IPen GridPen = new ImmutablePen(new SolidColorBrush(Color.FromRgb(0xD9, 0xD9, 0xD9)).ToImmutable(), 1);
    private static readonly IBrush Ink = Brushes.Black;
    private const double Padding = 4;

    // Excel sizes columns in digits of its default font (Calibri 11: 7 px a digit, plus 5 px) and
    // rows in points (4/3 px). The app's font is wider and taller, so both grow by as much: the text
    // then fits as it does in Excel.
    private static double? _digit;
    private static double _lineScale = 1;

    private static double Digit
    {
        get
        {
            if (_digit is { } d) return d;
            var probe = new FormattedText("0123456789", CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface(FontFamily.Default), 11 * 4 / 3.0, Brushes.Black);
            _lineScale = Math.Max(1, probe.Height / 18.0);
            _digit = Math.Max(7, probe.WidthIncludingTrailingWhitespace / 10);
            return _digit.Value;
        }
    }

    internal static double ColumnPixels(double width) => width <= 0 ? 0 : Math.Round(width * Digit + 5);
    internal static double RowPixels(double points) => Math.Round(points * 4 / 3 * (Digit > 0 ? _lineScale : 1));

    /// <summary>The sheet's width at 100% (for a zoom that fits the screen).</summary>
    public static double NaturalWidth(XlsxSheet sheet)
    {
        double w = 0;
        foreach (var c in sheet.ColumnWidths) w += ColumnPixels(c);
        return w;
    }

    private double[] _x = [0];
    private double[] _y = [0];

    /// <summary>How far text in the last columns runs on past the sheet's last column (as in Excel).</summary>
    private double _spill;
    private Dictionary<(int, int), XlsxMerge> _mergeAt = new();
    private bool[,] _covered = new bool[0, 0];
    private readonly Dictionary<(int, int), FormattedText> _texts = new();
    private ScrollViewer? _scroller;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SheetProperty || change.Property == ZoomProperty) Layout();
    }

    private void Layout()
    {
        _texts.Clear();
        _spill = 0;
        var sheet = Sheet;
        if (sheet is null || sheet.IsEmpty)
        {
            _x = [0];
            _y = [0];
            _mergeAt = new();
            _covered = new bool[0, 0];
            return;
        }

        var z = Zoom;
        _x = new double[sheet.ColumnCount + 1];
        for (var c = 0; c < sheet.ColumnCount; c++) _x[c + 1] = _x[c] + ColumnPixels(sheet.ColumnWidths[c]) * z;
        _y = new double[sheet.Rows.Count + 1];
        for (var r = 0; r < sheet.Rows.Count; r++) _y[r + 1] = _y[r] + RowPixels(sheet.RowHeights[r]) * z;

        _mergeAt = new();
        _covered = new bool[sheet.Rows.Count, sheet.ColumnCount];
        foreach (var m in sheet.Merges)
        {
            _mergeAt[(m.Row, m.Column)] = m;
            for (var r = m.Row; r < m.Row + m.Rows && r < sheet.Rows.Count; r++)
                for (var c = m.Column; c < m.Column + m.Columns && c < sheet.ColumnCount; c++)
                    if (r != m.Row || c != m.Column) _covered[r, c] = true;
        }
        MeasureSpill(sheet);
    }

    protected override Size MeasureOverride(Size availableSize) => new(_x[^1] + _spill + 1, _y[^1] + 1);

    /// <summary>Left-aligned text in a row's last cell may run on past the last column: room for it.</summary>
    private void MeasureSpill(XlsxSheet sheet)
    {
        for (var r = 0; r < sheet.Rows.Count; r++)
        {
            var row = sheet.Rows[r];
            var c = row.Length - 1;
            while (c >= 0 && row[c] is not { Text.Length: > 0 }) c--;
            if (c < 0 || row[c] is not { } cell || cell.Wrap || _mergeAt.ContainsKey((r, c))) continue;
            var align = cell.Align == CellAlign.Auto ? (cell.IsNumber ? CellAlign.Right : CellAlign.Left) : cell.Align;
            if (align != CellAlign.Left) continue;
            var need = _x[c] + Text(cell, r, c, double.PositiveInfinity).Width + 2 * Padding - _x[^1];
            if (need > _spill) _spill = need;
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _scroller = this.FindAncestorOfType<ScrollViewer>();
        if (_scroller is not null) _scroller.ScrollChanged += OnScrolled;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (_scroller is not null) _scroller.ScrollChanged -= OnScrolled;
        _scroller = null;
    }

    private void OnScrolled(object? sender, ScrollChangedEventArgs e) => InvalidateVisual();

    public override void Render(DrawingContext context)
    {
        var sheet = Sheet;
        if (sheet is null || sheet.IsEmpty) return;

        // What's on screen, in this control's coordinates.
        var offset = _scroller?.Offset ?? default;
        var viewport = _scroller?.Viewport ?? Bounds.Size;
        var view = new Rect(offset.X, offset.Y, viewport.Width, viewport.Height);

        var rows = sheet.Rows.Count;
        var cols = sheet.ColumnCount;
        var fr = Math.Min(sheet.FrozenRows, rows);
        var fc = Math.Min(sheet.FrozenColumns, cols);
        var frozenH = _y[fr];
        var frozenW = _x[fc];

        // Four panes, as in Excel: the scrolling body; the frozen top rows (they follow the horizontal
        // scroll only); the frozen left columns (vertical only); and their corner (fixed).
        double top = view.Y, left = view.X, midY = view.Y + frozenH, midX = view.X + frozenW;
        DrawPart(context, sheet, fr, rows, fc, cols, 0, 0, new Rect(new Point(midX, midY), view.BottomRight));
        if (fr > 0) DrawPart(context, sheet, 0, fr, fc, cols, view.Y, 0, new Rect(new Point(midX, top), new Point(view.Right, midY)));
        if (fc > 0) DrawPart(context, sheet, fr, rows, 0, fc, 0, view.X, new Rect(new Point(left, midY), new Point(midX, view.Bottom)));
        if (fr > 0 && fc > 0) DrawPart(context, sheet, 0, fr, 0, fc, view.Y, view.X, new Rect(new Point(left, top), new Point(midX, midY)));

        // A darker line under/after the frozen panes, as in Excel.
        var edge = new ImmutablePen(new SolidColorBrush(Color.FromRgb(0x9E, 0x9E, 0x9E)).ToImmutable(), 1.5);
        if (fr > 0) context.DrawLine(edge, new Point(left, midY), new Point(Math.Min(view.Right, left + _x[^1]), midY));
        if (fc > 0) context.DrawLine(edge, new Point(midX, top), new Point(midX, Math.Min(view.Bottom, top + _y[^1])));
    }

    /// <summary>
    /// Draws rows [r0, r1) × columns [c0, c1), moved down by <paramref name="dy"/> and right by
    /// <paramref name="dx"/> (frozen panes follow the scroll), inside <paramref name="pane"/>.
    /// </summary>
    private void DrawPart(DrawingContext context, XlsxSheet sheet, int r0, int r1, int c0, int c1, double dy, double dx, Rect pane)
    {
        if (r0 >= r1 || c0 >= c1) return;
        // Only as far as the sheet goes.
        var spill = c1 == sheet.ColumnCount ? _spill : 0;
        var clip = new Rect(pane.TopLeft, new Point(Math.Min(pane.Right, _x[c1] + spill + dx), Math.Min(pane.Bottom, _y[r1] + dy)));
        if (clip.Width <= 0 || clip.Height <= 0) return;

        var sy = Find(_y, clip.Top - dy, r0, r1);
        var ey = Find(_y, clip.Bottom - dy, r0, r1);
        var sx = Find(_x, clip.Left - dx, c0, c1);
        var ex = Find(_x, clip.Right - dx, c0, c1);

        using (context.PushClip(clip))
        {
            context.FillRectangle(Paper, clip);

            // A merge that starts above/left of the visible area is drawn from its first cell.
            var owners = new List<(int Row, int Col)>();
            var seen = new HashSet<(int, int)>();
            for (var r = sy; r <= ey; r++)
                for (var c = sx; c <= ex; c++)
                {
                    var owner = _covered[r, c] ? Owner(sheet, r, c) : (r, c);
                    if (seen.Add(owner)) owners.Add(owner);
                }

            // Fills, grid and borders first; then the text, which may run on over empty neighbours.
            foreach (var (r, c) in owners) DrawBackground(context, sheet, r, c, dx, dy);
            foreach (var (r, c) in owners) DrawText(context, sheet, r, c, dx, dy, c1, clip);
        }
    }

    /// <summary>The merge's first cell for a covered cell.</summary>
    private (int, int) Owner(XlsxSheet sheet, int r, int c)
    {
        foreach (var m in sheet.Merges)
            if (r >= m.Row && r < m.Row + m.Rows && c >= m.Column && c < m.Column + m.Columns) return (m.Row, m.Column);
        return (r, c);
    }

    /// <summary>The cell's area on screen (a merged cell: all of it).</summary>
    private Rect Area(XlsxSheet sheet, int r, int c, double dx, double dy, out int r2, out int c2)
    {
        var span = _mergeAt.TryGetValue((r, c), out var m) ? m : null;
        r2 = span is null ? r + 1 : Math.Min(r + span.Rows, sheet.Rows.Count);
        c2 = span is null ? c + 1 : Math.Min(c + span.Columns, sheet.ColumnCount);
        return new Rect(_x[c] + dx, _y[r] + dy, _x[c2] - _x[c], _y[r2] - _y[r]);
    }

    private void DrawBackground(DrawingContext context, XlsxSheet sheet, int r, int c, double dx, double dy)
    {
        var cell = sheet.Rows[r][c];
        var rect = Area(sheet, r, c, dx, dy, out var r2, out var c2);

        if (cell?.Fill is { } fill) context.FillRectangle(new SolidColorBrush(Rgb(fill)), rect);
        context.DrawLine(GridPen, rect.TopRight + new Point(-0.5, 0), rect.BottomRight + new Point(-0.5, 0));
        context.DrawLine(GridPen, rect.BottomLeft + new Point(0, -0.5), rect.BottomRight + new Point(0, -0.5));

        // The coach's borders, inside the cell so a neighbour's fill doesn't cover them. A merged
        // cell's right and bottom lines belong to its last column and row in Excel.
        var left = cell?.Borders?.Left;
        var top = cell?.Borders?.Top;
        var right = sheet.Rows[r][c2 - 1]?.Borders?.Right ?? cell?.Borders?.Right;
        var bottom = sheet.Rows[r2 - 1][c]?.Borders?.Bottom ?? cell?.Borders?.Bottom;
        if (left is not null) Edge(context, left, rect.TopLeft, rect.BottomLeft, new Vector(1, 0));
        if (right is not null) Edge(context, right, rect.TopRight, rect.BottomRight, new Vector(-1, 0));
        if (top is not null) Edge(context, top, rect.TopLeft, rect.TopRight, new Vector(0, 1));
        if (bottom is not null) Edge(context, bottom, rect.BottomLeft, rect.BottomRight, new Vector(0, -1));
    }

    /// <summary>A border line, moved inwards by half its width.</summary>
    private void Edge(DrawingContext context, XlsxLine line, Point from, Point to, Vector inwards)
    {
        var width = Math.Max(1, line.Width * Math.Min(Zoom, 1.5));
        var shift = inwards * (width / 2);
        context.DrawLine(new Pen(new SolidColorBrush(Rgb(line.Color)), width), from + shift, to + shift);
    }

    private void DrawText(DrawingContext context, XlsxSheet sheet, int r, int c, double dx, double dy, int lastCol, Rect clip)
    {
        var cell = sheet.Rows[r][c];
        var span = _mergeAt.TryGetValue((r, c), out var m) ? m : null;
        var rect = Area(sheet, r, c, dx, dy, out _, out _);

        if (cell is null || cell.Text.Length == 0) return;
        var text = Text(cell, r, c, span is null && !cell.Wrap ? double.PositiveInfinity : rect.Width - 2 * Padding);

        var align = cell.Align == CellAlign.Auto ? (cell.IsNumber ? CellAlign.Right : CellAlign.Left) : cell.Align;
        var area = rect;
        // Text longer than its cell runs on into empty cells (left-aligned text, as in Excel).
        if (span is null && !cell.Wrap && align == CellAlign.Left && text.Width + 2 * Padding > rect.Width)
        {
            var end = c + 1;
            while (end < lastCol && end < sheet.ColumnCount && sheet.Rows[r][end] is not { Text.Length: > 0 } && !_covered[r, end]
                   && _x[end] - _x[c] < text.Width + 2 * Padding) end++;
            // Empty to the sheet's end: on past it, as far as the text goes.
            var width = end >= sheet.ColumnCount ? Math.Max(_x[end] - _x[c], text.Width + 2 * Padding) : _x[end] - _x[c];
            area = new Rect(rect.X, rect.Y, width, rect.Height);
        }

        var x = align switch
        {
            CellAlign.Center => area.X + (area.Width - text.Width) / 2,
            CellAlign.Right => area.Right - Padding - text.Width,
            _ => area.X + Padding,
        };
        var y = area.Y + Math.Max(0, (area.Height - text.Height) / 2);
        using (context.PushClip(area.Intersect(clip)))
        {
            context.DrawText(text, new Point(x, y));
        }
    }

    private FormattedText Text(XlsxCell cell, int r, int c, double maxWidth)
    {
        if (_texts.TryGetValue((r, c), out var kept)) return kept;
        var typeface = new Typeface(FontFamily.Default, cell.Italic ? FontStyle.Italic : FontStyle.Normal,
            cell.Bold ? FontWeight.Bold : FontWeight.Normal);
        var text = new FormattedText(cell.Text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface,
            Math.Max(6, cell.FontSize * 4 / 3 * Zoom), cell.Color is { } color ? new SolidColorBrush(Rgb(color)) : Ink);
        if (!double.IsInfinity(maxWidth)) text.MaxTextWidth = Math.Max(1, maxWidth);
        _texts[(r, c)] = text;
        return text;
    }

    private static Color Rgb(uint rgb) => Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

    /// <summary>The index i in [from, to) with edges[i] ≤ value &lt; edges[i+1] (clamped).</summary>
    private static int Find(double[] edges, double value, int from, int to)
    {
        int lo = from, hi = to - 1;
        while (lo < hi)
        {
            var mid = (lo + hi + 1) / 2;
            if (edges[mid] <= value) lo = mid;
            else hi = mid - 1;
        }
        return lo;
    }
}
