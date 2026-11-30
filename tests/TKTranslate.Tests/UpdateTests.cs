using System.Net;
using System.Security.Cryptography;
using System.Text;
using Avalonia.Headless.XUnit;
using TKTranslate.Updates;

namespace TKTranslate.Tests;

public class SemVersionTests
{
    [Theory]
    [InlineData("v1.2.3", 1, 2, 3, null)]
    [InlineData("1.2.3", 1, 2, 3, null)]
    [InlineData("0.1.0-preview.4", 0, 1, 0, 4)]
    [InlineData("1.0.0+abc123", 1, 0, 0, null)]
    public void Parses(string text, int major, int minor, int patch, int? preview)
    {
        Assert.True(SemVersion.TryParse(text, out var v));
        Assert.Equal(new SemVersion(major, minor, patch, preview), v);
    }

    [Theory]
    [InlineData("1.2")]
    [InlineData("1.2.3-beta.1")]
    [InlineData("x.y.z")]
    [InlineData("")]
    public void Rejects(string text) => Assert.False(SemVersion.TryParse(text, out _));

    [Theory]
    [InlineData("1.0.0", "0.9.9")]
    [InlineData("1.0.0", "1.0.0-preview.9")]
    [InlineData("1.0.0-preview.2", "1.0.0-preview.1")]
    [InlineData("1.10.0", "1.9.0")]
    public void Orders(string newer, string older)
    {
        SemVersion.TryParse(newer, out var a);
        SemVersion.TryParse(older, out var b);
        Assert.True(a > b);
        Assert.True(b < a);
    }
}

