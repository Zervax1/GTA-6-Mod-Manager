using System.Security.Cryptography;
using System.Text;

namespace Gta6ModManager.Core.Infrastructure;

// Everything the app can download again: GitHub API answers, the PortWatch catalogue,
// VISE bundles, and temporary extraction folders. Images are kept in memory only.
public static class AppCache
{
    public static string Root => Path.Combine(ConfigStore.GetDefaultAppDataDir(), "cache");

    // Temporary downloads/extractions; mods are copied out of here before they're used.
    // On Linux and macOS /tmp is shared by every user, so another account could pre-create the folder
    // and swap files the app later runs (mod installers, updates). There it lives in the app's own data
    // folder instead, readable only by this user. Windows' %TEMP% is already per-user.
    public static string TempRoot
    {
        get
        {
            if (OperatingSystem.IsWindows())
                return Path.Combine(Path.GetTempPath(), ConfigStore.AppFolderName);

            var dir = Path.Combine(ConfigStore.GetDefaultAppDataDir(), "tmp");
            if (!System.IO.Directory.Exists(dir))
                System.IO.Directory.CreateDirectory(dir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            return dir;
        }
    }

    // VISE bundles used to live next to the config.
    private static string LegacyViseBundles => Path.Combine(ConfigStore.GetDefaultAppDataDir(), "vise-bundles");

    // Raised after a clear, so in-memory copies (images, release info) can be dropped too.
    public static event Action? Cleared;

    public static string Directory(string name)
    {
        var dir = Path.Combine(Root, name);
        System.IO.Directory.CreateDirectory(dir);
        return dir;
    }

    public static string Key(string text) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..32].ToLowerInvariant();

    public static long SizeBytes() => new[] { Root, TempRoot, LegacyViseBundles }.Sum(FolderSize);

    // Returns how many files couldn't be deleted (in use, e.g. a mod installer still running from a temp folder).
    public static int Clear()
    {
        var failed = 0;
        foreach (var dir in new[] { Root, TempRoot, LegacyViseBundles })
            failed += DeleteContents(dir);

        Cleared?.Invoke();
        return failed;
    }

    public static string FormatSize(long bytes) => bytes switch
    {
        >= 1024L * 1024 * 1024 => $"{bytes / 1024d / 1024d / 1024d:0.0} GB",
        >= 1024 * 1024 => $"{bytes / 1024d / 1024d:0.0} MB",
        >= 1024 => $"{bytes / 1024d:0} KB",
        _ => $"{bytes} B"
    };

    // Reads a cached text file if it is younger than maxAge (any age when maxAge is null).
    public static string? ReadText(string path, TimeSpan? maxAge = null)
    {
        try
        {
            if (!File.Exists(path))
                return null;
            if (maxAge is { } age && DateTime.UtcNow - File.GetLastWriteTimeUtc(path) > age)
                return null;
            return File.ReadAllText(path);
        }
        catch
        {
            return null;
        }
    }

    public static void WriteText(string path, string text)
    {
        try
        {
            System.IO.Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temp = path + ".tmp";
            File.WriteAllText(temp, text);
            File.Move(temp, path, overwrite: true);
        }
        catch
        {
            // Caching is best effort.
        }
    }

    // Limits, oldest first out. Release files are re-downloaded when needed again.
    private const long MaxAssetBytes = 100L * 1024 * 1024;
    private static readonly TimeSpan MaxAssetAge = TimeSpan.FromDays(14);
    private static readonly TimeSpan MaxTempAge = TimeSpan.FromHours(12);
    private static readonly object TrimGate = new();

    // Keeps the cache small: drops old/excess release files, removes legacy disk-cached images,
    // and sweeps temporary folders left by a crash or mod installer.
    public static void Trim()
    {
        lock (TrimGate)
        {
            try
            {
                var legacyImages = Path.Combine(Root, "images");
                // Release files are no longer kept (they went in github-assets in older versions).
                var legacyAssets = Path.Combine(Root, "github-assets");
                var freed = FolderSize(legacyAssets)
                            + FolderSize(legacyImages);
                DeleteContents(legacyImages);
                DeleteContents(legacyAssets);
                try { if (System.IO.Directory.Exists(legacyAssets)) System.IO.Directory.Delete(legacyAssets); } catch { }
                freed += SweepTemp();
                if (freed > 0)
                    Log.Info($"Cache trimmed: freed {FormatSize(freed)}.");
            }
            catch (Exception ex)
            {
                Log.Warn("Cache trim failed.", ex);
            }
        }
    }

