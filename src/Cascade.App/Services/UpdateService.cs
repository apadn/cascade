using System.Text.Json;

namespace Cascade.App.Services;

public sealed class UpdateInfo
{
    public required Version Version { get; init; }
    public string? Url { get; init; }
    public string? Notes { get; init; }
    public string? Sha256 { get; init; }
    public long Size { get; init; }
}

public static class UpdateService
{
    public static Version CurrentVersion =>
        typeof(UpdateService).Assembly.GetName().Version ?? new Version(1, 0, 0);

    public static bool IsNewer(Version candidate) => candidate > CurrentVersion;

    /// <summary>
    /// Reads a small JSON manifest: { "version": "1.2.0", "url": "...", "notes": "...", "sha256": "..." }.
    /// The URL is user configurable so the app can be updated from any static host.
    /// </summary>
    public static async Task<UpdateInfo?> CheckAsync(string feedUrl, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(feedUrl)) return null;

        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd($"Cascade/{CurrentVersion}");
            var json = await http.GetStringAsync(feedUrl, cancellationToken);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            var versionText = root.TryGetProperty("version", out var v) ? v.GetString() : null;
            if (!Version.TryParse(versionText, out var version)) return null;

            return new UpdateInfo
            {
                Version = version,
                Url = root.TryGetProperty("url", out var u) ? u.GetString() : null,
                Notes = root.TryGetProperty("notes", out var n) ? n.GetString() : null,
                Sha256 = root.TryGetProperty("sha256", out var s) ? s.GetString() : null,
                Size = root.TryGetProperty("size", out var sz) && sz.TryGetInt64(out var size) ? size : 0,
            };
        }
        catch (Exception ex)
        {
            Log.Write("update-check", ex);
            return null;
        }
    }

    /// <summary>Downloads the installer to the temp folder and verifies its SHA-256 when provided.</summary>
    public static async Task<string?> DownloadAsync(UpdateInfo info, IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(info.Url)) return null;

        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
            using var response = await http.GetAsync(info.Url, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            response.EnsureSuccessStatusCode();

            var fileName = Path.GetFileName(new Uri(info.Url).AbsolutePath);
            if (string.IsNullOrWhiteSpace(fileName)) fileName = "CascadeSetup.exe";
            var target = Path.Combine(Path.GetTempPath(), "CascadeUpdate", fileName);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);

            var total = response.Content.Headers.ContentLength ?? info.Size;
            await using (var source = await response.Content.ReadAsStreamAsync(cancellationToken))
            await using (var destination = File.Create(target))
            {
                var buffer = new byte[81920];
                long copied = 0;
                int read;
                while ((read = await source.ReadAsync(buffer, cancellationToken)) > 0)
                {
                    await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                    copied += read;
                    if (total > 0) progress?.Report((double)copied / total);
                }
            }

            if (!string.IsNullOrWhiteSpace(info.Sha256))
            {
                await using var stream = File.OpenRead(target);
                var hash = await System.Security.Cryptography.SHA256.HashDataAsync(stream, cancellationToken);
                var actual = Convert.ToHexString(hash).ToLowerInvariant();
                if (!string.Equals(actual, info.Sha256!.Trim().ToLowerInvariant(), StringComparison.Ordinal))
                {
                    File.Delete(target);
                    throw new InvalidOperationException("更新包校验失败（SHA-256 不匹配）。");
                }
            }
            return target;
        }
        catch (Exception ex)
        {
            Log.Write("update-download", ex);
            return null;
        }
    }
}
