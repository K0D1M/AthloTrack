using System;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using AthloTrack.Services;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;

namespace AthloTrack.Views;

/// <summary>Where a new page comes from.</summary>
public enum PageDirection { None, FromRight, FromLeft }

/// <summary>
/// Short code-started animations (pages, windows, counters); the style-driven ones are in
/// Styles/Entrances.axaml and Styles/Motion.axaml. With «Λιγότερη κίνηση» things only fade.
/// </summary>
public static class Motion
{
    private static readonly Animation PageIn = Build(200, (TranslateTransform.YProperty, 10, 0));
    private static readonly Animation FromRight = Build(260, (TranslateTransform.XProperty, 44, 0));
    private static readonly Animation FromLeft = Build(260, (TranslateTransform.XProperty, -44, 0));
    private static readonly Animation Fade = Build(150);
    private static readonly Animation RootIn = Build(250);
    private static readonly Animation Pop = Build(240, new BackEaseOut(),
        (ScaleTransform.ScaleXProperty, 0.9, 1), (ScaleTransform.ScaleYProperty, 0.9, 1));

    /// <summary>The last show/hide of each control: a newer one overrules a hide still fading.</summary>
    private static readonly ConditionalWeakTable<Control, CancellationTokenSource> Running = new();

    /// <summary>A newly shown page slides in from the side it lies on, or rises a little.</summary>
    public static void ShowPage(Visual target, PageDirection direction) => _ = (MotionSettings.IsReduced ? Fade
        : direction switch { PageDirection.FromRight => FromRight, PageDirection.FromLeft => FromLeft, _ => PageIn }).RunAsync(target);

    /// <summary>Something over the page (a dimmed backdrop, a photo) fades in.</summary>
    public static void FadeIn(Visual target) => _ = Fade.RunAsync(target);

    /// <summary>A new root screen (login ↔ main) fades in.</summary>
    public static void FadeInRoot(Visual target) => _ = RootIn.RunAsync(target);

    /// <summary>A window or menu pops up from <paramref name="origin"/> (default: its centre).</summary>
    public static void PopIn(Control target, RelativePoint? origin = null)
    {
        Restart(target);
        target.RenderTransformOrigin = origin ?? RelativePoint.Center;
        _ = (MotionSettings.IsReduced ? Fade : Pop).RunAsync(target);
    }

    /// <summary>Fades out, then <paramref name="done"/> (hide or remove it); at once with less motion.</summary>
    public static async void FadeOut(Control target, Action done)
    {
        var token = Restart(target);
        if (MotionSettings.IsReduced || TopLevel.GetTopLevel(target) is null)
        {
            done();
            return;
        }
        target.Transitions = [new DoubleTransition { Property = Visual.OpacityProperty, Duration = TimeSpan.FromMilliseconds(120) }];
        target.Opacity = 0;
        await Task.Delay(130);
        target.Transitions = null;
        target.Opacity = 1;
        if (!token.IsCancellationRequested) done();
    }

    private static CancellationToken Restart(Control target)
    {
        if (Running.TryGetValue(target, out var old))
        {
            old.Cancel();
            Running.Remove(target);
        }
        var mine = new CancellationTokenSource();
        Running.Add(target, mine);
        return mine.Token;
    }

    // ---- a number that counts up ----

    /// <summary>On a TextBlock: shows the number, counting up to it from what it showed before.</summary>
    public static readonly AttachedProperty<int> CountToProperty =
        AvaloniaProperty.RegisterAttached<TextBlock, int>("CountTo", typeof(Motion), -1);

    public static int GetCountTo(TextBlock element) => element.GetValue(CountToProperty);
    public static void SetCountTo(TextBlock element, int value) => element.SetValue(CountToProperty, value);

    static Motion() => CountToProperty.Changed.AddClassHandler<TextBlock>((text, e) => Count(text, e.GetNewValue<int>()));

    private static void Count(TextBlock text, int to)
    {
        var from = int.TryParse(text.Text, out var shown) ? shown : 0;
        if (MotionSettings.IsReduced || from >= to)
        {
            text.Text = to.ToString();
            return;
        }
        text.Text = from.ToString();
        var start = DateTime.UtcNow;
        DispatcherTimer.Run(() =>
        {
            if (GetCountTo(text) != to) return false; // a newer number took over
            var t = Math.Min(1, (DateTime.UtcNow - start).TotalMilliseconds / 350);
            text.Text = ((int)Math.Round(from + (to - from) * (1 - Math.Pow(1 - t, 3)))).ToString();
            return t < 1;
        }, TimeSpan.FromMilliseconds(30));
    }

    // ---- building ----

    private static Animation Build(int ms, params (AvaloniaProperty Property, double From, double To)[] moves) =>
        Build(ms, new CubicEaseOut(), moves);

    private static Animation Build(int ms, Easing easing, params (AvaloniaProperty Property, double From, double To)[] moves)
    {
        var from = new KeyFrame { Cue = new Cue(0), Setters = { new Setter(Visual.OpacityProperty, 0d) } };
        var to = new KeyFrame { Cue = new Cue(1), Setters = { new Setter(Visual.OpacityProperty, 1d) } };
        foreach (var (property, start, end) in moves)
        {
            from.Setters.Add(new Setter(property, start));
            to.Setters.Add(new Setter(property, end));
        }

        return new Animation
        {
            Duration = TimeSpan.FromMilliseconds(ms),
            Easing = easing,
            FillMode = FillMode.Backward,
            Children = { from, to },
        };
    }
}