    // Marks a stored download or VISE bundle as used just now, so ClearExpired counts its age from the last use.
    public static void Touch(string dir)
    {
        try { System.IO.Directory.SetLastWriteTimeUtc(dir, DateTime.UtcNow); }
        catch { /* best effort */ }
    }

    // The automatic clear (Settings > Storage): deletes whatever in the cache hasn't been used for maxAge.
    // A stored download (downloads/<repository>/<tag>) and an extracted VISE bundle go as a whole once the
    // newest thing in them is that old; the small API/catalogue/README files go one by one.
    // Returns the bytes freed. Files in use are skipped and tried again next time.
    public static long ClearExpired(TimeSpan maxAge)
    {
        if (maxAge < TimeSpan.FromHours(1))
            return 0;

        lock (TrimGate)
        {
            long freed = 0;
            var cutoff = DateTime.UtcNow - maxAge;
            try
            {
                var downloads = Path.Combine(Root, "downloads");
                var viseBundles = Path.Combine(Root, "vise-bundles");
                foreach (var unit in UnitDirectories(downloads, depth: 2).Concat(UnitDirectories(viseBundles, depth: 1))
                             .Concat(UnitDirectories(LegacyViseBundles, depth: 1)))
                    freed += DeleteIfOlder(unit, cutoff);

                if (System.IO.Directory.Exists(Root))
                {
                    foreach (var file in System.IO.Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories).ToList())
                    {
                        if (PathGuard.IsInside(downloads, file) || PathGuard.IsInside(viseBundles, file))
                            continue; // those are handled as whole folders above

                        var info = new FileInfo(file);
                        if (Newest(info) >= cutoff)
                            continue;
                        try { var size = info.Length; info.Delete(); freed += size; }
                        catch { /* in use */ }
                    }
                }

                // Folders left empty (a repository with no stored tags, an emptied cache area).
                foreach (var root in new[] { Root, LegacyViseBundles })
                    RemoveEmptyFolders(root, keepRoot: true);

                if (freed > 0)
                    Log.Info($"Cache auto-clear: freed {FormatSize(freed)} (not used for {maxAge.TotalDays:0} day(s)).");
            }
            catch (Exception ex)
            {
                Log.Warn("Cache auto-clear failed.", ex);
            }

            return freed;
        }
    }

    private static IEnumerable<string> UnitDirectories(string root, int depth)
    {
        if (!System.IO.Directory.Exists(root))
            return Array.Empty<string>();

        IEnumerable<string> level = new[] { root };
        for (var i = 0; i < depth; i++)
            level = level.SelectMany(d => System.IO.Directory.EnumerateDirectories(d)).ToList();
        return level.ToList();
    }

    // Extracted files keep the archive's old timestamps, so a folder's age also counts its own (and its
    // subfolders') last change and creation, which are from when it was made or last used.
    // A timestamp from the future (archives carry whatever their author's clock said) counts as now.
    private static DateTime Newest(FileSystemInfo info)
    {
        var newest = info.LastWriteTimeUtc > info.CreationTimeUtc ? info.LastWriteTimeUtc : info.CreationTimeUtc;
        var now = DateTime.UtcNow;
        return newest > now ? now : newest;
    }

    private static DateTime NewestIn(string dir)
    {
        var newest = Newest(new DirectoryInfo(dir));
        foreach (var entry in new DirectoryInfo(dir).EnumerateFileSystemInfos("*", SearchOption.AllDirectories))
        {
            var t = Newest(entry);
            if (t > newest)
                newest = t;
        }

        return newest;
    }

    private static long DeleteIfOlder(string dir, DateTime cutoff)
    {
        try
        {
            if (NewestIn(dir) >= cutoff)
                return 0;
            var size = FolderSize(dir);
            System.IO.Directory.Delete(dir, recursive: true);
            return size;
        }
        catch
        {
            return 0; // in use, or gone already
        }
    }

    private static void RemoveEmptyFolders(string dir, bool keepRoot)
    {
        if (!System.IO.Directory.Exists(dir))
            return;

        foreach (var sub in System.IO.Directory.EnumerateDirectories(dir))
            RemoveEmptyFolders(sub, keepRoot: false);

        if (!keepRoot && !System.IO.Directory.EnumerateFileSystemEntries(dir).Any())
        {
            try { System.IO.Directory.Delete(dir); } catch { /* in use */ }
        }
    }

    // One download (or extraction) is one folder; removes it once it's no longer needed.
    public static void DeleteTemp(string? dir)
    {
        if (dir is null || !PathGuard.IsInside(TempRoot, dir) || !System.IO.Directory.Exists(dir))
            return;

        var size = FolderSize(dir);
        try
        {
            System.IO.Directory.Delete(dir, recursive: true);
            Log.Debug($"Removed temp folder {dir} ({FormatSize(size)}).");
        }
        catch (Exception ex)
        {
            Log.Debug($"Couldn't remove temp folder {dir} yet: {ex.Message}");
        }
    }

    private static long SweepTemp()
    {
        long freed = 0;
        foreach (var root in new[] { TempRoot, Path.Combine(Path.GetTempPath(), "Gta6ModManager") })
        {
            if (!System.IO.Directory.Exists(root))
                continue;

            // TempRoot/<kind>/<one folder per download>
            foreach (var kind in System.IO.Directory.EnumerateDirectories(root))
            {
                foreach (var item in System.IO.Directory.EnumerateDirectories(kind).ToList())
                {
                    if (DateTime.UtcNow - System.IO.Directory.GetLastWriteTimeUtc(item) < MaxTempAge)
                        continue;
                    var size = FolderSize(item);
                    try { System.IO.Directory.Delete(item, recursive: true); freed += size; }
                    catch { /* in use */ }
                }
            }
        }

        return freed;
    }

    // Entries (files, or one folder per cached download) past maxAge go first, then the least recently
    // used until the folder is under maxBytes.
    private static long TrimFolder(string dir, long maxBytes, TimeSpan maxAge, bool perSubfolder)
    {
        if (!System.IO.Directory.Exists(dir))
            return 0;

        var entries = (perSubfolder
                ? System.IO.Directory.EnumerateDirectories(dir).Select(d => (Path: d, Size: FolderSize(d), Time: NewestWrite(d), IsDir: true))
                : System.IO.Directory.EnumerateFiles(dir).Select(f => (Path: f, Size: new FileInfo(f).Length, Time: File.GetLastWriteTimeUtc(f), IsDir: false)))
            .OrderBy(e => e.Time)
            .ToList();

        var total = entries.Sum(e => e.Size);
        long freed = 0;
        foreach (var entry in entries)
        {
            var tooOld = DateTime.UtcNow - entry.Time > maxAge;
            if (!tooOld && total <= maxBytes)
                break;

            // Anything used in the last hour may be part of an install happening right now.
            if (DateTime.UtcNow - entry.Time < TimeSpan.FromHours(1))
                continue;

            try
            {
                if (entry.IsDir)
                    System.IO.Directory.Delete(entry.Path, recursive: true);
                else
                    File.Delete(entry.Path);
                total -= entry.Size;
                freed += entry.Size;
            }
            catch
            {
                // In use; try again next time.
            }
        }

        return freed;
    }

    private static DateTime NewestWrite(string dir)
    {
        try
        {
            return new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.AllDirectories)
                .Select(f => f.LastWriteTimeUtc)
                .DefaultIfEmpty(System.IO.Directory.GetLastWriteTimeUtc(dir))
                .Max();
        }
        catch
        {
            return DateTime.MinValue;
        }
    }

    private static long FolderSize(string dir)
    {
        try
        {
            return System.IO.Directory.Exists(dir)
                ? new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length)
                : 0;
        }
        catch
        {
            return 0;
        }
    }

    private static int DeleteContents(string dir)
    {
        if (!System.IO.Directory.Exists(dir))
            return 0;

        var failed = 0;
        foreach (var file in System.IO.Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).ToList())
        {
            try { File.Delete(file); }
            catch { failed++; }
        }

        foreach (var sub in System.IO.Directory.EnumerateDirectories(dir, "*", SearchOption.AllDirectories)
                     .OrderByDescending(d => d.Length).ToList())
        {
            try { System.IO.Directory.Delete(sub); }
            catch { /* not empty: something in it was in use */ }
        }

        return failed;
    }
}
