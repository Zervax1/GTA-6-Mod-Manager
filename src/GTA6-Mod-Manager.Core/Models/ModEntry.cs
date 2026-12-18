using System.Text.Json.Serialization;

namespace Gta6ModManager.Core.Models;

// Where in the runner a mod's files are installed. Plugins and Scripts are VISE folders.
[JsonConverter(typeof(JsonStringEnumConverter<ModLocation>))]
public enum ModLocation
{
    Mods,
    Plugins,
    Scripts
}

// One file belonging to a mod: the manager's stored copy, and the name it gets in the target folder.
public sealed class ModFile
{
    public bool Customized { get; set; }
    public required string StoredPath { get; set; }
    public required string InstalledName { get; set; }
    public ModLocation? Location { get; set; }
}

public sealed class ModEntry
{
    public sealed record Revision(List<ModFile> Files, bool Enabled, ModLocation Location, ModType Type, string? Tag, string? Asset);
    public Revision? PreviousVersion { get; set; }
    public string? LastInstallId { get; set; }
    public required string Id { get; init; }
    public required string Name { get; set; }
    public required ModType Type { get; set; }
    public ModLocation Location { get; set; } = ModLocation.Mods;
    public List<ModFile> Files { get; set; } = new();
    public bool Enabled { get; set; }
    public DateTimeOffset AddedAt { get; init; } = DateTimeOffset.UtcNow;

    // When an update or a version change last swapped in new files; null until the first one (then AddedAt stands in).
    public DateTimeOffset? UpdatedAt { get; set; }

    [JsonIgnore]
    public DateTimeOffset LastUpdatedAt => UpdatedAt ?? AddedAt;
    public string? Notes { get; set; }

    // Installed by the mod's own installer script rather than by copying files, so the manager
    // tracks it (name, GitHub link, updates) but can't enable, disable or uninstall its files.
    public bool ManagedByInstaller { get; set; }

    // Files that appeared in mods/, plugins/ or scripts/ while the installer ran (index keys, e.g. "x.dll", "plugins/y.asi").
    // The folder scan leaves these alone, and removing the mod deletes them.
    public List<string> InstallerFiles { get; set; } = new();

    // The linked repository. The "GitHub" names are kept so older config files still load; RepoHost says
    // where it lives (github.com when empty, or gitlab.com, codeberg.org, git.gtahub.st). For GitLab the
    // owner may include subgroups ("group/sub").
    public string? RepoHost { get; set; }
    public string? GitHubOwner { get; set; }
    public string? GitHubRepo { get; set; }
    public string? GitHubRepoUrl { get; set; }
    public string? DownloadedTag { get; set; }

    // The user said this mod has no repository: the library stops flagging it as unlinked.
    public bool NoRepository { get; set; }

    // Kept on its current version: update checks (single, all, hourly) skip it and it never shows as outdated.
    public bool VersionPinned { get; set; }
    public string? DownloadedAssetName { get; set; }
    public bool GithubHasAssets { get; set; }
    public string? LatestTag { get; set; }
    public string? LatestReleaseUrl { get; set; }
    public GitHubUpdateStatus UpdateStatus { get; set; } = GitHubUpdateStatus.Unknown;
    public DateTimeOffset? LastCheckedAt { get; set; }
    public string? LastError { get; set; }

    // Legacy single-file fields, only read to migrate older config files into Files.
    [JsonPropertyName("sourcePath")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LegacySourcePath { get; set; }

    [JsonPropertyName("installedFileName")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LegacyInstalledFileName { get; set; }

    [JsonIgnore]
    public bool HasGitHubLink => !string.IsNullOrWhiteSpace(GitHubOwner) && !string.IsNullOrWhiteSpace(GitHubRepo);
}
