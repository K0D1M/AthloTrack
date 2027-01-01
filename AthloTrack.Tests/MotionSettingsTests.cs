using AthloTrack.Core.Auth;
using AthloTrack.Services;
using AthloTrack.ViewModels;

namespace AthloTrack.Tests;

/// <summary>«Λιγότερη κίνηση» in Ρυθμίσεις.</summary>
public sealed class MotionSettingsTests : IDisposable
{
    private readonly InMemoryAppPreferences _prefs = new();

    public void Dispose()
    {
        MotionSettings.DevicePrefersReduced = null;
        new MotionSettings(new InMemoryAppPreferences()).Apply();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Until_the_user_chooses_it_follows_the_device(bool device)
    {
        MotionSettings.DevicePrefersReduced = () => device;

        var settings = new MotionSettings(_prefs);
        settings.Apply();

        Assert.Equal((device, device), (settings.Reduce, MotionSettings.IsReduced));
    }

    [Fact]
    public void The_users_choice_wins_over_the_device_and_is_remembered()
    {
        MotionSettings.DevicePrefersReduced = () => true;

        new MotionSettings(_prefs).Set(false);

        Assert.False(MotionSettings.IsReduced);
        Assert.False(new MotionSettings(_prefs).Reduce);
    }

    [Fact]
    public void The_settings_page_shows_and_applies_it()
    {
        var settings = new MotionSettings(_prefs);
        var vm = new SettingsViewModel(null!, new SessionState(), null!, null!, null!, motion: settings);
        Assert.False(vm.ReduceMotion);
        Assert.Null(_prefs.Get(MotionSettings.Key)); // opening the page chooses nothing

        vm.ReduceMotion = true;

        Assert.True(MotionSettings.IsReduced);
        Assert.True(settings.Reduce);
    }
}