public class ReleaseFeedTests
{
    private const string Latest = """
        {"tag_name":"v1.2.0","name":"1.2.0","body":"## 新功能\n- 自动更新","html_url":"https://github.com/sdcb/tk-translate/releases/tag/v1.2.0",
         "draft":false,"prerelease":false,"assets":[
           {"name":"TKTranslate-1.2.0-win-x64-setup.exe","size":10,"browser_download_url":"https://x/setup-x64.exe","digest":"sha256:abc"},
           {"name":"TKTranslate-1.2.0-win-x64.zip","size":11,"browser_download_url":"https://x/x64.zip"},
           {"name":"TKTranslate-1.2.0-win-arm64-setup.exe","size":12,"browser_download_url":"https://x/setup-arm64.exe"},
           {"name":"TKTranslate-1.2.0-osx-arm64.zip","size":13,"browser_download_url":"https://x/osx.zip"},
           {"name":"TKTranslate-1.2.0-linux-x64.run","size":14,"browser_download_url":"https://x/linux.run"},
           {"name":"TKTranslate-1.2.0-android.apk","size":15,"browser_download_url":"https://x/a.apk"}]}
        """;

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(respond(request));
        }
    }

    private static HttpResponseMessage Json(string json) => new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    [Theory]
    [InlineData("-win-x64-setup.exe", "TKTranslate-1.2.0-win-x64-setup.exe")]
    [InlineData("-win-arm64-setup.exe", "TKTranslate-1.2.0-win-arm64-setup.exe")]
    [InlineData("-osx-arm64.zip", "TKTranslate-1.2.0-osx-arm64.zip")]
    [InlineData("-linux-x64.run", "TKTranslate-1.2.0-linux-x64.run")]
    [InlineData("-android.apk", "TKTranslate-1.2.0-android.apk")]
    [InlineData("-osx-x64.zip", null)]
    public async Task Finds_the_package_for_the_platform(string suffix, string? expected)
    {
        var handler = new Handler(_ => Json(Latest));
        var feed = new GitHubReleaseFeed(new HttpClient(handler));
        SemVersion.TryParse("1.1.0", out var current);

        var update = await feed.CheckAsync(current, suffix, includePreviews: false, CancellationToken.None);

        Assert.NotNull(update);
        Assert.Equal("1.2.0", update.Version.ToString());
        Assert.Equal(expected, update.Package?.Name);
        var request = Assert.Single(handler.Requests);
        Assert.Equal("https://api.github.com/repos/sdcb/tk-translate/releases/latest", request.RequestUri!.ToString());
        Assert.Contains("TKTranslate", request.Headers.UserAgent.ToString());
    }

    [Fact]
    public async Task Same_or_older_is_up_to_date()
    {
        var feed = new GitHubReleaseFeed(new HttpClient(new Handler(_ => Json(Latest))));
        SemVersion.TryParse("1.2.0", out var current);
        Assert.Null(await feed.CheckAsync(current, "-win-x64-setup.exe", false, CancellationToken.None));
    }

    [Fact]
    public async Task No_release_yet_is_up_to_date()
    {
        var feed = new GitHubReleaseFeed(new HttpClient(new Handler(_ => new HttpResponseMessage(HttpStatusCode.NotFound))));
        SemVersion.TryParse("1.0.0", out var current);
        Assert.Null(await feed.CheckAsync(current, "-win-x64-setup.exe", false, CancellationToken.None));
    }

    [Fact]
    public async Task Previews_use_the_release_list()
    {
        var list = """
            [{"tag_name":"v1.3.0-preview.2","html_url":"u","draft":false,"prerelease":true,"assets":[]},
             {"tag_name":"v1.4.0","html_url":"u","draft":true,"prerelease":false,"assets":[]},
             {"tag_name":"v1.2.0","html_url":"u","draft":false,"prerelease":false,"assets":[]}]
            """;
        var handler = new Handler(_ => Json(list));
        var feed = new GitHubReleaseFeed(new HttpClient(handler));
        SemVersion.TryParse("1.2.0", out var current);

        var update = await feed.CheckAsync(current, null, includePreviews: true, CancellationToken.None);

        Assert.Equal("1.3.0-preview.2", update!.Version.ToString()); // the draft is skipped
        Assert.Contains("/releases?per_page=", handler.Requests[0].RequestUri!.ToString());
    }

    [Fact]
    public async Task Rate_limit_is_explained()
    {
        var feed = new GitHubReleaseFeed(new HttpClient(new Handler(_ => new HttpResponseMessage(HttpStatusCode.Forbidden)
        {
            Content = new StringContent("{\"message\":\"API rate limit exceeded\"}"),
        })));
        SemVersion.TryParse("1.0.0", out var current);
        var e = await Assert.ThrowsAsync<HttpRequestException>(() => feed.CheckAsync(current, null, false, CancellationToken.None));
        Assert.Contains("上限", e.Message);
    }
}

public sealed class DownloaderTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "tktranslate-dl-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    private sealed class Bytes(byte[] data) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(data) });
    }

    [Fact]
    public async Task Checks_size_and_digest()
    {
        var data = Encoding.UTF8.GetBytes("installer bytes");
        var digest = "sha256:" + Convert.ToHexStringLower(SHA256.HashData(data));
        var downloader = new UpdateDownloader(new HttpClient(new Bytes(data)));
        var reported = new List<double>();

        var file = await downloader.DownloadAsync(
            new GitHubAsset { Name = "TKTranslate-1.2.0-win-x64-setup.exe", Size = data.Length, DownloadUrl = "https://x/a", Digest = digest },
            _dir, new SyncProgress(reported.Add), CancellationToken.None);

        Assert.Equal(data, File.ReadAllBytes(file));
        Assert.Equal(1, reported[^1]);
    }

    [Fact]
    public async Task A_wrong_digest_deletes_the_file()
    {
        var downloader = new UpdateDownloader(new HttpClient(new Bytes([1, 2, 3])));
        var asset = new GitHubAsset { Name = "x.exe", Size = 3, DownloadUrl = "https://x/a", Digest = "sha256:" + new string('0', 64) };

        await Assert.ThrowsAsync<UpdateInstallException>(() => downloader.DownloadAsync(asset, _dir, null, CancellationToken.None));
        Assert.Empty(Directory.GetFiles(_dir));
    }

    [Fact]
    public void A_wrong_size_fails() =>
        Assert.Throws<UpdateInstallException>(() => UpdateDownloader.Verify(new GitHubAsset { Size = 10 }, 9, "aa"));

    [Fact]
    public async Task Unsafe_names_are_rejected() =>
        await Assert.ThrowsAsync<UpdateInstallException>(() => new UpdateDownloader(new HttpClient(new Bytes([1])))
            .DownloadAsync(new GitHubAsset { Name = "../evil.exe", DownloadUrl = "https://x/a" }, _dir, null, CancellationToken.None));

    private sealed class SyncProgress(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }
}

