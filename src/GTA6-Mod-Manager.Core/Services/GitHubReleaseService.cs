using System.Formats.Tar;
using System.IO.Compression;
using System.Net.Http.Headers;
using System.Text.Json;
using Gta6ModManager.Core.Infrastructure;
using Gta6ModManager.Core.Models;

namespace Gta6ModManager.Core.Services;

// Sha256 is GitHub's own digest of the uploaded file ("digest": "sha256:..."), when the API provides it.
public sealed record GitHubReleaseAsset(string Name, string BrowserDownloadUrl, long Size, string? Sha256 = null);

public sealed record GitHubReleaseInfo(
    string Tag,
    string? Name,
    string HtmlUrl,
    DateTimeOffset? PublishedAt,
    IReadOnlyList<GitHubReleaseAsset> Assets,
    bool IsPrerelease = false);

public static class GitHubReleaseParser
{
    public static bool TryParseRepository(string input, out string owner, out string repo, out string? releaseTag)
    {
        owner = string.Empty;
        repo = string.Empty;
        releaseTag = null;

        var value = input?.Trim();
        if (string.IsNullOrWhiteSpace(value))
            return false;

        if (Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
            (uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase) ||
             uri.Host.Equals("www.github.com", StringComparison.OrdinalIgnoreCase)))
        {
            var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (segments.Length < 2)
                return false;

            owner = segments[0];
            repo = segments[1];

            // https://github.com/owner/repo/releases/tag/v1.2.3
            if (segments.Length >= 5 &&
                segments[2].Equals("releases", StringComparison.OrdinalIgnoreCase) &&
                segments[3].Equals("tag", StringComparison.OrdinalIgnoreCase))
            {
                releaseTag = Uri.UnescapeDataString(segments[4]);
            }

            return true;
        }

        // Also accept owner/repo shorthand.
        var parts = value.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 2 && !value.Contains(' '))
        {
            owner = parts[0];
            repo = parts[1];
            return true;
        }

        return false;
    }

    public static string NormalizeRepositoryUrl(string owner, string repo) => $"https://github.com/{owner}/{repo}";
}

public sealed class GitHubReleaseService
{
    private readonly HttpClient _httpClient;

    public GitHubReleaseService(HttpClient? httpClient = null)
    {
        _httpClient = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("GTA6-Mod-Manager/0.1");
        _httpClient.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
    }

    // API answers younger than this are reused without asking GitHub again, so repeated checks
    // (Check All, the hourly check, reopening dialogs) don't eat into the 60-calls-an-hour limit.
    public static readonly TimeSpan ApiCacheAge = TimeSpan.FromMinutes(10);

    private static string LatestUrl(string owner, string repo) =>
        $"https://api.github.com/repos/{Uri.EscapeDataString(owner)}/{Uri.EscapeDataString(repo)}/releases/latest";

    private static string ApiCachePath(string url) => Path.Combine(AppCache.Directory("github"), AppCache.Key(url) + ".json");

    // True when checking this repo right now would be answered from the cache (no API call).
    public static bool HasFreshLatestRelease(string owner, string repo) =>
        AppCache.ReadText(ApiCachePath(LatestUrl(owner, repo)), ApiCacheAge) is not null;

    private async Task<string> GetApiJsonAsync(string url, CancellationToken cancellationToken, bool bypassCache = false)
    {
        var cachePath = ApiCachePath(url);
        if (!bypassCache && AppCache.ReadText(cachePath, ApiCacheAge) is { } fresh)
            return fresh;

        HttpResponseMessage response;
        try
        {
            GitHubRateTracker.Shared.RecordCall();
            response = await _httpClient.GetAsync(url, cancellationToken);
        }
        catch (HttpRequestException) when (AppCache.ReadText(cachePath) is not null)
        {
            // Offline: an older answer beats none.
            return AppCache.ReadText(cachePath)!;
        }

        using (response)
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                var message = TryReadGitHubMessage(body);
                throw new InvalidOperationException($"GitHub API returned {(int)response.StatusCode}: {message ?? response.ReasonPhrase}");
            }

