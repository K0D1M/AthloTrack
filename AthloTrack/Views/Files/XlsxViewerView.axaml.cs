using AthloTrack.ViewModels.Files;
using AthloTrack.Views.Controls;
using Avalonia.Controls;
using Avalonia.Input;

namespace AthloTrack.Views.Files;

public partial class XlsxViewerView : UserControl
{
    /// <summary>The zoom when two fingers went down (the pinch's scale is relative to it).</summary>
    private double? _pinchStart;

    public XlsxViewerView()
    {
        InitializeComponent();

        // Two fingers zoom (phone); Ctrl + wheel (PC).
        Scroller.GestureRecognizers.Add(new PinchGestureRecognizer());
        Scroller.AddHandler(InputElement.PinchEvent, OnPinch);
        Scroller.AddHandler(InputElement.PinchEndedEvent, (_, _) => _pinchStart = null);
        Scroller.AddHandler(PointerWheelChangedEvent, OnWheel, Avalonia.Interactivity.RoutingStrategies.Tunnel);

        // Each sheet starts at its top-left corner, zoomed to fit a phone.
        DataContextChanged += (_, _) =>
        {
            if (Vm is not { } vm) return;
            vm.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName != nameof(XlsxViewerViewModel.SelectedSheet)) return;
                Scroller.Offset = default;
                Fit();
            };
            Fit();
        };
    }

    private XlsxViewerViewModel? Vm => DataContext as XlsxViewerViewModel;

    private void Fit()
    {
        if (Vm is not { SelectedSheet: { } sheet } vm) return;
        if (Scroller.Bounds.Width > 0)
        {
            vm.FitWidth(SheetGrid.NaturalWidth(sheet), Scroller.Bounds.Width);
            return;
        }

        // Not laid out yet: once it is.
        void OnFirstSize(object? s, SizeChangedEventArgs e)
        {
            Scroller.SizeChanged -= OnFirstSize;
            if (e.NewSize.Width > 0) vm.FitWidth(SheetGrid.NaturalWidth(sheet), e.NewSize.Width);
        }
        Scroller.SizeChanged += OnFirstSize;
    }

    private void OnPinch(object? sender, PinchEventArgs e)
    {
        if (Vm is not { } vm) return;
        _pinchStart ??= vm.Zoom;
        vm.SetZoom(_pinchStart.Value * e.Scale);
        e.Handled = true;
    }

    private void OnWheel(object? sender, PointerWheelEventArgs e)
    {
        if (Vm is not { } vm || (e.KeyModifiers & KeyModifiers.Control) == 0) return;
        vm.SetZoom(vm.Zoom * (e.Delta.Y > 0 ? 1.1 : 1 / 1.1));
        e.Handled = true;
    }
}