public sealed class InstallerScriptTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "tktranslate-inst-" + Guid.NewGuid().ToString("N"));

    public InstallerScriptTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static InstallRequest Request => new("/tmp/work", "/tmp/update.log", 4242, Relaunch: true);

    [Fact]
    public void Windows_runs_setup_silently_into_the_same_folder()
    {
        var installer = new WindowsUpdateInstaller(_dir, programFiles: @"C:\Program Files", programFilesX86: @"C:\Program Files (x86)", target: "win-x64");
        Assert.Equal(InstallKind.Portable, installer.Detect());
        File.WriteAllText(Path.Combine(_dir, WindowsUpdateInstaller.UninstallerName), "");
        Assert.Equal(InstallKind.Installed, installer.Detect());
        Assert.Equal("-win-x64-setup.exe", installer.PackageSuffix);

        var script = installer.BuildScript(@"C:\work\TKTranslate-1.2.0-win-x64-setup.exe", Request);

        Assert.Contains("Wait-Process -Id 4242", script);
        Assert.Contains("'/VERYSILENT'", script);
        Assert.Contains("'/CURRENTUSER'", script);
        Assert.Contains("'/RELAUNCH=1'", script);
        Assert.Contains($"'/DIR=\"{Path.TrimEndingDirectorySeparator(Path.GetFullPath(_dir))}\"'", script);
    }

    [Fact]
    public void Windows_all_users_install_asks_for_all_users()
    {
        // Program Files paths only mean something to Windows' path rules.
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows paths");
        var installer = new WindowsUpdateInstaller(@"C:\Program Files\TKTranslate", @"C:\Program Files", @"C:\Program Files (x86)", "win-x64");
        Assert.True(installer.IsAllUsersInstall);
        Assert.Contains("'/ALLUSERS'", installer.BuildScript("s.exe", Request));
    }

    [Fact]
    public void Linux_runs_the_installer_over_the_install()
    {
        var installer = new LinuxUpdateInstaller(_dir, "linux-x64");
        Assert.Equal(InstallKind.Portable, installer.Detect());
        File.WriteAllText(Path.Combine(_dir, LinuxUpdateInstaller.MarkerName), "version=1.0.0\nlink=\nentry=\n");
        Assert.Equal(InstallKind.Installed, installer.Detect());
        Assert.False(installer.HasDesktopEntry);

        var script = installer.BuildScript("/tmp/work/TKTranslate-1.2.0-linux-x64.run", Request);

        Assert.Contains("kill -0 4242", script);
        Assert.Contains("'/tmp/work/TKTranslate-1.2.0-linux-x64.run' --prefix", script);
        Assert.Contains("--yes --no-desktop", script);
        Assert.Contains("nohup ./TKTranslate", script);
    }

    [Fact]
    public void Mac_swaps_the_bundle()
    {
        var macos = Path.Combine(_dir, "TKTranslate.app", "Contents", "MacOS");
        Directory.CreateDirectory(macos);
        var installer = new MacUpdateInstaller(macos, "osx-arm64");
        Assert.EndsWith("TKTranslate.app", installer.Location);
        Assert.Equal("-osx-arm64.zip", installer.PackageSuffix);

        var script = installer.BuildScript("/tmp/work/app/TKTranslate.app", Request);

        Assert.Contains("mv \"$app\" \"$old\"", script);
        Assert.Contains("open -n \"$app\"", script);
        Assert.Null(MacUpdateInstaller.BundleOf(_dir));
    }

    [Theory]
    [InlineData("it's", "'it'\\''s'")]
    public void Sh_quotes(string text, string expected) => Assert.Equal(expected, UpdateHelper.ShQuote(text));

    [Fact]
    public void Ps_quotes() => Assert.Equal("'it''s'", UpdateHelper.PsQuote("it's"));
}

