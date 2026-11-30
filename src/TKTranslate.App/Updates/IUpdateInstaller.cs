namespace TKTranslate.Updates;

/// <summary>How this copy of the app was installed, which decides whether it can update itself.</summary>
public enum InstallKind
{
    /// <summary>Made by the installer: updates in place.</summary>
    Installed,

    /// <summary>Unpacked by hand (zip, tar.gz, <c>dotnet run</c>): the person downloads the new version.</summary>
    Portable,

    /// <summary>Installed where this user cannot write: the person downloads the new version.</summary>
    ReadOnly,
}

/// <summary>What the installer needs once the package is ready.</summary>
public sealed record InstallRequest(string WorkDirectory, string LogFile, int ProcessId, bool Relaunch);

/// <summary>An update that cannot be installed; the message is shown to the person.</summary>
public sealed class UpdateInstallException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Installs a downloaded release package on one platform.</summary>
public interface IUpdateInstaller
{
    /// <summary>The platform part of the release asset names: <c>win-x64</c>, <c>osx-arm64</c>, <c>linux-x64</c>, <c>android</c>.</summary>
    string Target { get; }

    /// <summary>The end of the asset name this installer takes, e.g. <c>-win-x64-setup.exe</c>.</summary>
    string PackageSuffix { get; }

    /// <summary>Where the app is installed.</summary>
    string Location { get; }

    /// <summary>Whether this copy can update itself.</summary>
    InstallKind Detect();

    /// <summary>True when <see cref="LaunchInstall"/> needs the app to quit (the desktop installers replace its files).</summary>
    bool QuitsApp { get; }

    /// <summary>Checks and unpacks the downloaded package; returns what <see cref="LaunchInstall"/> takes.</summary>
    Task<string> PrepareAsync(string package, string workDirectory, CancellationToken cancellationToken);

    /// <summary>Starts the installation (a helper that waits for the app to quit, or the system installer).</summary>
    void LaunchInstall(string prepared, InstallRequest request);
}
