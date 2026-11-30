using Android.App;
using Android.Content.PM;
using Android.Runtime;
using Avalonia;
using Avalonia.Android;
using Avalonia.Media;
using TKTranslate.Platform;

namespace TKTranslate.Android;

/// <summary>The Android process: the shared app on this phone's keystore and updater.</summary>
[Application]
public sealed class AndroidApp : AvaloniaAndroidApplication<App>
{
    public AndroidApp(IntPtr handle, JniHandleOwnership ownership)
        : base(handle, ownership)
    {
    }

    public override void OnCreate()
    {
        // Before Avalonia starts: where the data lives, how keys are kept, how updates are installed.
        AppPlatform.IsMobile = true;
        AppPlatform.DataDirectory = Path.Combine(FilesDir!.AbsolutePath, "TKTranslate");
        AppPlatform.Secrets = new KeystoreSecretProtector();
        AppPlatform.Updater = new AndroidUpdateInstaller(this);
        Settings.AppSettings.Store = new Settings.FileSettingsStore(Path.Combine(AppPlatform.DataDirectory, "settings.json"));
        base.OnCreate();
    }

    protected override AppBuilder CustomizeAppBuilder(AppBuilder builder) =>
        base.CustomizeAppBuilder(builder)
            .ConfigureFonts(fonts => fonts.AddFontCollection(new AndroidSystemFontCollection(fonts.SystemFonts)))
            .UseArcApp();
}

[Activity(Label = "TKTranslate", MainLauncher = true, Icon = "@mipmap/tktranslate",
    Theme = "@style/Theme.AppCompat.DayNight.NoActionBar",
    LaunchMode = LaunchMode.SingleTask,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.UiMode | ConfigChanges.ScreenLayout |
                           ConfigChanges.SmallestScreenSize | ConfigChanges.Density | ConfigChanges.FontScale |
                           ConfigChanges.Keyboard | ConfigChanges.KeyboardHidden,
    WindowSoftInputMode = global::Android.Views.SoftInput.AdjustResize)]
public sealed class MainActivity : AvaloniaMainActivity
{
}
