using System.Formats.Tar;
using System.IO.Compression;
using System.Net.Http.Headers;
using System.Text.Json;
using Gta6ModManager.Core.Infrastructure;
using Gta6ModManager.Core.Models;

namespace Gta6ModManager.Core.Services;

// Sha256 is the host's own digest of the uploaded file (GitHub's "digest": "sha256:..."), when it provides one.
// Size is 0 when the host doesn't say (GitLab release links).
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
    // Accepts repository and release links from GitHub, GitLab, Codeberg and git.gtahub.st, with or without
    // https://, and the "owner/repo" shorthand for GitHub. GitLab projects may sit in subgroups
    // (gitlab.com/group/sub/project): everything before the project name is the owner.
    public static bool TryParseRepository(string input, out string host, out string owner, out string repo, out string? releaseTag)
    {
        host = RepoHosts.GitHub;
        owner = string.Empty;
        repo = string.Empty;
        releaseTag = null;

        var value = input?.Trim();
        if (string.IsNullOrWhiteSpace(value))
            return false;

        // "codeberg.org/owner/repo" without a scheme.
        var firstSegment = value.Split('/', 2)[0];
        if (!value.Contains("://", StringComparison.Ordinal) && RepoHosts.IsSupported(firstSegment) && firstSegment.Contains('.'))
            value = "https://" + value;

        if (Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
            (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp))
        {
            if (!RepoHosts.IsSupported(uri.Host))
                return false;

            host = RepoHosts.Normalize(uri.Host);
            var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries)
                .Select(Uri.UnescapeDataString)
                .ToArray();

            if (RepoHosts.KindOf(host) == RepoHostKind.GitLab)
            {
                // gitlab.com/group/sub/project/-/releases/v1.0
                var dash = Array.IndexOf(segments, "-");
                var path = dash >= 0 ? segments[..dash] : segments;
                if (path.Length < 2)
                    return false;

                owner = string.Join('/', path[..^1]);
                repo = StripGit(path[^1]);
                // .../-/releases/<tag> or .../-/tags/<tag>
                if (dash >= 0 && segments.Length > dash + 2 &&
                    segments[dash + 1].ToLowerInvariant() is "releases" or "tags")
                {
                    releaseTag = segments[dash + 2];
                }
            }
            else
            {
                if (segments.Length < 2)
                    return false;

                owner = segments[0];
                repo = StripGit(segments[1]);

                // github.com/owner/repo/releases/tag/v1.2.3, .../releases/tags/v1.2.3 and a download link
                // .../releases/download/v1.2.3/file.zip (Forgejo uses the same forms).
                if (segments.Length >= 5 &&
                    segments[2].Equals("releases", StringComparison.OrdinalIgnoreCase) &&
                    segments[3].ToLowerInvariant() is "tag" or "tags" or "download")
                {
                    releaseTag = segments[4];
                }
            }

            return IsSafeName(owner, allowSlash: true) && IsSafeName(repo, allowSlash: false);
        }

        // Also accept owner/repo shorthand (GitHub).
        var parts = value.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 2 && !value.Contains(' ') && IsSafeName(parts[0], false) && IsSafeName(parts[1], false))
        {
            owner = parts[0];
            repo = StripGit(parts[1]);
            return true;
        }

        return false;
    }

    private static string StripGit(string name) =>
        name.EndsWith(".git", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;

    // Owner and repo end up in API URLs and folder labels: letters, digits and . _ - only (and / between GitLab groups).
    private static bool IsSafeName(string value, bool allowSlash) =>
        !string.IsNullOrWhiteSpace(value) &&
        value.Split('/').All(part => part.Length > 0 && part is not "." and not ".." &&
                                     part.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-')) &&
        (allowSlash || !value.Contains('/'));

    public static string NormalizeRepositoryUrl(string? host, string owner, string repo) => RepoHosts.WebUrl(host, owner, repo);
}

// Releases from GitHub, GitLab and Forgejo hosts (Codeberg, git.gtahub.st), in one shape.
// The class keeps its old name; "GitHub" in the app's model means "the linked repository".
public sealed class GitHubReleaseService
{
    private readonly HttpClient _httpClient;

    public GitHubReleaseService(HttpClient? httpClient = null)
    {
        _httpClient = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("GTA6-Mod-Manager/0.1");
        _httpClient.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
    }

    // API answers younger than this are reused without asking again, so repeated checks
    // (Check All, the hourly check, reopening dialogs) don't eat into GitHub's 60-calls-an-hour limit.
    public static readonly TimeSpan ApiCacheAge = TimeSpan.FromMinutes(10);

    private static string Esc(string value) => Uri.EscapeDataString(value);

    private static string ListUrl(string host, string owner, string repo) => RepoHosts.KindOf(host) switch
    {
        RepoHostKind.GitLab => $"https://{host}/api/v4/projects/{Esc($"{owner}/{repo}")}/releases?per_page=50",
        RepoHostKind.Forgejo => $"https://{host}/api/v1/repos/{Esc(owner)}/{Esc(repo)}/releases?limit=50",
        _ => $"https://api.github.com/repos/{Esc(owner)}/{Esc(repo)}/releases?per_page=50"
    };

    private static string ApiCachePath(string url) => Path.Combine(AppCache.Directory("github"), AppCache.Key(url) + ".json");

    // True when checking this repo right now would be answered from the cache (no API call).
    public static bool HasFreshLatestRelease(string? host, string owner, string repo) =>
        AppCache.ReadText(ApiCachePath(ListUrl(RepoHosts.Normalize(host), owner, repo)), ApiCacheAge) is not null;

    private async Task<string> GetApiJsonAsync(string host, string url, CancellationToken cancellationToken, bool bypassCache = false)
    {
        var cachePath = ApiCachePath(url);
        if (!bypassCache && AppCache.ReadText(cachePath, ApiCacheAge) is { } fresh)
        {
            Log.Debug($"API {Log.Url(url)}: answered from cache");
            return fresh;
        }

        HttpResponseMessage response;
        try
        {
            // Only GitHub has the tight anonymous limit the app warns about.
            if (RepoHosts.IsGitHub(host))
                GitHubRateTracker.Shared.RecordCall();
            response = await _httpClient.GetAsync(url, cancellationToken);
        }
        catch (HttpRequestException ex) when (AppCache.ReadText(cachePath) is not null)
        {
            // Offline: an older answer beats none.
            Log.Warn($"API {Log.Url(url)} unreachable ({ex.Message}); using the cached answer.");
            return AppCache.ReadText(cachePath)!;
        }

        using (response)
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            Log.Info($"API {Log.Url(url)}: {(int)response.StatusCode}");
            if (!response.IsSuccessStatusCode)
            {
                var message = TryReadApiMessage(body);
                throw new InvalidOperationException(
                    $"{RepoHosts.DisplayName(host)} returned {(int)response.StatusCode}: {message ?? response.ReasonPhrase}");
            }

            AppCache.WriteText(cachePath, body);
            return body;
        }
    }

    // The newest release that isn't a draft or pre-release (what GitHub's /releases/latest returns).
    // Taken from the release list rather than a separate "latest" call, so adding a repo, downloading,
    // checking for updates and the Versions list all share one cached answer per repository.
    public async Task<GitHubReleaseInfo> GetLatestStableReleaseAsync(
        string owner, string repo, CancellationToken cancellationToken = default, bool bypassCache = false, string? host = null)
    {
        var h = RepoHosts.Normalize(host);
        var body = await GetApiJsonAsync(h, ListUrl(h, owner, repo), cancellationToken, bypassCache);
        using var json = JsonDocument.Parse(body);
        var releases = ParseList(json.RootElement, h, owner, repo);
        if (releases.Count == 0)
            throw new InvalidOperationException($"{RepoHosts.Label(h, owner, repo)} has no releases.");

        return releases.FirstOrDefault(r => !r.IsPrerelease)
               ?? throw new InvalidOperationException(
                   $"{RepoHosts.Label(h, owner, repo)} has only pre-releases, no stable release.");
    }

    // The release with this tag. Looked up in the shared (cached) release list first; an older release
    // beyond that list is asked for by tag.
    public async Task<GitHubReleaseInfo> GetReleaseByTagAsync(
        string owner, string repo, string tag, CancellationToken cancellationToken = default, string? host = null)
    {
        var h = RepoHosts.Normalize(host);
        var label = RepoHosts.Label(h, owner, repo);
        var releases = await ListReleasesAsync(owner, repo, cancellationToken, h);
        var match = releases.FirstOrDefault(r => string.Equals(r.Tag, tag, StringComparison.Ordinal))
                    ?? releases.FirstOrDefault(r => string.Equals(r.Tag, tag, StringComparison.OrdinalIgnoreCase));
        if (match is not null)
            return match;

        var url = RepoHosts.KindOf(h) switch
        {
            RepoHostKind.GitLab => $"https://{h}/api/v4/projects/{Esc($"{owner}/{repo}")}/releases/{Esc(tag)}",
            RepoHostKind.Forgejo => $"https://{h}/api/v1/repos/{Esc(owner)}/{Esc(repo)}/releases/tags/{Esc(tag)}",
            _ => $"https://api.github.com/repos/{Esc(owner)}/{Esc(repo)}/releases/tags/{Esc(tag)}"
        };

        string body;
        try
        {
            body = await GetApiJsonAsync(h, url, cancellationToken);
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains(" 404", StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"{label} has no release tagged '{tag}'.", ex);
        }

        using var json = JsonDocument.Parse(body);
        return ParseRelease(json.RootElement, h, owner, repo)
               ?? throw new InvalidOperationException($"{label} has no release tagged '{tag}'.");
    }

    // Newest first, drafts excluded; pre-releases are included (and flagged) so users can pick them on purpose.
    // One API call, however many releases come back.
    public async Task<IReadOnlyList<GitHubReleaseInfo>> ListReleasesAsync(
        string owner, string repo, CancellationToken cancellationToken = default, string? host = null)
    {
        var h = RepoHosts.Normalize(host);
        var body = await GetApiJsonAsync(h, ListUrl(h, owner, repo), cancellationToken);
        using var json = JsonDocument.Parse(body);
        return ParseList(json.RootElement, h, owner, repo);
    }

    private static List<GitHubReleaseInfo> ParseList(JsonElement root, string host, string owner, string repo)
    {
        var releases = new List<GitHubReleaseInfo>();
        if (root.ValueKind != JsonValueKind.Array)
            return releases;

        foreach (var element in root.EnumerateArray())
        {
            if (element.TryGetProperty("draft", out var draft) && draft.ValueKind == JsonValueKind.True)
                continue;
            if (ParseRelease(element, host, owner, repo) is { } release)
                releases.Add(release);
        }

        return releases;
    }

    private static string? Str(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static GitHubReleaseInfo? ParseRelease(JsonElement root, string host, string owner, string repo)
    {
        var tag = Str(root, "tag_name");
        if (string.IsNullOrWhiteSpace(tag))
            return null;

        var isGitLab = RepoHosts.KindOf(host) == RepoHostKind.GitLab;
        var name = Str(root, "name");

        var htmlUrl = isGitLab
            ? (root.TryGetProperty("_links", out var links) ? Str(links, "self") : null)
            : Str(root, "html_url");
        if (string.IsNullOrWhiteSpace(htmlUrl) || !IsHttpsUrl(htmlUrl))
            htmlUrl = RepoHosts.ReleasesUrl(host, owner, repo);

        DateTimeOffset? publishedAt = DateTimeOffset.TryParse(Str(root, isGitLab ? "released_at" : "published_at"), out var parsed)
            ? parsed
            : null;

        var assets = isGitLab ? ParseGitLabAssets(root) : ParseAssets(root);

        // GitLab has no pre-release flag; an "upcoming" release (dated in the future) is the closest thing.
        var prerelease = isGitLab
            ? root.TryGetProperty("upcoming_release", out var upcoming) && upcoming.ValueKind == JsonValueKind.True
            : root.TryGetProperty("prerelease", out var preProp) && preProp.ValueKind == JsonValueKind.True;

        return new GitHubReleaseInfo(tag.Trim(), string.IsNullOrWhiteSpace(name) ? null : name.Trim(), htmlUrl!, publishedAt, assets, prerelease);
    }

    // GitHub and Forgejo: "assets": [{ name, size, browser_download_url, digest? }]
    private static List<GitHubReleaseAsset> ParseAssets(JsonElement root)
    {
        var assets = new List<GitHubReleaseAsset>();
        if (!root.TryGetProperty("assets", out var assetsProp) || assetsProp.ValueKind != JsonValueKind.Array)
            return assets;

        foreach (var asset in assetsProp.EnumerateArray())
        {
            var assetName = Str(asset, "name");
            var downloadUrl = Str(asset, "browser_download_url");
            if (string.IsNullOrWhiteSpace(assetName) || string.IsNullOrWhiteSpace(downloadUrl))
                continue;

            var size = asset.TryGetProperty("size", out var sizeNode) && sizeNode.TryGetInt64(out var parsedSize) ? parsedSize : 0;
            var digest = Str(asset, "digest");
            var sha256 = digest is not null && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) && digest.Length == 7 + 64
                ? digest[7..].ToLowerInvariant()
                : null;
            assets.Add(new GitHubReleaseAsset(assetName, downloadUrl, size, sha256));
        }

        return assets;
    }

    // GitLab: "assets": { "links": [{ name, url, direct_asset_url }] } (source-code archives are left out).
    private static List<GitHubReleaseAsset> ParseGitLabAssets(JsonElement root)
    {
        var assets = new List<GitHubReleaseAsset>();
        if (!root.TryGetProperty("assets", out var assetsProp) || assetsProp.ValueKind != JsonValueKind.Object ||
            !assetsProp.TryGetProperty("links", out var linksProp) || linksProp.ValueKind != JsonValueKind.Array)
        {
            return assets;
        }

        foreach (var link in linksProp.EnumerateArray())
        {
            var assetName = Str(link, "name");
            var downloadUrl = Str(link, "direct_asset_url") ?? Str(link, "url");
            if (!string.IsNullOrWhiteSpace(assetName) && !string.IsNullOrWhiteSpace(downloadUrl))
                assets.Add(new GitHubReleaseAsset(assetName, downloadUrl, 0));
        }

        return assets;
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

        // The caller picks the folder: a temp folder it removes after the install, or the stored downloads
        // (Settings > Storage). A file already there is reused when it still matches the release's size and checksum.
        var targetPath = Path.Combine(directory, fileName);
        if (File.Exists(targetPath) && (asset.Size > 0 || asset.Sha256 is not null) && MatchesAsset(targetPath, asset))
        {
            Log.Info($"Using the stored download of {asset.Name}.");
            AppCache.Touch(directory); // used now: the automatic cache clear counts from here
            return targetPath;
        }

        Log.Info($"Downloading {asset.Name} from {Log.Url(asset.BrowserDownloadUrl)}");
        var partial = targetPath + ".part";
        using (var response = await _httpClient.GetAsync(asset.BrowserDownloadUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken))
        {
            response.EnsureSuccessStatusCode();
            await using var source = await response.Content.ReadAsStreamAsync(cancellationToken);
            await using var destination = File.Create(partial);
            await source.CopyToAsync(destination, cancellationToken);
        }

        if (!MatchesAsset(partial, asset))
        {
            Log.Warn($"Download {asset.Name}: size or SHA-256 doesn't match the release ({new FileInfo(partial).Length} bytes); discarded.");
            File.Delete(partial);
            throw new InvalidDataException(
                $"The download of {asset.Name} doesn't match the release (size or SHA-256 checksum differs). It was discarded; try again later.");
        }

        File.Move(partial, targetPath, overwrite: true);
        Log.Info($"Downloaded {asset.Name} ({new FileInfo(targetPath).Length} bytes{(asset.Sha256 is null ? ", no checksum from the host" : ", SHA-256 verified")}).");
        return targetPath;
    }

    // Extracts every file, keeping the archive's folders. Used for mod downloads, local archives and VISE bundles.
    public IReadOnlyList<string> ExtractAllFiles(string archivePath, string directory)
    {
        Directory.CreateDirectory(directory);
        var extension = GetArchiveExtension(archivePath);

        if (extension == ".zip")
        {
            ExtractZip(archivePath, directory);
        }
        else if (extension is ".tar.gz" or ".gz")
        {
            using var source = File.OpenRead(archivePath);
            using var gzip = new GZipStream(source, CompressionMode.Decompress);
            if (extension == ".tar.gz")
                TarFile.ExtractToDirectory(gzip, directory, overwriteFiles: true);
            else
            {
                var name = StripArchiveExtension(Path.GetFileName(archivePath));
                var target = PathGuard.CombineRelative(directory, name);
                using var output = File.Create(target);
                var buffer = new byte[81920];
                long total = 0;
                int count;
                while ((count = gzip.Read(buffer)) > 0)
                {
                    total += count;
                    if (total > MaxExtractedFileBytes)
                        throw new InvalidDataException("Gzip output exceeds the extraction size limit.");
                    output.Write(buffer, 0, count);
                }
            }
        }
        else if (extension == ".tar")
        {
            TarFile.ExtractToDirectory(archivePath, directory, overwriteFiles: true);
        }
        else if (extension is ".7z" or ".rar")
        {
            ExtractWithSharpCompress(archivePath, directory);
        }
        else
        {
            throw new NotSupportedException($"Unsupported archive: {Path.GetFileName(archivePath)}");
        }

        var files = Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories).ToList();
        Log.Info($"Extracted {Path.GetFileName(archivePath)}: {files.Count} file(s) into {directory}");
        return files;
    }

    // Zips made on Windows often store "folder\file.dll". ZipFile.ExtractToDirectory keeps the backslash on
    // Linux and macOS, so that became one file named "folder\file.dll" (which also couldn't be renamed).
    // Each entry's path goes through PathGuard instead: '\' and '/' both make folders, and unsafe paths are refused.
    private static void ExtractZip(string archivePath, string directory)
    {
        using var archive = ZipFile.OpenRead(archivePath);
        if (archive.Entries.Sum(e => e.Length) > MaxExtractedFileBytes)
            throw new InvalidDataException($"{Path.GetFileName(archivePath)} would unpack to more than {MaxExtractedFileBytes / 1024 / 1024 / 1024} GB; refusing to extract it.");

        foreach (var entry in archive.Entries)
        {
            var isDirectory = entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\');
            var relative = PathGuard.NormalizeRelative(entry.FullName);
            if (relative is null)
            {
                if (isDirectory && entry.FullName.Trim('/', '\\').Length == 0)
                    continue;
                throw new InvalidDataException($"{Path.GetFileName(archivePath)} contains an unsafe path ('{entry.FullName}'); refusing to extract it.");
            }

            var target = PathGuard.CombineRelative(directory, relative);
            if (isDirectory)
            {
                Directory.CreateDirectory(target);
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            entry.ExtractToFile(target, overwrite: true);
        }
    }

    // .7z and .rar (RAR4 and RAR5). Every entry's path is checked like the rest of the app's file names,
    // so nothing lands outside the folder; links are skipped and the total size is capped.
    private static void ExtractWithSharpCompress(string archivePath, string directory)
    {
        using var archive = SharpCompress.Archives.ArchiveFactory.OpenArchive(archivePath, new SharpCompress.Readers.ReaderOptions());
        if (archive.Entries.Any(e => e.IsEncrypted))
            throw new InvalidDataException($"{Path.GetFileName(archivePath)} is password-protected. Extract it yourself, then add the files.");

        long total = 0;
        void Write(SharpCompress.Common.IEntry entry, Action<Stream> copyTo)
        {
            if (entry.IsDirectory || !string.IsNullOrEmpty(entry.LinkTarget))
                return;

            var relative = PathGuard.NormalizeRelative(entry.Key);
            if (relative is null)
                throw new InvalidDataException($"{Path.GetFileName(archivePath)} contains an unsafe path ('{entry.Key}'); refusing to extract it.");

            total += Math.Max(entry.Size, 0);
            if (total > MaxExtractedFileBytes)
                throw new InvalidDataException($"{Path.GetFileName(archivePath)} would unpack to more than {MaxExtractedFileBytes / 1024 / 1024 / 1024} GB; refusing to extract it.");

            var target = PathGuard.CombineRelative(directory, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            using var output = File.Create(target);
            copyTo(output);
        }

        if (archive.IsSolid || archive.Type == SharpCompress.Common.ArchiveType.SevenZip)
        {
            // Sequential: solid archives (and 7z) decompress as one stream, so entry-by-entry access would be slow.
            using var reader = archive.ExtractAllEntries();
            while (reader.MoveToNextEntry())
                Write(reader.Entry, reader.WriteEntryTo);
        }
        else
        {
            foreach (var entry in archive.Entries)
            {
                Write(entry, output =>
                {
                    using var input = entry.OpenEntryStream();
                    input.CopyTo(output);
                });
            }
        }
    }

    // Archives the app can unpack.
    public static readonly string[] ArchiveExtensions = { ".zip", ".7z", ".rar", ".tar.gz", ".tgz", ".tar", ".gz" };

    public static bool IsArchive(string path) =>
        ArchiveExtensions.Any(ext => path.EndsWith(ext, StringComparison.OrdinalIgnoreCase));

    public static string StripArchiveExtension(string name) =>
        ArchiveExtensions.FirstOrDefault(ext => name.EndsWith(ext, StringComparison.OrdinalIgnoreCase)) is { } ext
            ? name[..^ext.Length]
            : name;

    private static string GetArchiveExtension(string path)
    {
        var name = Path.GetFileName(path);
        if (name.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".tgz", StringComparison.OrdinalIgnoreCase))
            return ".tar.gz";
        return Path.GetExtension(name).ToLowerInvariant();
    }

    // GitHub, Forgejo and GitLab all put the reason in "message" (GitLab sometimes as an object).
    private static string? TryReadApiMessage(string body)
    {
        try
        {
            using var json = JsonDocument.Parse(body);
            if (!json.RootElement.TryGetProperty("message", out var message))
                return null;
            return message.ValueKind == JsonValueKind.String ? message.GetString() : message.ToString();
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
