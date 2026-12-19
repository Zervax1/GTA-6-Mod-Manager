namespace Gta6ModManager.Core.Infrastructure;

// The app's own data: runners and mod lists (config.json), stored mod copies, logs, the GitHub call
// counter and the cache. Deleting it resets the app to a first start.
public static class AppData
{
    public static string Root => ConfigStore.GetDefaultAppDataDir();

    // The per-user local data folder for what the user made (settings.json, custom-runners.json), kept outside the
    // installation so a new release can't overwrite it: %LOCALAPPDATA%\GTA6MM on Windows, ~/.local/share/GTA6MM on Linux.
    public static string LocalRoot => Path.Combine(
        OperatingSystem.IsWindows()
            ? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share"),
        "GTA6MM");
}
