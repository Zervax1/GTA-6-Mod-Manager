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
