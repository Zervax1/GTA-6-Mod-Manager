using System.Security.Cryptography;
using System.Text;

namespace Gta6ModManager.Core.Infrastructure;

// Everything the app can download again: GitHub API answers and release files, the PortWatch catalogue
// and its images, VISE bundles, and temporary extraction folders. Settings → Clear cache empties it.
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

    // Limits, oldest first out. Release files are re-downloaded when needed again; images too.
    private const long MaxAssetBytes = 100L * 1024 * 1024;
    private const long MaxImageBytes = 30L * 1024 * 1024;
    private static readonly TimeSpan MaxAssetAge = TimeSpan.FromDays(14);
    private static readonly TimeSpan MaxImageAge = TimeSpan.FromDays(30);
    private static readonly TimeSpan MaxTempAge = TimeSpan.FromHours(12);
    private static readonly object TrimGate = new();

    // Keeps the cache small: drops release files and images that are old or over the size limit,
    // and temporary folders left behind (by a crash, or by a mod installer that was run from them).
    public static void Trim()
    {
        lock (TrimGate)
        {
            try
            {
                var freed = TrimFolder(Path.Combine(Root, "github-assets"), MaxAssetBytes, MaxAssetAge, perSubfolder: true)
                            + TrimFolder(Path.Combine(Root, "images"), MaxImageBytes, MaxImageAge, perSubfolder: false)
                            + SweepTemp();
                if (freed > 0)
                    Log.Info($"Cache trimmed: freed {FormatSize(freed)}.");
            }
            catch (Exception ex)
            {
                Log.Warn("Cache trim failed.", ex);
            }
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
