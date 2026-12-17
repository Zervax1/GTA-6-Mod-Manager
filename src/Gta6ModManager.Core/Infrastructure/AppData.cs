namespace Gta6ModManager.Core.Infrastructure;

// The app's own data: settings and profiles (config.json), stored mod copies, logs, the GitHub call
// counter and the cache. Deleting it resets the app to a first start.
public static class AppData
{
    public static string Root => ConfigStore.GetDefaultAppDataDir();

    // Returns the number of files that couldn't be deleted.
    public static int DeleteAll()
    {
        AppCache.Clear();

        var failed = 0;
        if (!Directory.Exists(Root))
            return 0;

        foreach (var file in Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories).ToList())
        {
            try { File.Delete(file); }
            catch { failed++; }
        }

        try { Directory.Delete(Root, recursive: true); }
        catch { /* something was in use; what could go is gone */ }

        return failed;
    }
}
