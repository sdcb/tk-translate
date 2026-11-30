using Microsoft.Extensions.DependencyInjection;
using TKTranslate.Core;
using TKTranslate.Platform;
using TKTranslate.Updates;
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
        services.AddSingleton(_ => new UpdateService(new GitHubReleaseFeed(), new UpdateDownloader(), AppPlatform.Updater));
        services.AddSingleton(sp => new MainViewModel(sp.GetRequiredService<ProviderStore>(), sp.GetRequiredService<HistoryStore>(), sp.GetRequiredService<ChatCompletionClient>(), sp.GetRequiredService<UpdateService>()));
        services.AddTransient(sp => new SettingsViewModel(sp.GetRequiredService<ProviderStore>(), sp.GetRequiredService<ChatCompletionClient>(), sp.GetRequiredService<UpdateService>()));
        return services.BuildServiceProvider();
    }
}
