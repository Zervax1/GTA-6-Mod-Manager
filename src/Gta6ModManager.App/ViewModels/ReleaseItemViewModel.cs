using Gta6ModManager.Core.Services;

namespace Gta6ModManager.App.ViewModels;

public sealed class ReleaseItemViewModel
{
    public ReleaseItemViewModel(GitHubReleaseInfo release, bool isInstalled, bool isLatestStable)
    {
        Release = release;
        IsInstalled = isInstalled;
        IsLatestStable = isLatestStable;
    }

    public GitHubReleaseInfo Release { get; }
    public string Tag => Release.Tag;
    public string Title => string.IsNullOrWhiteSpace(Release.Name) || Release.Name == Release.Tag ? "" : Release.Name!;
    public bool HasTitle => Title.Length > 0;
    public bool IsPrerelease => Release.IsPrerelease;
    public bool IsInstalled { get; }
    public bool IsLatestStable { get; }
    public bool HasNoAssets => Release.Assets.Count == 0;

    public string DetailText
    {
        get
        {
            var date = Release.PublishedAt?.ToLocalTime().ToString("d MMM yyyy") ?? "unknown date";
            var assets = Release.Assets.Count == 1 ? "1 asset" : $"{Release.Assets.Count} assets";
            return $"{date}  ·  {assets}";
        }
    }
}
