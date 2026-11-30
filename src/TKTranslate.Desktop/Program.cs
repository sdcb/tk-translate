using Avalonia;
using TKTranslate.Platform;
using TKTranslate.Updates;

namespace TKTranslate.Desktop;

internal static class Program
{
    // Avalonia is not ready until Main runs: do not use any Avalonia or Arc API before BuildAvaloniaApp().
    [STAThread]
    public static void Main(string[] args)
    {
        ConfigurePlatform();
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    // Also used by the XAML previewer of your IDE. UseArcApp() (AppSetup.cs) sets up the fonts, Arc and the theme.
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
                  .UsePlatformDetect()
                  .UseArcApp()
                  .UseChineseFonts()
                  .LogToTrace();

    /// <summary>This system's key protection and updater.</summary>
    private static void ConfigurePlatform()
    {
        if (OperatingSystem.IsWindows())
        {
            AppPlatform.Secrets = new DpapiSecretProtector();
            AppPlatform.Updater = new WindowsUpdateInstaller();
        }
        else if (OperatingSystem.IsMacOS())
        {
            AppPlatform.Secrets = new KeychainSecretProtector();
            AppPlatform.Updater = new MacUpdateInstaller();
        }
        else if (OperatingSystem.IsLinux())
        {
            AppPlatform.Secrets = SecretToolProtector.IsAvailable ? new SecretToolProtector() : new PlainSecretProtector();
            AppPlatform.Updater = new LinuxUpdateInstaller();
        }
    }
}
