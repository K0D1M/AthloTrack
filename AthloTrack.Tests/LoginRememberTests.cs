using AthloTrack.Core.Auth;
using AthloTrack.Core.Supabase;
using AthloTrack.ViewModels;

namespace AthloTrack.Tests;

/// <summary>The login screen remembers the last user: photo, «Καλώς ήρθες ξανά», the password only.</summary>
public sealed class LoginRememberTests
{
    private static readonly Guid UserId = Guid.NewGuid();

    private sealed class Auth : IAuthService
    {
        public Task<AuthResult> SignInAsync(string email, string password) =>
            Task.FromResult(password == "secret1" ? AuthResult.Ok(UserId, "a", "r") : AuthResult.Fail("Λάθος email ή κωδικός."));
        public Task<AuthResult> RestoreSessionAsync() => Task.FromResult(AuthResult.Fail("none"));
        public Task<AuthResult> SignUpAsync(string email, string password) => Task.FromResult(AuthResult.Fail("x"));
        public Task<AuthResult> UpdatePasswordAsync(string newPassword) => Task.FromResult(AuthResult.Fail("x"));
        public Task SignOutAsync() => Task.CompletedTask;
    }

    private sealed class Coach : ISessionInitializer
    {
        public Task<bool> InitializeAsync(UserRole role, Guid authUserId) => Task.FromResult(role == UserRole.Coach);
    }

    private static LoginViewModel Create(IAppPreferences prefs) =>
        new(new Auth(), new Coach(), new SupabaseConfig { Url = "https://x.supabase.co", AnonKey = "k" }, prefs);

    private static InMemoryAppPreferences Remembered(string email = "giorgos@example.com", string? name = "Γιώργος Παπαδάκης",
        byte[]? photo = null)
    {
        var prefs = new InMemoryAppPreferences();
        prefs.Set(LoginViewModel.RememberEmailKey, email);
        prefs.Set(LoginViewModel.RememberNameKey, name);
        if (photo is not null) prefs.Set(LoginViewModel.RememberPhotoKey, Convert.ToBase64String(photo));
        return prefs;
    }

    [Fact]
    public void A_first_visit_shows_the_empty_form()
    {
        var vm = Create(new InMemoryAppPreferences());

        Assert.False(vm.IsReturning);
        Assert.True(vm.ShowsEmail);
        Assert.True(vm.ShowsTitle);
    }

    [Fact]
    public void The_last_user_is_greeted_by_name_and_types_only_the_password()
    {
        var vm = Create(Remembered(photo: [1, 2, 3]));

        Assert.True(vm.IsReturningSignIn);
        Assert.Equal("giorgos@example.com", vm.Email);
        Assert.False(vm.ShowsEmail);
        Assert.True(vm.ShowsPassword);
        Assert.False(vm.ShowsTitle);
        Assert.Equal("Καλώς ήρθες ξανά, Γιώργο", vm.WelcomeBack); // the vocative
        Assert.Equal([1, 2, 3], vm.RememberedPhoto);
        Assert.Equal("Γ", vm.RememberedInitial);
    }

    [Fact]
    public void Without_a_saved_name_the_greeting_has_none()
    {
        var vm = Create(Remembered(name: null));

        Assert.Equal("Καλώς ήρθες ξανά", vm.WelcomeBack);
        Assert.Equal("G", vm.RememberedInitial); // from the email
    }

    [Fact]
    public void Another_user_gets_the_empty_form()
    {
        var vm = Create(Remembered());
        vm.Password = "typed";

        vm.OtherUserCommand.Execute(null);

        Assert.False(vm.IsReturning);
        Assert.True(vm.ShowsEmail);
        Assert.Equal(string.Empty, vm.Email);
        Assert.Equal(string.Empty, vm.Password);
    }

    [Fact]
    public async Task Signing_in_remembers_the_email_and_another_user_replaces_the_name_and_photo()
    {
        var prefs = Remembered(photo: [9]);
        var vm = Create(prefs);
        vm.OtherUserCommand.Execute(null);
        vm.Email = "maria@example.com";
        vm.Password = "secret1";

        await vm.SubmitCommand.ExecuteAsync(null);

        Assert.Equal("maria@example.com", prefs.Get(LoginViewModel.RememberEmailKey));
        Assert.Null(prefs.Get(LoginViewModel.RememberNameKey)); // filled again once the profile loads
        Assert.Null(prefs.Get(LoginViewModel.RememberPhotoKey));
    }

    [Fact]
    public async Task The_same_user_keeps_their_name_and_photo()
    {
        var prefs = Remembered(photo: [9]);
        var vm = Create(prefs);
        vm.Password = "secret1";

        await vm.SubmitCommand.ExecuteAsync(null);

        Assert.Equal("Γιώργος Παπαδάκης", prefs.Get(LoginViewModel.RememberNameKey));
        Assert.NotNull(prefs.Get(LoginViewModel.RememberPhotoKey));
    }

    [Fact]
    public async Task A_wrong_password_keeps_the_greeting()
    {
        var vm = Create(Remembered());
        vm.Password = "wrong-pass";

        await vm.SubmitCommand.ExecuteAsync(null);

        Assert.True(vm.IsReturningSignIn);
        Assert.Equal("Λάθος email ή κωδικός.", vm.ErrorMessage);
    }

    [Fact]
    public void Forgot_password_and_new_account_from_the_greeting()
    {
        var vm = Create(Remembered());

        vm.ShowForgotCommand.Execute(null);
        Assert.True(vm.ShowsEmail);
        Assert.Equal("giorgos@example.com", vm.Email); // the code goes to them
        vm.BackCommand.Execute(null);
        Assert.True(vm.IsReturningSignIn);

        vm.ShowSignUpCommand.Execute(null);
        Assert.Equal(string.Empty, vm.Email); // a new account starts empty
        Assert.False(vm.IsReturning);
    }
}
