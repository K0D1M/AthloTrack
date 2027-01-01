using System;
using AthloTrack.Services;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;

namespace AthloTrack.Views.Controls;

/// <summary>
/// Opens and closes its content (a month, a week) by growing its height. The content isn't laid out
/// while closed. What is open when the page appears is simply there.
/// </summary>
public sealed class Reveal : Decorator
{
    public static readonly StyledProperty<bool> IsOpenProperty = AvaloniaProperty.Register<Reveal, bool>(nameof(IsOpen));

    private static readonly StyledProperty<double> ShareProperty = AvaloniaProperty.Register<Reveal, double>("Share");

    /// <summary>Taller content would have to race past: it opens at once.</summary>
    private const double TallestAnimated = 1400;

    static Reveal()
    {
        ClipToBoundsProperty.OverrideDefaultValue<Reveal>(true);
        AffectsMeasure<Reveal>(ShareProperty);
    }

    public bool IsOpen
    {
        get => GetValue(IsOpenProperty);
        set => SetValue(IsOpenProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsOpenProperty)
        {
            var animate = IsLoaded && IsEffectivelyVisible && !MotionSettings.IsReduced;
            if (IsOpen && Child is { } child)
            {
                child.IsVisible = true;
                if (animate)
                {
                    child.Measure(new Size(Bounds.Width, double.PositiveInfinity));
                    animate = child.DesiredSize.Height <= TallestAnimated;
                }
            }
            else if (animate)
            {
                animate = Bounds.Height <= TallestAnimated;
            }
            Transitions = animate
                ? [new DoubleTransition { Property = ShareProperty, Duration = TimeSpan.FromMilliseconds(220), Easing = new CubicEaseOut() }]
                : null;
            SetValue(ShareProperty, IsOpen ? 1d : 0d);
        }
        if (Child is { } content && (change.Property == ShareProperty || change.Property == ChildProperty))
            content.IsVisible = IsOpen || GetValue(ShareProperty) > 0;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (Child is not { IsVisible: true } child) return default;
        child.Measure(availableSize.WithHeight(double.PositiveInfinity));
        return new Size(child.DesiredSize.Width, child.DesiredSize.Height * GetValue(ShareProperty));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        // Full height from the top; the clip uncovers it.
        Child?.Arrange(new Rect(0, 0, finalSize.Width, Math.Max(finalSize.Height, Child.DesiredSize.Height)));
        return finalSize;
    }
}
