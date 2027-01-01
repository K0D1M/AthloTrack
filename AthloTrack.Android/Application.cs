using Android.App;
using Android.Runtime;
using Avalonia;
using Avalonia.Android;
using AthloTrack.Android.Services;
using AthloTrack.Core.Auth;
using Microsoft.Extensions.DependencyInjection;

namespace AthloTrack.Android
{
    [Application]
    public class Application : AvaloniaAndroidApplication<App>
    {
        protected Application(nint javaReference, JniHandleOwnership transfer) : base(javaReference, transfer)
        {
        }

        protected override AppBuilder CustomizeAppBuilder(AppBuilder builder)
        {
            AthloTrack.AppBootstrap.RegisterPlatformServices = services =>
            {
                services.AddSingleton<ICredentialStore, AndroidCredentialStore>();
                services.AddSingleton<IAppPreferences, AndroidAppPreferences>();
                // Προπονήσεις and Ημερολόγιο without internet (Core.Offline).
                services.AddSingleton<AthloTrack.Core.Offline.IOfflineStore, AndroidOfflineStore>();
                services.AddSingleton<AthloTrack.Core.Push.IPushTokenProvider, FirebaseTokenProvider>();
            };
            // «Κατάργηση κινούμενων εικόνων» in the phone's settings sets this scale to 0.
            AthloTrack.Services.MotionSettings.DevicePrefersReduced = () =>
                global::Android.Provider.Settings.Global.GetFloat(ContentResolver, global::Android.Provider.Settings.Global.AnimatorDurationScale, 1f) == 0f;
            PushNotifications.EnsureChannel(this);
            // «Νέα έκδοση»: this APK reads the "android" entry of athlotrack.gr/version/latest.json.
            AthloTrack.Services.UpdateChecker.Channel = "android";

            return base.CustomizeAppBuilder(builder)
            .WithAppFonts();
        }
    }
}