            AppCache.WriteText(cachePath, body);
            return body;
        }
    }

    // /releases/latest returns the latest non-prerelease, non-draft release by default.
    public async Task<GitHubReleaseInfo> GetLatestStableReleaseAsync(
        string owner, string repo, CancellationToken cancellationToken = default, bool bypassCache = false)
    {
        var body = await GetApiJsonAsync(LatestUrl(owner, repo), cancellationToken, bypassCache);
        using var json = JsonDocument.Parse(body);
        return ParseRelease(json.RootElement, owner, repo)
            ?? throw new InvalidOperationException("GitHub release response did not include a tag name.");
    }

    // Newest first, drafts excluded; pre-releases are included (and flagged) so users can pick them on purpose.
    // One API call, however many releases come back.
    public async Task<IReadOnlyList<GitHubReleaseInfo>> ListReleasesAsync(string owner, string repo, CancellationToken cancellationToken = default)
    {
        var body = await GetApiJsonAsync(
            $"https://api.github.com/repos/{Uri.EscapeDataString(owner)}/{Uri.EscapeDataString(repo)}/releases?per_page=50",
            cancellationToken);
        using var json = JsonDocument.Parse(body);
        if (json.RootElement.ValueKind != JsonValueKind.Array)
            return Array.Empty<GitHubReleaseInfo>();

        var releases = new List<GitHubReleaseInfo>();
        foreach (var element in json.RootElement.EnumerateArray())
        {
            if (element.TryGetProperty("draft", out var draft) && draft.ValueKind == JsonValueKind.True)
                continue;
            if (ParseRelease(element, owner, repo) is { } release)
                releases.Add(release);
        }

        return releases;
    }

    private static GitHubReleaseInfo? ParseRelease(JsonElement root, string owner, string repo)
    {
        var tag = root.TryGetProperty("tag_name", out var tagProp) ? tagProp.GetString() : null;
        if (string.IsNullOrWhiteSpace(tag))
            return null;

        var name = root.TryGetProperty("name", out var nameProp) ? nameProp.GetString() : null;
        var htmlUrl = root.TryGetProperty("html_url", out var urlProp) ? urlProp.GetString() : null;
        if (string.IsNullOrWhiteSpace(htmlUrl))
            htmlUrl = $"https://github.com/{owner}/{repo}/releases";

        DateTimeOffset? publishedAt = null;
        if (root.TryGetProperty("published_at", out var publishedProp) &&
            DateTimeOffset.TryParse(publishedProp.GetString(), out var parsed))
        {
            publishedAt = parsed;
        }

        var assets = new List<GitHubReleaseAsset>();
        if (root.TryGetProperty("assets", out var assetsProp) && assetsProp.ValueKind == JsonValueKind.Array)
        {
            foreach (var asset in assetsProp.EnumerateArray())
            {
                var assetName = asset.TryGetProperty("name", out var nameNode) ? nameNode.GetString() : null;
                var downloadUrl = asset.TryGetProperty("browser_download_url", out var urlNode) ? urlNode.GetString() : null;
                if (string.IsNullOrWhiteSpace(assetName) || string.IsNullOrWhiteSpace(downloadUrl))
                    continue;

                var size = asset.TryGetProperty("size", out var sizeNode) && sizeNode.TryGetInt64(out var parsedSize) ? parsedSize : 0;
                var digest = asset.TryGetProperty("digest", out var digestNode) && digestNode.ValueKind == JsonValueKind.String ? digestNode.GetString() : null;
                var sha256 = digest is not null && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) && digest.Length == 7 + 64
                    ? digest[7..].ToLowerInvariant()
                    : null;
                assets.Add(new GitHubReleaseAsset(assetName, downloadUrl, size, sha256));
            }
        }

        var prerelease = root.TryGetProperty("prerelease", out var preProp) && preProp.ValueKind == JsonValueKind.True;
        return new GitHubReleaseInfo(tag.Trim(), string.IsNullOrWhiteSpace(name) ? null : name.Trim(), htmlUrl!, publishedAt, assets, prerelease);
    }

    // Largest single file taken out of a mod archive; guards against zip bombs filling the disk.
    private const long MaxExtractedFileBytes = 8L * 1024 * 1024 * 1024;

    // Release files are only ever fetched over HTTPS.
    public static bool IsHttpsUrl(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps;

    private static string FileSha256(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream)).ToLowerInvariant();
    }

    // Size and (when GitHub gave one) SHA-256 must match what the release says, for fresh and cached copies alike.
    private static bool MatchesAsset(string path, GitHubReleaseAsset asset)
    {
        var info = new FileInfo(path);
        if (!info.Exists || (asset.Size > 0 && info.Length != asset.Size))
            return false;
        return asset.Sha256 is null || string.Equals(FileSha256(path), asset.Sha256, StringComparison.Ordinal);
    }

    public async Task<string> DownloadAssetAsync(GitHubReleaseAsset asset, string directory, CancellationToken cancellationToken = default)
    {
        if (!IsHttpsUrl(asset.BrowserDownloadUrl))
            throw new InvalidOperationException($"Refused to download {asset.Name}: its link isn't HTTPS.");

        Directory.CreateDirectory(directory);
        var safeName = Path.GetFileName(asset.Name);
        var fileName = string.IsNullOrWhiteSpace(safeName) ? Path.GetFileName(asset.BrowserDownloadUrl) : safeName;
        if (string.IsNullOrWhiteSpace(fileName) || fileName.Contains(".."))
            fileName = "release-asset.bin";

        // Release files never change for a given URL, so a cached copy is reused (reinstalls, switching versions back).
        var cachedPath = Path.Combine(AppCache.Directory("github-assets"), AppCache.Key(asset.BrowserDownloadUrl), fileName);
        if (!MatchesAsset(cachedPath, asset))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(cachedPath)!);
            var partial = cachedPath + ".part";
            using (var response = await _httpClient.GetAsync(asset.BrowserDownloadUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken))
            {
                response.EnsureSuccessStatusCode();
                await using var source = await response.Content.ReadAsStreamAsync(cancellationToken);
                await using var destination = File.Create(partial);
                await source.CopyToAsync(destination, cancellationToken);
            }

            if (!MatchesAsset(partial, asset))
            {
                File.Delete(partial);
                throw new InvalidDataException(
                    $"The download of {asset.Name} doesn't match the release (size or SHA-256 checksum differs). It was discarded; try again later.");
            }

            File.Move(partial, cachedPath, overwrite: true);
        }

        var targetPath = Path.Combine(directory, fileName);
        File.Copy(cachedPath, targetPath, overwrite: true);
        return targetPath;
    }

    public IReadOnlyList<string> ExtractSupportedFiles(string archivePath, string directory, ModFileKind fileKind = ModFileKind.Windows)
    {
        var extension = GetArchiveExtension(archivePath);
        if (extension != ".zip")
            throw new NotSupportedException("Only .zip mod archives can be extracted automatically. Download .7z/.rar releases manually.");

        Directory.CreateDirectory(directory);
        var extracted = new List<string>();
        using var archive = ZipFile.OpenRead(archivePath);

        foreach (var entry in archive.Entries)
        {
            // Only the file name is used, so no entry can land outside the folder ("..", absolute paths, backslashes).
            var fileName = Path.GetFileName(entry.FullName.Replace('\\', '/'));
            if (!PathGuard.IsPlainName(fileName) || !ModClassifier.IsSupportedInstallFile(fileName, fileKind))
                continue;
            if (entry.Length > MaxExtractedFileBytes)
                throw new InvalidDataException($"'{fileName}' in the archive is larger than {MaxExtractedFileBytes / 1024 / 1024 / 1024} GB; refusing to extract it.");

            var target = Path.Combine(directory, fileName);
            entry.ExtractToFile(target, overwrite: true);
            extracted.Add(target);
        }

        return extracted;
    }

    // Extracts every file (including installer scripts and libraries). Used for VISE bundles.
    public IReadOnlyList<string> ExtractAllFiles(string archivePath, string directory)
    {
        Directory.CreateDirectory(directory);
        var extension = GetArchiveExtension(archivePath);

        if (extension == ".zip")
        {
            // ExtractToDirectory already refuses entries that point outside the folder; this caps the total size.
            using (var archive = ZipFile.OpenRead(archivePath))
            {
                if (archive.Entries.Sum(e => e.Length) > MaxExtractedFileBytes)
                    throw new InvalidDataException($"{Path.GetFileName(archivePath)} would unpack to more than {MaxExtractedFileBytes / 1024 / 1024 / 1024} GB; refusing to extract it.");
            }

            ZipFile.ExtractToDirectory(archivePath, directory, overwriteFiles: true);
        }
        else if (extension is ".tar.gz" or ".tgz" or ".tar")
        {
            TarFile.ExtractToDirectory(archivePath, directory, overwriteFiles: true);
        }
        else
        {
            throw new NotSupportedException($"Unsupported installer archive: {Path.GetFileName(archivePath)}");
        }

        return Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories).ToList();
    }

    private static string GetArchiveExtension(string path)
    {
        var name = Path.GetFileName(path);
        if (name.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".tgz", StringComparison.OrdinalIgnoreCase))
            return ".tar.gz";
        return Path.GetExtension(name).ToLowerInvariant();
    }

    private static string? TryReadGitHubMessage(string body)
    {
        try
        {
            using var json = JsonDocument.Parse(body);
            return json.RootElement.TryGetProperty("message", out var message) ? message.GetString() : null;
        }
        catch
        {
            return null;
        }
    }
}

