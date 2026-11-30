namespace TKTranslate.Services;

public static class AppPaths
{
    /// <summary><c>%LOCALAPPDATA%\TKTranslate</c> (or the platform's equivalent).</summary>
    public static string DataDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify),
        "TKTranslate");
}
