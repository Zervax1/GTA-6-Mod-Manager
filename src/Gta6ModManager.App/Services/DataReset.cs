using Gta6ModManager.Core.Infrastructure;
using Gta6ModManager.Core.Services;

namespace Gta6ModManager.App.Services;

// "Delete all data" (Settings, and optionally when uninstalling). The app should exit right after,
// since everything it has loaded is now gone from disk.
public static class DataReset
{
    public static Task<string> DeleteAllAsync(bool removeModsFromRunners) => Task.Run(async () =>
    {
        var removed = 0;
        if (removeModsFromRunners)
        {
            var manager = new ModManager();
            await manager.LoadAsync();
            removed = manager.RemoveAllModsFromRunners();
        }

        var failed = AppData.DeleteAll();
        var summary = removeModsFromRunners
            ? $"Deleted all app data and removed {removed} mod(s) from your runner folders."
            : "Deleted all app data. Mod files in your runner folders were left in place.";
        return failed > 0 ? $"{summary} {failed} file(s) were in use and couldn't be deleted." : summary;
    });
}