public static class GitHubReleaseComparer
{
    public static GitHubUpdateStatus Compare(string? downloadedTag, string? latestTag)
    {
        if (string.IsNullOrWhiteSpace(latestTag))
            return GitHubUpdateStatus.Unknown;

        if (string.IsNullOrWhiteSpace(downloadedTag))
            return GitHubUpdateStatus.NoDownloadedVersion;

        if (string.Equals(downloadedTag.Trim(), latestTag.Trim(), StringComparison.OrdinalIgnoreCase))
            return GitHubUpdateStatus.UpToDate;

        if (TryParseVersion(downloadedTag, out var downloaded) && TryParseVersion(latestTag, out var latest))
        {
            return latest > downloaded
                ? GitHubUpdateStatus.UpdateAvailable
                : GitHubUpdateStatus.OlderThanDownloaded;
        }

        // Non-semver tags: different means "possibly newer" rather than silently up-to-date.
        return GitHubUpdateStatus.UpdateAvailable;
    }

    public static string StatusText(GitHubUpdateStatus status) => status switch
    {
        GitHubUpdateStatus.UpToDate => "Up to date",
        GitHubUpdateStatus.UpdateAvailable => "Update available",
        GitHubUpdateStatus.OlderThanDownloaded => "Downloaded newer",
        GitHubUpdateStatus.NoDownloadedVersion => "Set current tag",
        GitHubUpdateStatus.Error => "Check failed",
        _ => "Not checked"
    };

    public static string StatusColor(GitHubUpdateStatus status) => status switch
    {
        GitHubUpdateStatus.UpToDate => "#47D18C",
        GitHubUpdateStatus.UpdateAvailable => "#FFBE7A",
        GitHubUpdateStatus.OlderThanDownloaded => "#8EA2FF",
        GitHubUpdateStatus.NoDownloadedVersion => "#9AA4BA",
        GitHubUpdateStatus.Error => "#FF7A90",
        _ => "#9AA4BA"
    };

    public static bool TryParseVersion(string tag, out Version version)
    {
        version = new Version(0, 0);
        var value = tag.Trim();
        if (value.StartsWith('v') || value.StartsWith('V'))
            value = value[1..];

        var cut = value.IndexOfAny(new[] { '-', '+' });
        if (cut >= 0)
            value = value[..cut];

        return Version.TryParse(value, out version!);
    }
}
