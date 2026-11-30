using Microsoft.Extensions.DependencyInjection;
using TKTranslate.Core;
using TKTranslate.ViewModels;

namespace TKTranslate.Services;

/// <summary>The app's services, registered with their types written out (no assembly scanning, trimming safe).</summary>
public static class AppServices
{
    public static IServiceProvider Build()
    {
        var services = new ServiceCollection();
        services.AddSingleton(_ => new ProviderStore());
        services.AddSingleton(_ => new HistoryStore());
        services.AddSingleton(_ => new ChatCompletionClient());
        services.AddSingleton<MainViewModel>();
        services.AddTransient<SettingsViewModel>();
        return services.BuildServiceProvider();
    }
}
