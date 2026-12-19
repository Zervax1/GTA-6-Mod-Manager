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
    public RunnerPlatform Platform { get; set; } = RunnerPlatform.Windows;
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


    public string Theme { get; set; } = "gta6";
    public string ManagedFolderName { get; set; } = "_GTA6-Mod-Manager";

    // When true, closing the main window keeps the app running in the system tray.
    public bool CloseToTray { get; set; } = true;

    // The library table's sort: Enabled, Name, Status or Updated, and its direction.
    public string LibrarySort { get; set; } = "Name";
    public bool LibrarySortDescending { get; set; }

    // When true, a downloaded release file is kept in the cache after it's extracted (and reused next time);
    // when false it is deleted as soon as it has been extracted.
    public bool KeepDownloads { get; set; } = true;

    // Cache files and stored downloads not used for this many days are deleted automatically (0 = never).
    public int CacheClearDays { get; set; } = 14;
    // Slide, pop and shake animations. Off: things appear and disappear at once.
    public bool AnimationsEnabled { get; set; } = true;
    // Particles on those animations (speed lines, pop bursts). Needs animations on.
    public VisualOptions Effects { get; set; } = new();
    public bool ParticlesEnabled { get; set; } = true;
    // How often (minutes) the PortWatch catalogue is checked for changes while the app runs. 0 = only when the app starts.
    public int CatalogRefreshMinutes { get; set; } = 30;

    // False until the first-start setup chat has been finished or skipped.
    public bool SetupCompleted { get; set; }

    // Install app updates from GitHub without asking (otherwise the app only says one is available).
    public bool AutoUpdate { get; set; }

    // Colours of the "custom" theme, as #RRGGBB. Null until the user first edits it.
    public CustomThemeColors? CustomTheme { get; set; }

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
