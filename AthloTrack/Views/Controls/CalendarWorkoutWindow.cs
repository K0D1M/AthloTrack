using System;
using AthloTrack.ViewModels;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace AthloTrack.Views.Controls;

/// <summary>
/// Ημερολόγιο: a tapped workout, whole, in a window over the calendar: whose it is, when, the answer,
/// the formatted text, and a link to it on the athlete's profile (to answer or edit it).
/// </summary>
public static class CalendarWorkoutWindow
{
    public static void Show(Visual anchor, CalendarEntryViewModel entry, Action openInProfile)
    {
        Action? close = null;
        var content = new StackPanel { Spacing = 10 };

        var when = new TextBlock { Text = entry.DateText, FontSize = 13, TextWrapping = TextWrapping.Wrap };
        when.Bind(TextBlock.ForegroundProperty, when.GetResourceObservable("MutedTextBrush"));
        content.Children.Add(when);

        if (entry.IsAnswered)
        {
            var answer = new TextBlock { Text = (entry.IsDone ? "✓ " : "✗ ") + entry.StatusText, FontWeight = FontWeight.SemiBold };
            answer.Bind(TextBlock.ForegroundProperty, answer.GetResourceObservable(entry.IsDone ? "SuccessBrush" : "DangerBrush"));
            content.Children.Add(answer);
        }

        content.Children.Add(new WorkoutText { Text = entry.FullText });

        var link = new Button { Content = "Άνοιγμα στο προφίλ ›" };
        link.Classes.Add("showmore");
        link.Click += (_, _) =>
        {
            close?.Invoke();
            openInProfile();
        };
        content.Children.Add(link);

        close = OverlayDialog.Show(anchor, entry.AthleteName, content);
    }
}
