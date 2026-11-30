using System.Security.Cryptography;

namespace TKTranslate.Updates;

/// <summary>Downloads a release asset and checks its size and (when GitHub gives one) its SHA-256.</summary>
public sealed class UpdateDownloader(HttpClient? http = null)
{
    private readonly HttpClient _http = http ?? new HttpClient { Timeout = Timeout.InfiniteTimeSpan };

    /// <summary>Downloads <paramref name="asset"/> into <paramref name="directory"/>; returns the file's path.</summary>
    public async Task<string> DownloadAsync(GitHubAsset asset, string directory, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(directory);
        var name = Path.GetFileName(asset.Name);
        if (string.IsNullOrEmpty(name) || name != asset.Name)
        {
            throw new UpdateInstallException($"无效的文件名：{asset.Name}");
        }
        var target = Path.Combine(directory, name);
        var partial = target + ".partial";

        using var request = new HttpRequestMessage(HttpMethod.Get, asset.DownloadUrl);
        request.Headers.UserAgent.ParseAdd($"TKTranslate/{AppVersion.Text}");
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new UpdateInstallException($"下载失败（HTTP {(int)response.StatusCode}）。");
        }
        var total = response.Content.Headers.ContentLength ?? asset.Size;

        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        long received = 0;
        await using (var input = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false))
        await using (var output = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true))
        {
            var buffer = new byte[1 << 16];
            int read;
            while ((read = await input.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
            {
                await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                sha.AppendData(buffer, 0, read);
                received += read;
                if (total > 0)
                {
                    progress?.Report(Math.Min(1, (double)received / total));
                }
            }
        }

        try
        {
            Verify(asset, received, Convert.ToHexStringLower(sha.GetHashAndReset()));
        }
        catch
        {
            File.Delete(partial);
            throw;
        }
        File.Move(partial, target, overwrite: true);
        progress?.Report(1);
        return target;
    }

    /// <summary>Throws when the download does not match the asset's size or digest.</summary>
    public static void Verify(GitHubAsset asset, long size, string sha256Hex)
    {
        if (asset.Size > 0 && size != asset.Size)
        {
            throw new UpdateInstallException($"下载的文件大小不对（{size} 字节，应为 {asset.Size}）。");
        }
        const string prefix = "sha256:";
        if (asset.Digest is { } digest && digest.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(digest[prefix.Length..], sha256Hex, StringComparison.OrdinalIgnoreCase))
        {
            throw new UpdateInstallException("下载的文件校验失败（SHA-256 不一致）。");
        }
    }
}
