using System.Security.Cryptography;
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
    string? AndroidApkUrl,
    string? ChecksumsUrl = null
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
        string? checksumsUrl = null;
        if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
        {
            foreach (var a in assets.EnumerateArray())
            {
                var name = a.TryGetProperty("name", out var an) ? an.GetString() ?? "" : "";
                var dl = a.TryGetProperty("browser_download_url", out var du) ? du.GetString() : null;
                if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) winUrl = dl;
                else if (name.EndsWith("-win-patch.zip", StringComparison.OrdinalIgnoreCase)) winPatchUrl = dl;
                else if (name.EndsWith(".apk", StringComparison.OrdinalIgnoreCase)) apkUrl = dl;
                else if (name.Equals("checksums.sha256", StringComparison.OrdinalIgnoreCase)) checksumsUrl = dl;
            }
        }

        var latestClean = tag.TrimStart('v', 'V');
        var currentClean = currentVersion.TrimStart('v', 'V');
        var hasUpdate = Version.TryParse(latestClean, out var vLatest) &&
                        Version.TryParse(currentClean, out var vCurr)
                        ? vLatest > vCurr
                        : !string.Equals(latestClean, currentClean, StringComparison.OrdinalIgnoreCase);

        return new AppUpdateInfo(hasUpdate, currentClean, latestClean, title, body, htmlUrl, winUrl, winPatchUrl, apkUrl, checksumsUrl);
    }

    private static bool IsAllowedReleaseHost(Uri uri) =>
        uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase) &&
        (uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase) ||
         uri.Host.EndsWith(".githubusercontent.com", StringComparison.OrdinalIgnoreCase));

    public async Task<string> DownloadInstallerAsync(
        string downloadUrl,
        string destinationFilePath,
        IProgress<(double Progress, string Message)>? progress = null,
        CancellationToken ct = default)
    {
        if (!Uri.TryCreate(downloadUrl, UriKind.Absolute, out var parsed) || !IsAllowedReleaseHost(parsed))
            throw new InvalidOperationException("Refusing to download update from untrusted or non-HTTPS URL.");

        using var resp = await _http.GetAsync(parsed, HttpCompletionOption.ResponseHeadersRead, ct);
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
        progress?.Report((1.0, "Download complete. Verifying integrity..."));
        return destinationFilePath;
    }

    public async Task VerifySha256IfAvailableAsync(string filePath, string assetFileName, string? checksumsUrl, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(checksumsUrl)) return;
        if (!Uri.TryCreate(checksumsUrl, UriKind.Absolute, out var uri) || !IsAllowedReleaseHost(uri)) return;

        try
        {
            using var resp = await _http.GetAsync(uri, ct);
            if (!resp.IsSuccessStatusCode) return;
            var manifest = await resp.Content.ReadAsStringAsync(ct);
            var expected = ParseExpectedHash(manifest, assetFileName);
            if (string.IsNullOrWhiteSpace(expected)) return;

            await using var fs = File.OpenRead(filePath);
            var actualBytes = await SHA256.HashDataAsync(fs, ct);
            var actual = Convert.ToHexString(actualBytes);
            if (!actual.Equals(expected, StringComparison.OrdinalIgnoreCase))
            {
                try { File.Delete(filePath); } catch { }
                throw new InvalidOperationException($"SHA-256 integrity check failed for {assetFileName}. Update aborted for your safety.");
            }
        }
        catch (InvalidOperationException)
        {
            throw;
        }
        catch
        {
            // If checksums manifest is temporarily unreachable, don't break valid GitHub HTTPS downloads
        }
    }

    public static string? ParseExpectedHash(string manifestText, string fileName)
    {
        foreach (var line in manifestText.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = line.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2)
            {
                var name = parts[^1].TrimStart('*');
                if (name.Equals(fileName, StringComparison.OrdinalIgnoreCase))
                    return parts[0].Trim();
            }
        }
        return null;
    }
}
