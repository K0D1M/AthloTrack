using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using AthloTrack.ViewModels;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using LiveChartsCore;
using LiveChartsCore.Defaults;
using LiveChartsCore.Drawing;
using LiveChartsCore.Measure;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Avalonia;
using LiveChartsCore.SkiaSharpView.Painting;
using SkiaSharp;

namespace AthloTrack.Views.Controls;

/// <summary>Draws a <see cref="ProgressChart"/> with LiveCharts: a tap on a point shows its date and values.</summary>
public static class ProgressChartView
{
    public static CartesianChart Create(ProgressChart chart, bool dark, bool animate = true)
    {
        SolidColorPaint Paint(string hex) => new(SKColor.Parse(hex));
        var text = dark ? "#C9CED6" : "#333333";
        var grid = dark ? "#2E343C" : "#E8EEF6";

        var view = new CartesianChart
        {
            Series = Series(chart),
            XAxes =
            [
                new Axis
                {
                    Labels = chart.Labels,
                    TextSize = 11,
                    LabelsPaint = Paint(text),
                    SeparatorsPaint = null,
                    MinStep = 1,
                },
            ],
            YAxes = [new Axis { TextSize = 11, LabelsPaint = Paint(text), SeparatorsPaint = Paint(grid) }],
            LegendPosition = LegendPosition.Bottom,
            LegendTextPaint = Paint(text),
            LegendTextSize = 12,
            TooltipPosition = TooltipPosition.Top,
            TooltipTextPaint = Paint(dark ? "#E6E8EB" : "#1F2933"),
            TooltipBackgroundPaint = Paint(dark ? "#2A3038" : "#FFFFFF"),
            TooltipTextSize = 13,
            // Nothing to pan or zoom, so dragging scrolls the page as usual.
            ZoomMode = ZoomAndPanMode.None,
            AnimationsSpeed = animate ? TimeSpan.FromMilliseconds(350) : TimeSpan.Zero,
        };
        ShowValuesOnTap(view);
        return view;
    }

    /// <summary>
    /// A mouse shows the values by hovering. A finger that lifts counts as «left the chart», which
    /// hides them at once, so after a tap they are shown again: for a few seconds, or until the next touch.
    /// </summary>
    private static void ShowValuesOnTap(CartesianChart view)
    {
        var shown = 0;
        void Hide()
        {
            shown++;
            view.Tooltip?.Hide(view.CoreChart);
            view.CoreChart.Canvas.Invalidate();
        }

        view.Tapped += async (_, e) =>
        {
            if (e.Pointer.Type != PointerType.Touch) return;
            var at = e.GetPosition(view);
            var mine = ++shown;
            await Task.Delay(120); // after the chart's own hiding
            if (mine != shown || TopLevel.GetTopLevel(view) is not { } top) return;
            var points = view.GetPointsAt(new LvcPointD(at.X, at.Y)).ToArray();
            if (points.Length == 0) return;
            view.Tooltip?.Show(points, view.CoreChart);
            view.CoreChart.Canvas.Invalidate();

            void OnNextTouch(object? sender, PointerPressedEventArgs args) => Hide();
            top.AddHandler(InputElement.PointerPressedEvent, OnNextTouch, RoutingStrategies.Tunnel);
            for (var i = 0; i < 40 && mine == shown; i++) await Task.Delay(100);
            top.RemoveHandler(InputElement.PointerPressedEvent, OnNextTouch);
            if (mine == shown) Hide();
        };
    }

    /// <summary>One line per metric. Measurements without that metric are left out of its line.</summary>
    public static ISeries[] Series(ProgressChart chart)
    {
        var result = new List<ISeries>();
        foreach (var line in chart.Lines)
        {
            var points = line.Values
                .Select((value, i) => value is { } v ? new ObservablePoint(i, v) : null)
                .OfType<ObservablePoint>()
                .ToArray();
            if (points.Length == 0) continue;

            var color = SKColor.Parse(line.ColorHex);
            result.Add(new LineSeries<ObservablePoint>
            {
                Name = line.Name,
                Values = points,
                LineSmoothness = 0,
                GeometrySize = 7,
                Stroke = new SolidColorPaint(color, (float)line.Width),
                GeometryStroke = new SolidColorPaint(color, 2),
                GeometryFill = new SolidColorPaint(color),
                Fill = line.Fill ? new SolidColorPaint(color.WithAlpha(38)) : null,
            });
        }
        return result.ToArray();
    }
}
