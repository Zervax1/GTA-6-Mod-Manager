using System.Diagnostics;
using System.Runtime.InteropServices;
using Gta6ModManager.Core.Infrastructure;
using Gta6ModManager.Core.Services;

namespace Gta6ModManager.App.Services;

public sealed record AppUpdateInfo(string Version, string Tag, string ReleaseUrl, GitHubReleaseAsset Asset);

// Updates GTA 6 Mod Manager itself from the latest stable release of its GitHub repository.
// A release carries the same Setup files build.sh/build.ps1 produce; updating downloads the one for
// this system and runs it silently (--setup --silent --launch): it waits for this app to quit,
// replaces the installed copy, and starts the new version. Profiles, mods and settings are untouched.
public sealed class AppUpdater
{
    public const string Owner = "Zervax1";
    public const string Repo = "GTA-6-Mod-Manager";
    public static string RepoUrl => $"https://github.com/{Owner}/{Repo}";
    public static string ReleasesUrl => $"{RepoUrl}/releases";

    private readonly GitHubReleaseService _gitHub;

    public AppUpdater(GitHubReleaseService gitHub)
    {
        _gitHub = gitHub;
    }

    // Null when this is the newest version. Throws when the repository can't be reached
    // (offline, rate-limited, or private: GitHub answers 404 to anonymous requests for private repos).
    public async Task<AppUpdateInfo?> CheckAsync(bool bypassCache)
    {
        GitHubReleaseInfo release;
        try
        {
            release = await _gitHub.GetLatestStableReleaseAsync(Owner, Repo, bypassCache: bypassCache);
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("404"))
        {
            throw new InvalidOperationException(
                $"No releases found at {Owner}/{Repo}. The repository may be private or have no releases yet.", ex);
        }

        if (!GitHubReleaseComparer.TryParseVersion(release.Tag, out var latest))
            throw new InvalidOperationException($"The latest release tag '{release.Tag}' isn't a version number.");

        if (Normalize(latest) <= Normalize(CurrentVersion))
        {
            Log.Info($"App update check: {release.Tag} is the latest; running {AppInstaller.Version}.");
            return null;
        }

        var asset = FindSetupAsset(release.Assets)
                    ?? throw new InvalidOperationException(
                        $"Version {release.Tag} has no installer for this system ({RuntimeInformation.RuntimeIdentifier}). Download it from the releases page.");

        // The setup runs without asking, so it must come from this repository's own release files over
        // HTTPS, and GitHub must vouch for its SHA-256 checksum (checked again after the download).
        if (!asset.BrowserDownloadUrl.StartsWith($"{RepoUrl}/releases/download/", StringComparison.Ordinal))
            throw new InvalidOperationException($"Version {release.Tag}'s installer isn't hosted in {Owner}/{Repo}'s releases; not updating automatically.");
        if (asset.Sha256 is null)
            throw new InvalidOperationException($"GitHub gives no checksum for {asset.Name}, so it can't be verified. Download version {release.Tag} from the releases page.");

        return new AppUpdateInfo(Normalize(latest).ToString(3), release.Tag, release.HtmlUrl, asset);
    }

    public static Version CurrentVersion =>
        System.Version.TryParse(AppInstaller.Version, out var v) ? v : new Version(0, 0, 0);

    // The Setup file built for this runtime, e.g. GTA6ModManager-Setup-linux-x64 or ...-win-x64.exe.
    // (linux-x64 never matches linux-musl-x64, so musl systems get their own build.)
    private static GitHubReleaseAsset? FindSetupAsset(IReadOnlyList<GitHubReleaseAsset> assets)
    {
        var rid = RuntimeInformation.RuntimeIdentifier;
        // Exact names as build.sh / build.ps1 produce them; nothing else in a release is ever run.
        static string NameFor(string r) => $"GTA6-Mod-Manager-Setup-{r}" + (r.StartsWith("win", StringComparison.Ordinal) ? ".exe" : string.Empty);
        GitHubReleaseAsset? Find(string r) =>
            assets.FirstOrDefault(a => string.Equals(a.Name, NameFor(r), StringComparison.OrdinalIgnoreCase));

        return Find(rid) ?? Find(OperatingSystem.IsWindows() ? "win-x64" : "linux-x64");
    }

    // Downloads the new installer and starts it. The caller must quit the app right after, so the
    // installer can replace it.
    public async Task StartUpdateAsync(AppUpdateInfo update, Action<string> progress)
    {
        progress($"Downloading version {update.Version}…");
        // A fresh folder each time, inside the app's private temp area (see AppCache.TempRoot).
        var dir = Path.Combine(AppCache.TempRoot, "update", Guid.NewGuid().ToString("N"));
        var setup = await _gitHub.DownloadAssetAsync(update.Asset, dir); // verifies size and SHA-256

        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(setup, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        progress($"Installing version {update.Version}…");
        Log.Info($"App update: starting {setup} to install {update.Version}; this copy quits now.");
        var psi = new ProcessStartInfo(setup)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = dir
        };
        foreach (var arg in new[] { "--setup", "--silent", "--launch" })
            psi.ArgumentList.Add(arg);
        Process.Start(psi);
    }

    private static Version Normalize(Version v) => new(v.Major, Math.Max(v.Minor, 0), Math.Max(v.Build, 0));
}
