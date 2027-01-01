using AthloTrack.ViewModels;
using AthloTrack.Views.Controls;
using LiveChartsCore.Defaults;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Painting;
using SkiaSharp;

namespace AthloTrack.Tests;

/// <summary>What the progress chart hands to LiveCharts.</summary>
public sealed class ProgressChartTests
{
    [Fact]
    public void A_missing_value_leaves_the_others_on_their_own_dates()
    {
        var chart = new ProgressChart(["01/10", "08/10", "15/10"], [new ChartLine("Βάρος", "#1565C0", [80, null, 78.5], 3, Fill: true)]);

        var line = Assert.IsType<LineSeries<ObservablePoint>>(Assert.Single(ProgressChartView.Series(chart)));

        Assert.Equal("Βάρος", line.Name);
        Assert.Equal([(0d, 80d), (2d, 78.5)], line.Values!.Select(p => (p.X!.Value, p.Y!.Value)));
    }

    [Fact]
    public void Lines_keep_their_colour_and_only_weight_is_filled()
    {
        var chart = new ProgressChart(["01/10", "08/10"],
            [new ChartLine("Βάρος", "#1565C0", [80, 79], 3, Fill: true), new ChartLine("Μέση", "#F9A825", [90, 88])]);

        var lines = ProgressChartView.Series(chart).Cast<LineSeries<ObservablePoint>>().ToArray();

        Assert.Equal([SKColor.Parse("#1565C0"), SKColor.Parse("#F9A825")], lines.Select(l => ((SolidColorPaint)l.Stroke!).Color));
        Assert.NotNull(lines[0].Fill);
        Assert.Null(lines[1].Fill);
    }

    [Fact]
    public void A_metric_never_measured_gets_no_line() =>
        Assert.Empty(ProgressChartView.Series(new ProgressChart(["01/10", "08/10"], [new ChartLine("Μέση", "#F9A825", [null, null])])));
}
