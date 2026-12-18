using Gta6ModManager.Core.Infrastructure;
using Gta6ModManager.Core.Models;
using Gta6ModManager.Core.Services;

namespace Gta6ModManager.App.Services;

public sealed record ViseRunResult(string Tag, ScriptResult Script);

public enum ViseAction
{
    Install,
    Uninstall
}

// Runs VISE's own Install-VISE script (.cmd on Windows, .sh on Linux) in a terminal.
// Both scripts accept "--install <runner_dir>" / "--uninstall <runner_dir>" and skip their prompts when given those.
public sealed class ViseInstaller
{
    private const string Owner = "letilav0";
    private const string Repo = "VISE";

    private readonly GitHubReleaseService _gitHub;

    public static bool IsViseRepository(string owner, string repo) =>
        string.Equals(owner, Owner, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(repo.EndsWith(".git", StringComparison.OrdinalIgnoreCase) ? repo[..^4] : repo, Repo, StringComparison.OrdinalIgnoreCase);

    public ViseInstaller(GitHubReleaseService? gitHub = null)
    {
        _gitHub = gitHub ?? new GitHubReleaseService();
    }

    private static string BundleCacheRoot => AppCache.Directory("vise-bundles");

    public async Task<ViseRunResult> RunAsync(
        ViseAction action,
        RunnerPlatform platform,
        string runnerDirectory,
        Action<string>? progress = null)
    {
        if (string.IsNullOrWhiteSpace(runnerDirectory))
            throw new InvalidOperationException("This profile has no runner directory. Set one first.");
        if (!Directory.Exists(runnerDirectory))
            throw new DirectoryNotFoundException($"Runner directory does not exist: {runnerDirectory}");

        var wantsLinuxBundle = platform == RunnerPlatform.LinuxNative;
        var (tag, bundleDir) = action == ViseAction.Uninstall
            ? FindCachedBundle(wantsLinuxBundle) ?? await DownloadBundleAsync(wantsLinuxBundle, progress)
            : await DownloadBundleAsync(wantsLinuxBundle, progress);

        var script = SelectScript(Directory.EnumerateFiles(bundleDir, "*", SearchOption.AllDirectories).ToList());
        if (string.IsNullOrWhiteSpace(script))
            throw new FileNotFoundException("The VISE bundle did not contain an Install-VISE script.");

        var flag = action == ViseAction.Install ? "--install" : "--uninstall";
        var verb = action == ViseAction.Install ? "Installing" : "Uninstalling";
        progress?.Invoke($"{verb} VISE {tag}…");

        // Runs with no window; the output goes to a log that is shown if the script fails.
        var result = await ScriptRunner.RunHiddenAsync(
            script,
            new[] { flag, runnerDirectory },
            action == ViseAction.Install ? "vise-install" : "vise-uninstall");
        return new ViseRunResult(tag, result);
    }

    // Latest release, downloaded once per tag and platform and kept for later uninstalls.
    private async Task<(string Tag, string Dir)> DownloadBundleAsync(bool wantsLinuxBundle, Action<string>? progress)
    {
        progress?.Invoke("Fetching the latest VISE release…");
        var release = await _gitHub.GetLatestStableReleaseAsync(Owner, Repo);
        var bundleDir = Path.Combine(BundleCacheRoot, $"{SafeName(release.Tag)}-{(wantsLinuxBundle ? "linux" : "windows")}");

        if (Directory.Exists(bundleDir) && Directory.EnumerateFiles(bundleDir, "Install-VISE.*", SearchOption.AllDirectories).Any())
        {
            AppCache.Touch(bundleDir);
            return (release.Tag, bundleDir);
        }

        var asset = SelectAsset(release.Assets, wantsLinuxBundle);
        progress?.Invoke($"Downloading {asset.Name}…");

        var tempRoot = Path.Combine(AppCache.TempRoot, "vise", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        var downloaded = await _gitHub.DownloadAssetAsync(asset, tempRoot);

        progress?.Invoke("Extracting VISE…");
        if (Directory.Exists(bundleDir))
            Directory.Delete(bundleDir, recursive: true);
        _gitHub.ExtractAllFiles(downloaded, bundleDir);

        try { Directory.Delete(tempRoot, recursive: true); } catch { /* temp cleanup only */ }
        return (release.Tag, bundleDir);
    }

    private static (string Tag, string Dir)? FindCachedBundle(bool wantsLinuxBundle)
    {
        if (!Directory.Exists(BundleCacheRoot))
            return null;

        var suffix = wantsLinuxBundle ? "-linux" : "-windows";
        var newest = new DirectoryInfo(BundleCacheRoot).EnumerateDirectories()
            .Where(d => d.Name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(d => d.LastWriteTimeUtc)
            .FirstOrDefault();

        if (newest is null)
            return null;

        AppCache.Touch(newest.FullName);
        return (newest.Name[..^suffix.Length], newest.FullName);
    }

    private static string SafeName(string value) =>
        string.Concat(value.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));

    private static GitHubReleaseAsset SelectAsset(IReadOnlyList<GitHubReleaseAsset> assets, bool wantsLinuxBundle)
    {
        if (assets.Count == 0)
            throw new InvalidOperationException("The VISE release has no downloadable assets.");

        static int Rank(GitHubReleaseAsset asset, bool wantsLinux)
        {
            var name = asset.Name.ToLowerInvariant();
            if (name.Contains("developer-sdk") || name.StartsWith("sha256sums"))
                return 1000;

            var platformScore = wantsLinux
                ? name.Contains("linux") ? 0 : 60
                : name.Contains("windows") ? 0 : 60;

            var bundleScore = name.Contains("runner-bundle") ? 0 : 20;

            var extensionScore = wantsLinux
                ? name.EndsWith(".tar.gz") || name.EndsWith(".tgz") ? 0 : 30
                : name.EndsWith(".zip") ? 0 : 30;

            return platformScore + bundleScore + extensionScore;
        }

        var ranked = assets.OrderBy(a => Rank(a, wantsLinuxBundle)).ThenBy(a => a.Name, StringComparer.OrdinalIgnoreCase);
        var best = ranked.First();
        if (Rank(best, wantsLinuxBundle) >= 100)
            throw new InvalidOperationException($"No {(wantsLinuxBundle ? "Linux" : "Windows")} VISE runner bundle was found in the latest release.");

        return best;
    }

    private static string SelectScript(IReadOnlyList<string> files)
    {
        var wantedExtension = OperatingSystem.IsWindows() ? ".cmd" : ".sh";
        var scripts = files
            .Where(f =>
            {
                var ext = Path.GetExtension(f);
                return ext.Equals(".cmd", StringComparison.OrdinalIgnoreCase) ||
                       ext.Equals(".sh", StringComparison.OrdinalIgnoreCase);
            })
            .ToList();

        return scripts.FirstOrDefault(f =>
                   Path.GetExtension(f).Equals(wantedExtension, StringComparison.OrdinalIgnoreCase) &&
                   Path.GetFileName(f).Contains("install-vise", StringComparison.OrdinalIgnoreCase))
               ?? scripts.FirstOrDefault(f => Path.GetExtension(f).Equals(wantedExtension, StringComparison.OrdinalIgnoreCase))
               ?? scripts.FirstOrDefault()!;
    }
}
