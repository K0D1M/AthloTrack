using AthloTrack.Core.Auth;
using AthloTrack.Core.Supabase;
using AthloTrack.ViewModels;

namespace AthloTrack.Tests;

/// <summary>An email filled in by a password manager (Bitwarden…) on the login card.</summary>
public sealed class LoginAutofillTests
{
    private static LoginViewModel Create(string? remembered = null)
    {
        var prefs = new InMemoryAppPreferences();
        if (remembered is not null)
        {
            prefs.Set(LoginViewModel.RememberEmailKey, remembered);
            prefs.Set(LoginViewModel.RememberNameKey, "Γιώργος Παπαδάκης");
        }
        return new LoginViewModel(null!, null!, new SupabaseConfig { Url = "https://x.supabase.co", AnonKey = "k" }, prefs);
    }

    [Fact]
    public void On_an_empty_form_the_email_goes_in_its_box()
    {
        var vm = Create();

        vm.UseFilledEmail("maria@example.com");

        Assert.Equal("maria@example.com", vm.Email);
        Assert.True(vm.ShowsEmail);
    }

    [Fact]
    public void The_remembered_users_own_email_keeps_the_greeting()
    {
        var vm = Create("giorgos@example.com");

        vm.UseFilledEmail("Giorgos@example.com ");

        Assert.True(vm.IsReturningSignIn);
        Assert.False(vm.ShowsEmail);
    }

    [Fact]
    public void Another_accounts_email_shows_the_box_and_keeps_the_filled_password()
    {
        var vm = Create("giorgos@example.com");
        vm.Password = "filled-first";

        vm.UseFilledEmail("maria@example.com");

        Assert.False(vm.IsReturning);
        Assert.True(vm.ShowsEmail);
        Assert.Equal(("maria@example.com", "filled-first"), (vm.Email, vm.Password));
    }
}
