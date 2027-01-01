using System;
using System.ComponentModel;
using AthloTrack.Services;
using AthloTrack.ViewModels;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace AthloTrack.Views;

public partial class LoginView : UserControl
{
    /// <summary>From this width the brand gets its own half (desktop, a tablet, a wide browser).</summary>
    private const double WideFrom = 900;

    private LoginViewModel? _vm;
    private bool? _wide;
    private readonly LoginFields _fields;

    /// <summary>The logo, where the opening screen's logo lands (SplashView).</summary>
    public Control LogoElement => Logo;

    public LoginView()
    {
        InitializeComponent();
        // The keyboard opens with the form (Email gets the focus); the app ends above it (App),
        // and the motto steps aside for the room.
        _ = new KeyboardInset(this, inset => Motto.IsVisible = inset <= 0);
        FormArea.SizeChanged += (_, _) => Arrange();
        SizeChanged += (_, _) => Arrange();
        // The login only ever gives way to the app after a sign-in.
        _fields = new LoginFields(this, CurrentFields, Fill, () => _vm?.SubmitCommand.Execute(null), signedIn: () => true);
    }

    /// <summary>The boxes password managers should see on this step (Services/LoginAutofill.cs).</summary>
    private LoginField[] CurrentFields() => _vm?.Step switch
    {
        LoginStep.SignIn =>
        [
            new("email", LoginFieldKind.Username, EmailBox, RememberedEmail),
            new("password", LoginFieldKind.CurrentPassword, PasswordBox),
        ],
        LoginStep.SignUp =>
        [
            new("email", LoginFieldKind.Username, EmailBox),
            new("new-password", LoginFieldKind.NewPassword, PasswordBox),
        ],
        LoginStep.Forgot => [new("email", LoginFieldKind.Username, EmailBox)],
        LoginStep.ResetCode =>
        [
            new("email", LoginFieldKind.Username, EmailBox),
            new("reset-password", LoginFieldKind.NewPassword, NewPasswordBox),
            new("reset-password-again", LoginFieldKind.NewPassword, NewPasswordAgainBox),
        ],
        _ => [],
    };

    private void Fill(LoginField field, string value)
    {
        if (ReferenceEquals(field.Box, EmailBox)) _vm?.UseFilledEmail(value);
        else field.Box.SetCurrentValue(TextBox.TextProperty, value);
    }

    /// <summary>Phone: band, card, links, motto at the bottom. Wide: brand half on the left.</summary>
    private void Arrange()
    {
        var wide = Bounds.Width >= WideFrom;
        if (wide != _wide)
        {
            _wide = wide;
            Root.ColumnDefinitions = new ColumnDefinitions(wide ? "*,560" : "*");
            if (wide)
            {
                Move(Brand, Root, 0);
                Grid.SetColumn(Brand, 0);
                Grid.SetColumn(FormArea, 1);
                Move(Motto, BrandContent);
                Motto.Foreground = Brushes.White;
                Motto.Margin = new Thickness(0, 40, 0, 0);
                Card.Margin = new Thickness(40, 0);
                FormGrid.VerticalAlignment = VerticalAlignment.Center;
                AppName.FontSize = 52;
                Tagline.FontSize = 20;
                Logo.Width = Logo.Height = 96;
            }
            else
            {
                Move(Brand, FormGrid, 0);
                Grid.SetColumn(FormArea, 0);
                Move(Motto, FormGrid);
                // Back to the theme's heading colour (follows Light/Dark).
                Motto.Bind(TextBlock.ForegroundProperty, Motto.GetResourceObservable("HeadingBrush"));
                Motto.Margin = new Thickness(16, 24, 16, 22);
                Card.Margin = new Thickness(16, -28, 16, 0);
                FormGrid.VerticalAlignment = VerticalAlignment.Stretch;
                AppName.FontSize = 30;
                Tagline.FontSize = 14;
                Logo.Width = Logo.Height = 88;
            }
        }

        // Phone: at least the screen's height, so the motto sits at the bottom.
        FormGrid.MinHeight = wide ? 0 : FormArea.Bounds.Height;
    }

    // ---- motion ----

    private System.Threading.CancellationTokenSource? _motion;

