using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;

namespace AthloTrack.Views.Controls;

/// <summary>
/// A long list shows part of its items and adds more near its end: set on its ScrollViewer,
/// <c>controls:LoadMoreOnScroll.Command</c> runs when the user scrolls within a screen of the bottom.
/// </summary>
public static class LoadMoreOnScroll
{
    public static readonly AttachedProperty<ICommand?> CommandProperty =
        AvaloniaProperty.RegisterAttached<ScrollViewer, ICommand?>("Command", typeof(LoadMoreOnScroll));

    static LoadMoreOnScroll()
    {
        CommandProperty.Changed.AddClassHandler<ScrollViewer>((viewer, e) =>
        {
            viewer.ScrollChanged -= OnScrollChanged;
            if (e.NewValue is not null) viewer.ScrollChanged += OnScrollChanged;
        });
    }

    public static ICommand? GetCommand(ScrollViewer viewer) => viewer.GetValue(CommandProperty);
    public static void SetCommand(ScrollViewer viewer, ICommand? value) => viewer.SetValue(CommandProperty, value);

    private static void OnScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        if (sender is not ScrollViewer viewer || GetCommand(viewer) is not { } command) return;
        // Within one screen of the end (also when the list is shorter than the screen).
        var left = viewer.Extent.Height - viewer.Offset.Y - viewer.Viewport.Height;
        if (left < viewer.Viewport.Height && command.CanExecute(null)) command.Execute(null);
    }
}
