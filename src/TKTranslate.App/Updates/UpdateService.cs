using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using TKTranslate.Platform;
using TKTranslate.Settings;

namespace TKTranslate.Updates;

public enum UpdateState
{
    Idle,
    Checking,
    UpToDate,
    Available,
    Downloading,
    Installing,
    Failed,
}

/// <summary>
/// Checks GitHub Releases for a newer version (10 s after start, then every 6 hours), downloads this platform's package
/// and hands it to the platform's installer.
/// </summary>
public sealed partial class UpdateService : ObservableObject
{
    private static readonly TimeSpan FirstCheck = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan Interval = TimeSpan.FromHours(6);

    private readonly GitHubReleaseFeed _feed;
    private readonly UpdateDownloader _downloader;
    private readonly IUpdateInstaller? _installer;
    private readonly SemVersion? _current;
    private DispatcherTimer? _timer;
    private CancellationTokenSource? _download;

    public UpdateService(GitHubReleaseFeed feed, UpdateDownloader downloader, IUpdateInstaller? installer, SemVersion? current = null)
    {
        _feed = feed;
        _downloader = downloader;
        _installer = installer;
        _current = current ?? AppVersion.Current;
    }

    /// <summary>Raised when the installer needs the app to quit (the helper waits for it, then installs and relaunches).</summary>
    public event EventHandler? QuitRequested;

    public string CurrentVersionText => _current?.ToString() ?? $"{AppVersion.Text}（开发版）";

    /// <summary>A development build (no release version) never checks.</summary>
    public bool CanCheck => _current is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsUpdateAvailable), nameof(IsBusy), nameof(IsDownloading), nameof(StatusText))]
    private UpdateState _state;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsUpdateAvailable), nameof(LatestVersionText), nameof(ReleaseNotes), nameof(ReleaseUrl), nameof(CanInstallInPlace), nameof(StatusText))]
    private AvailableUpdate? _available;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    private double _progress;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    private string? _error;

    [ObservableProperty]
    private DateTime? _lastChecked;

    public bool IsUpdateAvailable => Available is not null && State is UpdateState.Available or UpdateState.Downloading or UpdateState.Installing or UpdateState.Failed;

    public bool IsDownloading => State == UpdateState.Downloading;

    public bool IsBusy => State is UpdateState.Checking or UpdateState.Downloading or UpdateState.Installing;

    public string? LatestVersionText => Available is { } a ? "v" + a.Version : null;

    public string ReleaseNotes => Available?.Release.Body is { Length: > 0 } body ? body : "（没有更新说明）";

    public string ReleaseUrl => Available?.Release.HtmlUrl is { Length: > 0 } url ? url : GitHubReleaseFeed.ReleasesPage;

    /// <summary>True when this copy can install the update itself (an installed copy, and a package for this platform).</summary>
    public bool CanInstallInPlace =>
        Available?.Package is not null && _installer is not null && _installer.Detect() == InstallKind.Installed;

    public string StatusText => State switch
    {
        UpdateState.Checking => "正在检查更新…",
        UpdateState.UpToDate => "已是最新版本",
        UpdateState.Available => $"发现新版本 {LatestVersionText}",
        UpdateState.Downloading => $"正在下载 {LatestVersionText}… {Progress:P0}",
        UpdateState.Installing => "正在安装，应用即将重启…",
        UpdateState.Failed => Error ?? "更新失败",
        _ => CanCheck ? string.Empty : "开发版不检查更新",
    };

    /// <summary>Starts the periodic checks.</summary>
    public void Start()
    {
        if (!CanCheck || _timer is not null)
        {
            return;
        }
        _timer = new DispatcherTimer { Interval = FirstCheck };
        _timer.Tick += async (_, _) =>
        {
            _timer!.Interval = Interval;
            await CheckAsync(manual: false);
        };
        _timer.Start();
    }

    /// <summary>Looks for a newer release. A check started by the timer stays quiet when it fails.</summary>
    public async Task<bool> CheckAsync(bool manual)
    {
        if (_current is not { } current || IsBusy)
        {
            return false;
        }
        State = UpdateState.Checking;
        Error = null;
        try
        {
            var update = await _feed.CheckAsync(current, _installer?.PackageSuffix, AppSettings.Current.IncludePreviews, CancellationToken.None);
            LastChecked = DateTime.Now;
            Available = update;
            State = update is null ? UpdateState.UpToDate : UpdateState.Available;
            return update is not null;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            Error = e is TaskCanceledException ? "检查更新超时。" : e.Message;
            State = manual ? UpdateState.Failed : (Available is null ? UpdateState.Idle : UpdateState.Available);
            return false;
        }
    }

    /// <summary>Downloads, prepares and launches the installation of the available update.</summary>
    public async Task InstallAsync()
    {
        if (Available is not { Package: { } package } update || _installer is null || IsBusy)
        {
            return;
        }
        using var cts = new CancellationTokenSource();
        _download = cts;
        State = UpdateState.Downloading;
        Progress = 0;
        Error = null;
        try
        {
            var work = Path.Combine(AppPlatform.DataDirectory, "updates", update.Version.ToString());
            var progress = new Progress<double>(p => Progress = p);
            var file = await _downloader.DownloadAsync(package, work, progress, cts.Token);
            State = UpdateState.Installing;
            var prepared = await _installer.PrepareAsync(file, work, cts.Token);
            var log = Path.Combine(AppPlatform.DataDirectory, "updates", "update.log");
            _installer.LaunchInstall(prepared, new InstallRequest(work, log, Environment.ProcessId, Relaunch: true));
            if (_installer.QuitsApp)
            {
                QuitRequested?.Invoke(this, EventArgs.Empty);
            }
            else
            {
                State = UpdateState.Available;
            }
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            State = UpdateState.Available;
        }
        catch (Exception e) when (e is UpdateInstallException or HttpRequestException or IOException or UnauthorizedAccessException)
        {
            Error = e.Message;
            State = UpdateState.Failed;
        }
        finally
        {
            _download = null;
        }
    }

    public void CancelDownload() => _download?.Cancel();
}
