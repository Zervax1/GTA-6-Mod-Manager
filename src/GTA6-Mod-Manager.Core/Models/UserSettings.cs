namespace Gta6ModManager.Core.Models;

// The user's preferences: theme, effects, tray and cache behaviour. Kept in settings.json in the local data folder
// (see UserSettingsStore), apart from the runners and mod lists in config.json, so they survive installing a new release.
public sealed class UserSettings
{
    public string Theme { get; set; } = "gta6";

    // Colours of the "custom" theme, as #RRGGBB. Null until the user first edits it.
    public CustomThemeColors? CustomTheme { get; set; }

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

    // Install app updates from GitHub without asking (otherwise the app only says one is available).
    public bool AutoUpdate { get; set; }
}
