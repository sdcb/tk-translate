using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TKTranslate.Updates;

public sealed class GitHubRelease
{
    [JsonPropertyName("tag_name")]
    public string TagName { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string? Name { get; set; }

    [JsonPropertyName("body")]
    public string? Body { get; set; }

    [JsonPropertyName("html_url")]
    public string HtmlUrl { get; set; } = string.Empty;

    [JsonPropertyName("draft")]
    public bool Draft { get; set; }

    [JsonPropertyName("prerelease")]
    public bool Prerelease { get; set; }

    [JsonPropertyName("assets")]
    public List<GitHubAsset> Assets { get; set; } = [];
}

public sealed class GitHubAsset
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("size")]
    public long Size { get; set; }

    [JsonPropertyName("browser_download_url")]
    public string DownloadUrl { get; set; } = string.Empty;

    /// <summary>GitHub's digest of the file, <c>sha256:&lt;hex&gt;</c> (newer releases only).</summary>
    [JsonPropertyName("digest")]
    public string? Digest { get; set; }
}

[JsonSerializable(typeof(GitHubRelease))]
[JsonSerializable(typeof(List<GitHubRelease>))]
internal sealed partial class GitHubJsonContext : JsonSerializerContext
{
}

/// <summary>A release newer than this build, with the package for this platform (null when there is none).</summary>
public sealed record AvailableUpdate(SemVersion Version, GitHubRelease Release, GitHubAsset? Package);

/// <summary>Reads the releases of the repository through the GitHub REST API (no token: 60 requests an hour per address).</summary>
public sealed class GitHubReleaseFeed
{
    public const string Repository = "sdcb/tk-translate";
    public const string ReleasesPage = "https://github.com/" + Repository + "/releases";

    private readonly HttpClient _http;
    private readonly string _apiBase;

    public GitHubReleaseFeed(HttpClient? http = null, string apiBase = "https://api.github.com")
    {
        _http = http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        _apiBase = apiBase.TrimEnd('/');
    }

    /// <summary>The newest release (a preview only when <paramref name="includePreviews"/>), or null when there is none.</summary>
    public async Task<GitHubRelease?> GetLatestAsync(bool includePreviews, CancellationToken cancellationToken)
    {
        if (!includePreviews)
        {
            using var response = await SendAsync($"/repos/{Repository}/releases/latest", cancellationToken).ConfigureAwait(false);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                return null;
            }
            await EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            return await JsonSerializer.DeserializeAsync(stream, GitHubJsonContext.Default.GitHubRelease, cancellationToken).ConfigureAwait(false);
        }

        using (var response = await SendAsync($"/repos/{Repository}/releases?per_page=15", cancellationToken).ConfigureAwait(false))
        {
            await EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            var releases = await JsonSerializer.DeserializeAsync(stream, GitHubJsonContext.Default.ListGitHubRelease, cancellationToken).ConfigureAwait(false) ?? [];
            return releases
                .Where(r => !r.Draft && SemVersion.TryParse(r.TagName, out _))
                .OrderByDescending(r => { SemVersion.TryParse(r.TagName, out var v); return v; })
                .FirstOrDefault();
        }
    }

    /// <summary>The update for <paramref name="current"/> on <paramref name="target"/>, or null when it is up to date.</summary>
    public async Task<AvailableUpdate?> CheckAsync(SemVersion current, string? packageSuffix, bool includePreviews, CancellationToken cancellationToken)
    {
        var release = await GetLatestAsync(includePreviews || current.IsPreview, cancellationToken).ConfigureAwait(false);
        if (release is null || !SemVersion.TryParse(release.TagName, out var latest) || latest <= current)
        {
            return null;
        }
        return new AvailableUpdate(latest, release, SelectPackage(release, packageSuffix));
    }

    /// <summary>The asset whose name ends with <paramref name="packageSuffix"/> (e.g. <c>-win-x64-setup.exe</c>).</summary>
    public static GitHubAsset? SelectPackage(GitHubRelease release, string? packageSuffix) =>
        string.IsNullOrEmpty(packageSuffix)
            ? null
            : release.Assets.FirstOrDefault(a => a.Name.EndsWith(packageSuffix, StringComparison.OrdinalIgnoreCase));

    private Task<HttpResponseMessage> SendAsync(string path, CancellationToken cancellationToken)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, _apiBase + path);
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue("TKTranslate", AppVersion.Text));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
        return _http.SendAsync(request, cancellationToken);
    }

    private static async Task EnsureSuccessAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }
        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        var message = response.StatusCode == System.Net.HttpStatusCode.Forbidden && body.Contains("rate limit", StringComparison.OrdinalIgnoreCase)
            ? "GitHub API 调用次数已达上限，请稍后再试。"
            : $"检查更新失败（HTTP {(int)response.StatusCode}）。";
        throw new HttpRequestException(message, null, response.StatusCode);
    }
}
