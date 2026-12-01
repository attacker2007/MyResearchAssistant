using System.Text.Json;

namespace MRA.Core.Updates;

public sealed record AppUpdateInfo(
    bool UpdateAvailable,
    string CurrentVersion,
    string LatestVersion,
    string ReleaseTitle,
    string ReleaseNotes,
    string ReleasePageUrl,
    string? WindowsSetupUrl,
    string? WindowsPatchZipUrl,
    string? AndroidApkUrl
);

/// <summary>
/// Checks GitHub Releases for newer MRA versions and downloads installers with live progress.
/// </summary>
public sealed class AppUpdateService
{
    private readonly HttpClient _http;
    public const string LatestReleaseApiUrl = "https://api.github.com/repos/attacker2007/MyResearchAssistant/releases/latest";

    public AppUpdateService(HttpClient http) => _http = http;

    public async Task<AppUpdateInfo> CheckForUpdateAsync(string currentVersion, CancellationToken ct = default)
    {
        using var resp = await _http.GetAsync(LatestReleaseApiUrl, ct);
        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException($"GitHub update check failed (HTTP {(int)resp.StatusCode}).");

        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
        var root = doc.RootElement;

        var tag = root.TryGetProperty("tag_name", out var t) ? t.GetString() ?? "" : "";
        var title = root.TryGetProperty("name", out var n) ? n.GetString() ?? tag : tag;
        var body = root.TryGetProperty("body", out var b) ? b.GetString() ?? "" : "";
        var htmlUrl = root.TryGetProperty("html_url", out var u) ? u.GetString() ?? "" : "";

        string? winUrl = null;
        string? winPatchUrl = null;
        string? apkUrl = null;
        if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
        {
            foreach (var a in assets.EnumerateArray())
            {
                var name = a.TryGetProperty("name", out var an) ? an.GetString() ?? "" : "";
                var dl = a.TryGetProperty("browser_download_url", out var du) ? du.GetString() : null;
                if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) winUrl = dl;
                else if (name.EndsWith("-win-patch.zip", StringComparison.OrdinalIgnoreCase)) winPatchUrl = dl;
                else if (name.EndsWith(".apk", StringComparison.OrdinalIgnoreCase)) apkUrl = dl;
            }
        }

        var latestClean = tag.TrimStart('v', 'V');
        var currentClean = currentVersion.TrimStart('v', 'V');
        var hasUpdate = Version.TryParse(latestClean, out var vLatest) &&
                        Version.TryParse(currentClean, out var vCurr)
                        ? vLatest > vCurr
                        : !string.Equals(latestClean, currentClean, StringComparison.OrdinalIgnoreCase);

        return new AppUpdateInfo(hasUpdate, currentClean, latestClean, title, body, htmlUrl, winUrl, winPatchUrl, apkUrl);
    }

    public async Task<string> DownloadInstallerAsync(
        string downloadUrl,
        string destinationFilePath,
        IProgress<(double Progress, string Message)>? progress = null,
        CancellationToken ct = default)
    {
        using var resp = await _http.GetAsync(downloadUrl, HttpCompletionOption.ResponseHeadersRead, ct);
        resp.EnsureSuccessStatusCode();

        var totalBytes = resp.Content.Headers.ContentLength ?? -1L;
        await using var src = await resp.Content.ReadAsStreamAsync(ct);
        var dir = Path.GetDirectoryName(destinationFilePath);
        if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
        await using var dst = File.Create(destinationFilePath);

        var buffer = new byte[256 * 1024]; // 256 KB buffer for faster throughput
        long readTotal = 0;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var lastReportMs = 0L;
        int read;
        while ((read = await src.ReadAsync(buffer, ct)) > 0)
        {
            await dst.WriteAsync(buffer.AsMemory(0, read), ct);
            readTotal += read;
            if (totalBytes > 0 && sw.ElapsedMilliseconds - lastReportMs >= 150)
            {
                lastReportMs = sw.ElapsedMilliseconds;
                var pct = (double)readTotal / totalBytes;
                var mbDone = readTotal / (1024.0 * 1024.0);
                var mbTotal = totalBytes / (1024.0 * 1024.0);
                var mbPerSec = sw.Elapsed.TotalSeconds > 0.2 ? mbDone / sw.Elapsed.TotalSeconds : 0;
                progress?.Report((pct, $"{mbDone:F1} / {mbTotal:F1} MB ({pct * 100:F0}%) · {mbPerSec:F1} MB/s"));
            }
        }
        progress?.Report((1.0, "Download complete. Launching updater..."));
        return destinationFilePath;
    }
}
