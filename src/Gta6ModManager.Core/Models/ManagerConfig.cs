using System.Text.Json.Serialization;

namespace Gta6ModManager.Core.Models;

public sealed class ModProfile
{
    public required string Id { get; init; }
    public required string Name { get; set; }
    public string? RunnerDirectory { get; set; }

    // What the runner is, and which mod binary format it loads.
    public RunnerPlatform Platform { get; set; } = RunnerPlatform.Windows;
    public ModFileKind FileKind { get; set; } = ModFileKind.Windows;

    public List<ModEntry> Mods { get; set; } = new();
}

public sealed class ManagerConfig
{
    // Each profile is tied to one runner directory and holds its own mod list.
    public List<ModProfile> Profiles { get; set; } = new();
    public string? ActiveProfileId { get; set; }

    public string Theme { get; set; } = "gta6";
    public string ManagedFolderName { get; set; } = "_gta6_mod_manager";

    // When true, closing the main window keeps the app running in the system tray.
    public bool CloseToTray { get; set; } = true;

    // False until the first-start setup chat has been finished or skipped.
    public bool SetupCompleted { get; set; }

    // Legacy fields, only read to migrate older config files.
    [JsonPropertyName("gameDirectory")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LegacyGameDirectory { get; set; }

    [JsonPropertyName("mods")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<ModEntry>? LegacyMods { get; set; }

    [JsonPropertyName("gitHubReleases")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<GitHubReleaseEntry>? LegacyGitHubReleases { get; set; }
}
