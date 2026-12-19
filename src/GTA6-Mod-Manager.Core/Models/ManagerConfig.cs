using System.Text.Json.Serialization;

namespace Gta6ModManager.Core.Models;

public sealed class ModRunner
{
    public required string Id { get; init; }
    public required string Name { get; set; }
    public string? RunnerDirectory { get; set; }
    public string? CatalogId { get; set; }
    // The release tag, when the manager installed this runner from its repository. The runner's own files win (RunnerVersion).
    public string? InstalledVersion { get; set; }

    // True for runners the user added themselves; only those can be deleted. The runner that was there from the start can't.
    public bool IsCustom { get; set; }

    // The runner executable (e.g. larp.exe) that Play starts. Null until chosen. For a known runner (KnownRunners) it is
    // filled in from the game folder, unless RunnerExeCustom says the user typed or chose another one.
    public string? RunnerExePath { get; set; }
    public bool RunnerExeCustom { get; set; }
    // Known runners only: Play starts the runner's launcher instead of the game exe.
    public bool UseLauncher { get; set; }
    // Proton runners only: the Proton install (folder holding the "proton" script) and the command that starts the exe.
    public string? ProtonPath { get; set; }
    public string? ProtonCommand { get; set; }
    // Extra environment variables for the Proton command, one KEY=VALUE per line.
    public string? ProtonEnvironment { get; set; }
    // Proton runners only: start with PROTON_LOG=1, so Proton writes its (large) debug log into the session's folder.
    public bool ProtonDebugLog { get; set; }

    // What the runner is, and which mod binary format it loads.
    // Always this computer's platform (set on load, see ConfigStore): a Windows runner can't be played on Linux and back.
    public RunnerPlatform Platform { get; set; } = RunnerPlatforms.ForThisComputer;
    public ModFileKind FileKind { get; set; } = ModFileKind.Windows;

    public List<ModEntry> Mods { get; set; } = new();
}

public sealed class ManagerConfig
{
    // Each runner is tied to one runner directory and holds its own mod list.
    [JsonPropertyName("profiles")]
    public List<ModRunner> Runners { get; set; } = new();
    [JsonPropertyName("activeProfileId")]
    public string? ActiveRunnerId { get; set; }


    public string ManagedFolderName { get; set; } = "_GTA6-Mod-Manager";

    // The user's preferences, stored in settings.json (UserSettingsStore). The properties below pass through to it and
    // are still written to config.json, so a config from before settings.json moves its values over on the first load.
    [JsonIgnore]
    public UserSettings Settings { get; set; } = new();

    public string Theme { get => Settings.Theme; set => Settings.Theme = value; }
    public bool CloseToTray { get => Settings.CloseToTray; set => Settings.CloseToTray = value; }
    public string LibrarySort { get => Settings.LibrarySort; set => Settings.LibrarySort = value; }
    public bool LibrarySortDescending { get => Settings.LibrarySortDescending; set => Settings.LibrarySortDescending = value; }
    public bool KeepDownloads { get => Settings.KeepDownloads; set => Settings.KeepDownloads = value; }
    public int CacheClearDays { get => Settings.CacheClearDays; set => Settings.CacheClearDays = value; }
    public bool AnimationsEnabled { get => Settings.AnimationsEnabled; set => Settings.AnimationsEnabled = value; }
    public VisualOptions Effects { get => Settings.Effects; set => Settings.Effects = value; }
    public bool ParticlesEnabled { get => Settings.ParticlesEnabled; set => Settings.ParticlesEnabled = value; }
    public int CatalogRefreshMinutes { get => Settings.CatalogRefreshMinutes; set => Settings.CatalogRefreshMinutes = value; }
    public bool AutoUpdate { get => Settings.AutoUpdate; set => Settings.AutoUpdate = value; }
    public CustomThemeColors? CustomTheme { get => Settings.CustomTheme; set => Settings.CustomTheme = value; }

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

public sealed class CustomThemeColors
{
    public string Accent { get; set; } = "#FF2E97";
    public string AccentAlt { get; set; } = "#D946EF";
    public string Background { get; set; } = "#1A0714";
    public string Surface { get; set; } = "#3D0F31";
    public string Text { get; set; } = "#FFF0F8";
    public string TextSecondary { get; set; } = "#F5B8DD";
    public string TextMuted { get; set; } = "#B87BA3";
    public bool IsLight { get; set; }
}

public sealed class VisualOptions
{
    public bool Background { get; set; } = true;
    public bool Cursor { get; set; } = true;
    public bool Parallax { get; set; } = true;
    public bool Clock { get; set; }
    public int Density { get; set; } = 40;
    public int Speed { get; set; } = 100;
    public int Glow { get; set; } = 60;
}
