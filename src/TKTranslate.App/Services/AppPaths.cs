using TKTranslate.Platform;

namespace TKTranslate.Services;

public static class AppPaths
{
    /// <summary><c>%LOCALAPPDATA%\TKTranslate</c> on the desktop, the app's files folder on Android.</summary>
    public static string DataDirectory => AppPlatform.DataDirectory;
}
