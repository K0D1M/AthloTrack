using System;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;

namespace AthloTrack.Views.Controls;

/// <summary>«Ολοκληρώθηκε»: a green ✓ that draws itself over the page and fades. Taps go through it.</summary>
public static class DrawnCheck
{
    private const double Length = 62; // of the ✓ below

    public static async void Play(Panel layer)
    {
        if (Services.MotionSettings.IsReduced) return;

        // The ✓ is one dash as long as itself, pushed out of sight and slid in.
        var thickness = 7d;
        var tick = new Path
        {
            Data = Geometry.Parse("M 28,50 L 43,65 L 71,35"),
            Stroke = Brushes.White,
            StrokeThickness = thickness,
            StrokeLineCap = PenLineCap.Round,
            StrokeJoin = PenLineJoin.Round,
            StrokeDashArray = [Length / thickness, 100],
            StrokeDashOffset = Length / thickness + 1,
        };
        var badge = new Panel
        {
            Width = 100,
            Height = 100,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
            Children = { new Ellipse { Fill = new SolidColorBrush(Color.Parse("#2E7D32")) }, tick },
        };

        layer.Children.Add(badge);
        Motion.PopIn(badge);
        await Task.Delay(90);
        tick.Transitions = [new DoubleTransition { Property = Shape.StrokeDashOffsetProperty, Duration = TimeSpan.FromMilliseconds(300), Easing = new CubicEaseInOut() }];
        tick.StrokeDashOffset = 0;
        await Task.Delay(750);
        Motion.FadeOut(badge, () => layer.Children.Remove(badge));
    }
}