public sealed class UpdateServiceTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "tktranslate-svc-" + Guid.NewGuid().ToString("N"));
    private readonly string _oldData = TKTranslate.Platform.AppPlatform.DataDirectory;

    public UpdateServiceTests() => TKTranslate.Platform.AppPlatform.DataDirectory = _dir;

    public void Dispose()
    {
        TKTranslate.Platform.AppPlatform.DataDirectory = _oldData;
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    private sealed class FakeInstaller(InstallKind kind) : IUpdateInstaller
    {
        public string? Prepared { get; private set; }
        public InstallRequest? Request { get; private set; }
        public string Target => "win-x64";
        public string PackageSuffix => "-win-x64-setup.exe";
        public string Location => "C:/app";
        public bool QuitsApp => true;
        public InstallKind Detect() => kind;
        public Task<string> PrepareAsync(string package, string workDirectory, CancellationToken cancellationToken) => Task.FromResult(Prepared = package);
        public void LaunchInstall(string prepared, InstallRequest request) => Request = request;
    }

    private sealed class Server : HttpMessageHandler
    {
        public static readonly byte[] Setup = Encoding.UTF8.GetBytes("setup");

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri!.Host == "api.github.com")
            {
                var json = $$"""
                    {"tag_name":"v2.0.0","body":"notes","html_url":"https://github.com/sdcb/tk-translate/releases/tag/v2.0.0","assets":[
                      {"name":"TKTranslate-2.0.0-win-x64-setup.exe","size":{{Setup.Length}},"browser_download_url":"https://dl.test/setup.exe"}]}
                    """;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) });
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Setup) });
        }
    }

    [AvaloniaFact]
    public async Task Check_download_install_and_quit()
    {
        var installer = new FakeInstaller(InstallKind.Installed);
        var http = new HttpClient(new Server());
        SemVersion.TryParse("1.0.0", out var current);
        var service = new UpdateService(new GitHubReleaseFeed(http), new UpdateDownloader(http), installer, current);
        var quit = false;
        service.QuitRequested += (_, _) => quit = true;

        Assert.True(await service.CheckAsync(manual: true));
        Assert.Equal(UpdateState.Available, service.State);
        Assert.True(service.IsUpdateAvailable);
        Assert.True(service.CanInstallInPlace);
        Assert.Equal("v2.0.0", service.LatestVersionText);

        await service.InstallAsync();

        Assert.True(quit);
        Assert.Equal(Server.Setup, File.ReadAllBytes(installer.Prepared!));
        Assert.Equal(Environment.ProcessId, installer.Request!.ProcessId);
        Assert.True(installer.Request.Relaunch);
    }

    [AvaloniaFact]
    public async Task A_portable_copy_only_points_to_the_release_page()
    {
        var http = new HttpClient(new Server());
        SemVersion.TryParse("1.0.0", out var current);
        var service = new UpdateService(new GitHubReleaseFeed(http), new UpdateDownloader(http), new FakeInstaller(InstallKind.Portable), current);

        await service.CheckAsync(manual: false);

        Assert.True(service.IsUpdateAvailable);
        Assert.False(service.CanInstallInPlace);
        Assert.EndsWith("/v2.0.0", service.ReleaseUrl);
    }

    [AvaloniaFact]
    public async Task A_development_build_never_checks()
    {
        var service = new UpdateService(new GitHubReleaseFeed(new HttpClient(new Server())), new UpdateDownloader(), null, current: null);
        Assert.False(service.CanCheck);
        Assert.False(await service.CheckAsync(manual: true));
    }
}
