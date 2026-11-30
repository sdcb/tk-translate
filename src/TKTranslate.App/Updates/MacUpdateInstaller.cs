namespace TKTranslate.Updates;

/// <summary>
/// Updates TKTranslate.app by replacing the bundle (ported from Octopus). The update is a zip of the signed app; it is
/// unpacked and its code signature checked before the app quits, and the helper only swaps the folders.
/// </summary>
public sealed class MacUpdateInstaller : IUpdateInstaller
{
    public const string ExecutableName = "TKTranslate";

    private readonly string? _bundle;

    /// <param name="appDirectory">The folder of the executable (<c>TKTranslate.app/Contents/MacOS</c>); the running app's by default.</param>
    public MacUpdateInstaller(string? appDirectory = null, string? target = null)
    {
        var directory = Path.GetFullPath(appDirectory ?? AppContext.BaseDirectory);
        _bundle = BundleOf(directory);
        Location = _bundle ?? Path.TrimEndingDirectorySeparator(directory);
        Target = target ?? UpdateHelper.Target("osx");
    }

    public string Target { get; }

    public string PackageSuffix => $"-{Target}.zip";

    public string Location { get; }

    public bool QuitsApp => true;

    public InstallKind Detect()
    {
        // Not in a bundle (dotnet run), or run where it was opened (a dmg, a quarantined download Gatekeeper moved).
        if (_bundle is null || _bundle.Contains("/AppTranslocation/", StringComparison.Ordinal) || _bundle.StartsWith("/Volumes/", StringComparison.Ordinal))
        {
            return InstallKind.Portable;
        }
        var parent = Path.GetDirectoryName(_bundle);
        return parent is not null && UpdateHelper.CanWrite(parent) && UpdateHelper.CanWrite(_bundle)
            ? InstallKind.Installed
            : InstallKind.ReadOnly;
    }

    public async Task<string> PrepareAsync(string package, string workDirectory, CancellationToken cancellationToken)
    {
        if (!package.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            throw new UpdateInstallException($"不是 macOS 应用压缩包：{Path.GetFileName(package)}");
        }
        var extracted = Path.Combine(workDirectory, "app");
        if (Directory.Exists(extracted))
        {
            Directory.Delete(extracted, recursive: true);
        }
        Directory.CreateDirectory(extracted);
        // ditto keeps what a zip of a signed app needs: symbolic links, extended attributes, the signature's resources.
        var unzip = await UpdateHelper.RunAsync("/usr/bin/ditto", ["-x", "-k", package, extracted], TimeSpan.FromMinutes(5), cancellationToken);
        if (!unzip.Succeeded)
        {
            throw new UpdateInstallException($"更新包无法解压：{LastLine(unzip.StandardError)}");
        }

        var app = Directory.EnumerateDirectories(extracted, "*.app").FirstOrDefault()
            ?? throw new UpdateInstallException("更新包里没有应用。");
        if (!File.Exists(Path.Combine(app, "Contents", "MacOS", ExecutableName)))
        {
            throw new UpdateInstallException("更新包里的应用缺少可执行文件。");
        }

        var verify = await UpdateHelper.RunAsync("/usr/bin/codesign", ["--verify", "--deep", "--strict", app], TimeSpan.FromMinutes(2), cancellationToken);
        if (!verify.Succeeded)
        {
            throw new UpdateInstallException($"新版本的代码签名无效：{LastLine(verify.StandardError)}");
        }
        return app;
    }

    public void LaunchInstall(string prepared, InstallRequest request)
    {
        if (_bundle is null)
        {
            throw new UpdateInstallException("TKTranslate 不是从应用包运行的。");
        }
        var script = Path.Combine(request.WorkDirectory, "install.sh");
        UpdateHelper.WriteShellScript(script, BuildScript(prepared, request));
        UpdateHelper.StartDetached("/bin/sh", [script], request.WorkDirectory);
    }

    /// <summary>
    /// The helper: wait for the app, copy the new bundle beside the old one (same volume), swap the two with renames,
    /// put the old one back when the second rename fails, relaunch.
    /// </summary>
    public string BuildScript(string newApp, InstallRequest request)
    {
        var bundle = _bundle ?? Location;
        var relaunch = request.Relaunch ? "open -n \"$app\"" : ":";
        return $$"""
            #!/bin/sh
            # Installs TKTranslate after it has quit. Written by the app; safe to delete.
            trap '' HUP
            exec >>{{UpdateHelper.ShQuote(request.LogFile)}} 2>&1
            echo "[$(date)] waiting for TKTranslate (pid {{request.ProcessId}}) to exit"
            {{UpdateHelper.ShWaitForProcess(request.ProcessId)}}
            app={{UpdateHelper.ShQuote(bundle)}}
            new={{UpdateHelper.ShQuote(newApp)}}
            parent=$(dirname "$app")
            name=$(basename "$app")
            staging="$parent/.$name.new"
            old="$parent/.$name.old"
            echo "[$(date)] replacing $app"
            rm -rf "$staging" "$old"
            if ! /usr/bin/ditto "$new" "$staging"; then
              rm -rf "$staging"
              echo "result=failed: the new app could not be copied next to the old one"
              exit 1
            fi
            if ! mv "$app" "$old"; then
              rm -rf "$staging"
              echo "result=failed: the old app could not be moved aside"
              exit 1
            fi
            if ! mv "$staging" "$app"; then
              mv "$old" "$app"
              rm -rf "$staging"
              echo "result=failed: the new app could not be moved into place"
              exit 1
            fi
            rm -rf "$old"
            echo "result=ok"
            {{relaunch}}

            """;
    }

    /// <summary>The bundle around <c>X.app/Contents/MacOS</c>; null when the executable is not in one.</summary>
    public static string? BundleOf(string executableDirectory)
    {
        var macos = new DirectoryInfo(Path.TrimEndingDirectorySeparator(executableDirectory));
        if (macos.Name != "MacOS" || macos.Parent is not { Name: "Contents" } contents || contents.Parent is not { } bundle)
        {
            return null;
        }
        return bundle.Name.EndsWith(".app", StringComparison.OrdinalIgnoreCase) ? bundle.FullName : null;
    }

    private static string LastLine(string text) => text.Trim().Split('\n').LastOrDefault()?.Trim() ?? string.Empty;
}
