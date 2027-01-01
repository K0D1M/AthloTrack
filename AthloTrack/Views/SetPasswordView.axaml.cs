using AthloTrack.Services;
using AthloTrack.ViewModels;
using Avalonia.Controls;

namespace AthloTrack.Views;

public partial class SetPasswordView : UserControl
{
    private bool _saved;

    public SetPasswordView()
    {
        InitializeComponent();
        var fields = new LoginFields(this,
            () =>
            [
                new("set-password", LoginFieldKind.NewPassword, NewPasswordBox),
                new("set-password-again", LoginFieldKind.NewPassword, ConfirmPasswordBox),
            ],
            (field, value) => field.Box.SetCurrentValue(TextBox.TextProperty, value),
            () => (DataContext as SetPasswordViewModel)?.SaveCommand.Execute(null),
            signedIn: () => _saved);
        DataContextChanged += (_, _) =>
        {
            if (DataContext is not SetPasswordViewModel vm) return;
            vm.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName != nameof(SetPasswordViewModel.IsBusy)) return;
                // Saving, until an error says otherwise; «Αποσύνδεση» never sets it.
                _saved = vm.IsBusy;
                if (vm.IsBusy) fields.NotifySubmitted();
            };
        };
    }
}
