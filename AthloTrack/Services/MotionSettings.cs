using System;
using AthloTrack.Core.Auth;

namespace AthloTrack.Services;

/// <summary>
/// «Λιγότερη κίνηση»: pages, lists and windows appear without moving. Until the user chooses, it
/// follows the phone's or browser's own «reduce motion». Remembered on this device.
/// </summary>
public sealed class MotionSettings(IAppPreferences preferences)
{
    public const string Key = "app.reduce_motion";

    /// <summary>Set by a head that can tell: the device asks for reduced motion.</summary>
    public static Func<bool>? DevicePrefersReduced { get; set; }

    /// <summary>What the animations check (Views/Motion.cs).</summary>
    public static bool IsReduced { get; private set; }

    /// <summary>Raised when <see cref="IsReduced"/> changes.</summary>
    public static event Action? Changed;

    public bool Reduce => preferences.Get(Key) switch
    {
        "1" => true,
        "0" => false,
        _ => DevicePrefersReduced?.Invoke() ?? false,
    };

    public void Set(bool reduce)
    {
        preferences.Set(Key, reduce ? "1" : "0");
        Apply();
    }

    /// <summary>At start-up, and after a change.</summary>
    public void Apply()
    {
        if (IsReduced == Reduce) return;
        IsReduced = Reduce;
        Changed?.Invoke();
    }
}
