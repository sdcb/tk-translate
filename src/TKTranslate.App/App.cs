using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Microsoft.Extensions.DependencyInjection;
using TKTranslate.Services;
using TKTranslate.Settings;
using TKTranslate.Updates;
using TKTranslate.ViewModels;
using TKTranslate.Views;

namespace TKTranslate;

/// <summary>
/// The application. Arc needs nothing here: no base class, no App.axaml and no styles. UseArcApp() (AppSetup.cs)
/// registers the themes, and Arc's base theme styles the window and the Avalonia controls Arc's templates use.
/// </summary>
public class App : Application
{
    /// <summary>The app's services (Services/AppServices.cs), built when the app starts.</summary>
    public static IServiceProvider Services { get; private set; } = null!;

    public override void OnFrameworkInitializationCompleted()
    {
        Services = AppServices.Build();
        // Every theme change (the top bar's switch, the Settings page, your own ArcTheme.Apply calls) is saved.
        AppSettings.Current.TrackTheme();
        switch (ApplicationLifetime)
        {
            // A desktop window.
            case IClassicDesktopStyleApplicationLifetime desktop:
                desktop.MainWindow = new MainWindow { DataContext = CreateMainViewModel() };
                // The update helper waits for this process to end before it installs.
                Services.GetRequiredService<UpdateService>().QuitRequested += (_, _) => desktop.Shutdown();
                break;
            // A browser page or a phone screen: the content without a window.
            case ISingleViewApplicationLifetime singleView:
                singleView.MainView = new MainView { DataContext = CreateMainViewModel() };
                break;
        }
        Services.GetRequiredService<UpdateService>().Start();
        base.OnFrameworkInitializationCompleted();
    }

    private static MainViewModel CreateMainViewModel() => Services.GetRequiredService<MainViewModel>();
}
