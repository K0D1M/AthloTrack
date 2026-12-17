using AthloTrack.ViewModels;
using Avalonia;
using Avalonia.Controls;

namespace AthloTrack.Views;

/// <summary>Πρόσφατα. One column on a phone; from <see cref="WideFrom"/> attention and news go to the right.</summary>
public partial class RecentView : UserControl, IHandlesBack
{
    /// <summary>Back closes an open question first (on the home tab it would leave the app).</summary>
    public bool TryHandleBack()
    {
        if (DataContext is not RecentViewModel { Workouts.Confirm: { IsOpen: true } confirm }) return false;
        confirm.CancelCommand.Execute(null);
        return true;
    }

    private const double WideFrom = 860;
    private bool? _wide;

    public RecentView()
    {
        InitializeComponent();
        SizeChanged += (_, e) => Arrange(e.NewSize.Width >= WideFrom);
    }

    private void Arrange(bool wide)
    {
        if (wide == _wide) return;
        _wide = wide;
        Columns.ColumnDefinitions = new ColumnDefinitions(wide ? "*,24,*" : "*");
        Grid.SetColumn(Side, wide ? 2 : 0);
        Grid.SetRow(Side, wide ? 0 : 1);
        Side.Margin = wide ? default : new Thickness(0, 18, 0, 0);
    }
}
