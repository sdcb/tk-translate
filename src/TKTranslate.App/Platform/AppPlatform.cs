using TKTranslate.Updates;

namespace TKTranslate.Platform;

/// <summary>
/// What differs between the hosts (desktop, Android): set by the host before Avalonia starts, read by the shared app.
/// </summary>
public static class AppPlatform
{
    /// <summary>How API keys are protected.</summary>
    public static ISecretProtector Secrets { get; set; } = new PlainSecretProtector();

    /// <summary>How an update is installed; null when this host cannot update itself.</summary>
    public static IUpdateInstaller? Updater { get; set; }

    /// <summary>
    /// The platform part of release asset names (<c>win-x64</c>, <c>osx-arm64</c>, <c>linux-x64</c>, <c>android</c>), or
    /// null when this host has no release package.
    /// </summary>
    public static string? Target => Updater?.Target;

    /// <summary>True on a phone: no window, a narrow screen, no keyboard shortcuts.</summary>
    public static bool IsMobile { get; set; }

    /// <summary>Where the app keeps its data (providers, history, update downloads).</summary>
    public static string DataDirectory { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify),
        "TKTranslate");
}
