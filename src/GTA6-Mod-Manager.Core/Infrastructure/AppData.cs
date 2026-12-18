namespace Gta6ModManager.Core.Infrastructure;

// The app's own data: settings and profiles (config.json), stored mod copies, logs, the GitHub call
// counter and the cache. Deleting it resets the app to a first start.
public static class AppData
{
    public static string Root => ConfigStore.GetDefaultAppDataDir();

}