    /// <summary>The card's content changes (another step, «Άλλος χρήστης»): it slides in from the side.</summary>
    private void SlideIn() => Run(new Avalonia.Animation.Animation
    {
        Duration = TimeSpan.FromMilliseconds(260),
        Easing = new Avalonia.Animation.Easings.CubicEaseOut(),
        FillMode = Avalonia.Animation.FillMode.Backward,
        Children =
        {
            Frame(0, (OpacityProperty, 0d), (Avalonia.Media.TranslateTransform.XProperty, 18d)),
            Frame(1, (OpacityProperty, 1d), (Avalonia.Media.TranslateTransform.XProperty, 0d)),
        },
    });

    /// <summary>A wrong password or another error: the card shakes a little.</summary>
    private void Shake() => Run(new Avalonia.Animation.Animation
    {
        Duration = TimeSpan.FromMilliseconds(360),
        Children =
        {
            Frame(0, (Avalonia.Media.TranslateTransform.XProperty, 0d)),
            Frame(0.2, (Avalonia.Media.TranslateTransform.XProperty, -8d)),
            Frame(0.4, (Avalonia.Media.TranslateTransform.XProperty, 7d)),
            Frame(0.6, (Avalonia.Media.TranslateTransform.XProperty, -5d)),
            Frame(0.8, (Avalonia.Media.TranslateTransform.XProperty, 3d)),
            Frame(1, (Avalonia.Media.TranslateTransform.XProperty, 0d)),
        },
    });

    private static Avalonia.Animation.KeyFrame Frame(double cue, params (AvaloniaProperty Property, object Value)[] setters)
    {
        var frame = new Avalonia.Animation.KeyFrame { Cue = new Avalonia.Animation.Cue(cue) };
        foreach (var (property, value) in setters) frame.Setters.Add(new Avalonia.Styling.Setter(property, value));
        return frame;
    }

    private void Run(Avalonia.Animation.Animation animation)
    {
        _motion?.Cancel();
        _motion = new System.Threading.CancellationTokenSource();
        _ = animation.RunAsync(CardContent, _motion.Token);
    }

    /// <summary>Puts <paramref name="child"/> into <paramref name="panel"/> (at <paramref name="index"/>, else last).</summary>
    private static void Move(Control child, Panel panel, int? index = null)
    {
        if (ReferenceEquals(child.Parent, panel)) return;
        (child.Parent as Panel)?.Children.Remove(child);
        if (index is { } i) panel.Children.Insert(i, child);
        else panel.Children.Add(child);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_vm is not null) _vm.PropertyChanged -= OnViewModelChanged;
        _vm = DataContext as LoginViewModel;
        if (_vm is not null) _vm.PropertyChanged += OnViewModelChanged;
    }

    /// <summary>
    /// The cursor goes to the card's first box when the card changes, and once at start-up when
    /// the silent sign-in didn't happen. A failed attempt leaves the focus where the user put it.
    /// </summary>
    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_vm is null) return;
        if (e.PropertyName is nameof(LoginViewModel.Step) or nameof(LoginViewModel.IsReturning))
        {
            SlideIn();
            _fields.NotifyChanged();
        }
        // IsReady: not the silent sign-in with the saved session.
        if (e.PropertyName == nameof(LoginViewModel.IsBusy) && _vm is { IsBusy: true, IsReady: true }) _fields.NotifySubmitted();
        if (e.PropertyName == nameof(LoginViewModel.ErrorMessage) && !string.IsNullOrEmpty(_vm.ErrorMessage)) Shake();
        var opened = e.PropertyName == nameof(LoginViewModel.Step) || e.PropertyName == nameof(LoginViewModel.IsReady);
        if (opened && _vm.IsReady) Dispatcher.UIThread.Post(FocusFirst, DispatcherPriority.Background);
    }

    private void FocusFirst()
    {
        // The view may already have been replaced (signed in meanwhile).
        if (_vm is null) return;
        // The remembered user only types the password.
        TextBox box = _vm.IsCodeStep ? CodeBox : _vm.IsReturningSignIn ? PasswordBox : EmailBox;
        if (!box.IsEffectivelyVisible || TopLevel.GetTopLevel(box) is null) return;
        if (_fields.TryFocus(box)) return;
        box.Focus(NavigationMethod.Tab);
        box.CaretIndex = box.Text?.Length ?? 0;
    }
}
