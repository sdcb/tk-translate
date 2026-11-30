using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using TKTranslate.Settings;

[assembly: AvaloniaTestApplication(typeof(TKTranslate.Tests.TestApp))]
[assembly: AvaloniaTestFramework]
[assembly: AvaloniaTestIsolation(AvaloniaTestIsolationLevel.PerTest)]
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace TKTranslate.Tests;

public static class TestApp
{
    public static AppBuilder BuildAvaloniaApp()
    {
        // Tests must never read or change the person's own settings file.
        AppSettings.Store = Settings;
        return AppBuilder.Configure<App>()
                         .UseArcApp()
                         .UseSkia()
                         .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
                         // After the headless platform: options set before it do not reach the font manager here.
                         .UseChineseFonts();
    }

    public static MemorySettingsStore Settings { get; } = new();
}
