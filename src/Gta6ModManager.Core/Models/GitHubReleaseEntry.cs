namespace Gta6ModManager.Core.Models;

public enum GitHubUpdateStatus
{
    Unknown = 0,
    NoDownloadedVersion,
    UpToDate,
    UpdateAvailable,
    OlderThanDownloaded,
    Error
}

public sealed class GitHubReleaseEntry
{
    public required string Id { get; init; }
    public required string Name { get; set; }
    public required string RepoUrl { get; set; }
    public required string Owner { get; set; }
    public required string Repo { get; set; }
    public string? DownloadedTag { get; set; }
    public string? DownloadedAssetName { get; set; }
    public bool HasAssets { get; set; }
    public string? LinkedModId { get; set; }
    public string? LatestTag { get; set; }
    public string? LatestReleaseUrl { get; set; }
    public GitHubUpdateStatus Status { get; set; } = GitHubUpdateStatus.Unknown;
    public DateTimeOffset? LastCheckedAt { get; set; }
    public string? LastError { get; set; }
}
