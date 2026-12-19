using Gta6ModManager.Core.Infrastructure;
using Gta6ModManager.Core.Services;

namespace Gta6ModManager.App.Services;

// What the uninstaller deletes besides the app itself. Each part is independent.
public sealed record DataDeletion(
    bool SettingsAndRunners, // config.json, settings.json, logs and other small files in the app data folder
    bool StoredModCopies,     // the manager's own copy of every mod's files
    bool Cache,               // downloads, images and temporary folders
    bool ModsInRunners)       // the mod files the manager put in each runner's runner folder
{
    public static readonly DataDeletion Everything = new(true, true, true, false);
    public bool Any => SettingsAndRunners || StoredModCopies || Cache || ModsInRunners;
}

// Deletes app data when uninstalling. The app should exit right after, since what it has loaded may
// now be gone from disk.
public static class DataReset
{
    private static readonly string[] StoreFolders = { ConfigStore.ManagedFolderName, "_gta6_mod_manager" };
    private static readonly string[] CacheFolders = { "cache", "tmp" };

    public static Task<string> DeleteAsync(DataDeletion what) => Task.Run(async () =>
    {
        var done = new List<string>();
        var failed = 0;
        var root = AppData.Root;

        // The mod list is needed to take mods out of the runners, and is updated when it's kept.
        ModManager? manager = null;
        if (what.ModsInRunners || (what.StoredModCopies && !what.SettingsAndRunners))
        {
            manager = new ModManager();
            await manager.LoadAsync();
        }

        if (what.ModsInRunners && manager is not null)
        {
            var removed = what.SettingsAndRunners && what.StoredModCopies
                ? manager.RemoveAllModsFromRunners()   // everything goes, including the runner's index folder
                : manager.DeleteAllModsFromRunners();  // the list stays, with every mod disabled
            done.Add($"removed {removed} mod(s) from your runner folders");
            Log.Info($"Uninstall: removed {removed} mod(s) from the runner folders.");
        }

        if (what.StoredModCopies)
        {
            if (!what.SettingsAndRunners && manager is not null)
            {
                var forgotten = manager.ForgetStoredMods();
                if (forgotten > 0)
                    done.Add($"took {forgotten} mod(s) off your lists, since their copies are gone");
            }

            foreach (var folder in StoreFolders)
                failed += DeleteFolder(Path.Combine(root, folder));
            done.Add("deleted the stored mod copies");
        }

        if (manager is not null && !what.SettingsAndRunners)
            await manager.SaveAsync();

        if (what.Cache)
        {
            failed += AppCache.Clear();
            failed += DeleteFolder(AppCache.TempRoot);
            done.Add("cleared the cache");
        }

        if (what.SettingsAndRunners)
        {
            if (Directory.Exists(root))
            {
                var keep = new HashSet<string>(StoreFolders.Concat(CacheFolders), StringComparer.OrdinalIgnoreCase);
                // The log says which mods were taken out of which runner folders: keep it when that happened.
                if (what.ModsInRunners)
                    keep.Add("logs");
                foreach (var file in Directory.EnumerateFiles(root))
                {
                    try { File.Delete(file); } catch { failed++; }
                }

                foreach (var dir in Directory.EnumerateDirectories(root).Where(d => !keep.Contains(Path.GetFileName(d))))
                    failed += DeleteFolder(dir);
            }

            // settings.json lives in the local data folder, next to the user's runner installs, which stay.
            var settings = new UserSettingsStore().SettingsPath;
            try { File.Delete(settings); } catch { failed++; }

            done.Add("deleted your settings and runners");
        }

        // Remove empty leftovers (cache/, tmp/), then the app data folder itself once nothing is left in it.
        try
        {
            foreach (var folder in CacheFolders.Select(f => Path.Combine(root, f)))
            {
                if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder, "*", SearchOption.AllDirectories).Any(File.Exists))
                    Directory.Delete(folder, recursive: true);
            }

            if (Directory.Exists(root) && !Directory.EnumerateFileSystemEntries(root).Any())
                Directory.Delete(root);
        }
        catch
        {
            // Harmless: an empty folder.
        }

        if (done.Count == 0)
            return "Your settings, mods and cache were kept.";

        var summary = char.ToUpperInvariant(done[0][0]) + string.Join(", ", done)[1..] + ".";
        return failed > 0 ? $"{summary} {failed} file(s) were in use and couldn't be deleted." : summary;
    });

    // Returns how many files couldn't be deleted.
    private static int DeleteFolder(string dir)
    {
        if (!Directory.Exists(dir))
            return 0;

        var failed = 0;
        foreach (var file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).ToList())
        {
            try { File.Delete(file); } catch { failed++; }
        }

        try { Directory.Delete(dir, recursive: true); } catch { /* something was in use */ }
        return failed;
    }
}
