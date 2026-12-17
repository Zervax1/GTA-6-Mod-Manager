using Gta6ModManager.Core.Services;

namespace Gta6ModManager.App.ViewModels;

public sealed class AssetItemViewModel
{
    public AssetItemViewModel(GitHubReleaseAsset asset, bool isRecommended)
    {
        Asset = asset;
        Name = asset.Name;
        Extension = Path.GetExtension(asset.Name).TrimStart('.').ToUpperInvariant();
        if (string.IsNullOrWhiteSpace(Extension))
            Extension = "FILE";

        SizeText = asset.Size <= 0
            ? "size unknown"
            : asset.Size < 1024 * 1024
                ? $"{asset.Size / 1024.0:F1} KB"
                : $"{asset.Size / (1024.0 * 1024.0):F1} MB";

        IsRecommended = isRecommended;
    }

    public GitHubReleaseAsset Asset { get; }
    public string Name { get; }
    public string Extension { get; }
    public string SizeText { get; }
    public bool IsRecommended { get; }
}
