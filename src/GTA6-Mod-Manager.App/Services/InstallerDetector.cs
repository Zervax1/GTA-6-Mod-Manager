namespace Gta6ModManager.App.Services;

// Looks through downloaded/extracted mod files for an installer this OS can run:
// .bat/.cmd/.ps1/.exe/.msi on Windows, .sh on Linux, named like "install" or "setup" (never "uninstall").
public static class InstallerDetector
{
    private const int MaxDepth = 4;

    public static string? Find(IEnumerable<string> entries) => Find(entries, OperatingSystem.IsWindows());

    // An installer made only for the other OS (install.cmd but no install.sh, or the reverse), so the
    // user can be told why the mod can't be installed automatically. Null when this OS has one too.
    public static string? FindForOtherOsOnly(IEnumerable<string> entries)
    {
        var list = entries.ToList();
        return Find(list) is null ? Find(list, !OperatingSystem.IsWindows()) : null;
    }

    public static string OsName(bool windows) => windows ? "Windows" : "Linux";

    private static string? Find(IEnumerable<string> entries, bool windows)
    {
        var candidates = new List<(string Path, int Depth)>();
        foreach (var entry in entries)
        {
            if (File.Exists(entry))
                Consider(entry, 0, candidates, windows);
            else if (Directory.Exists(entry))
                Walk(entry, 0, candidates, windows);
        }

        // Shallowest first; then scripts before executables, and plain "install" before "setup".
        return candidates
            .OrderBy(c => c.Depth)
            .ThenBy(c => Path.GetExtension(c.Path).ToLowerInvariant() is ".exe" or ".msi" ? 1 : 0)
            .ThenBy(c => Path.GetFileName(c.Path).Contains("install", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenBy(c => Path.GetFileName(c.Path).Length)
            .Select(c => c.Path)
            .FirstOrDefault();
    }

    private static void Walk(string dir, int depth, List<(string, int)> candidates, bool windows)
    {
        if (depth > MaxDepth || Path.GetFileName(dir).Equals("__MACOSX", StringComparison.OrdinalIgnoreCase))
            return;

        try
        {
            foreach (var file in Directory.EnumerateFiles(dir))
                Consider(file, depth, candidates, windows);
            foreach (var sub in Directory.EnumerateDirectories(dir))
                Walk(sub, depth + 1, candidates, windows);
        }
        catch (UnauthorizedAccessException)
        {
        }
        catch (IOException)
        {
        }
    }

    private static void Consider(string file, int depth, List<(string, int)> candidates, bool windows)
    {
        if (IsInstaller(file, windows))
            candidates.Add((file, depth));
    }

    public static bool IsInstaller(string path) => IsInstaller(path, OperatingSystem.IsWindows());

    private static bool IsInstaller(string path, bool windows)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        var matchesOs = windows
            ? ext is ".bat" or ".cmd" or ".ps1" or ".exe" or ".msi"
            : ext is ".sh";
        if (!matchesOs)
            return false;

        var name = Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
        if (name.Contains("uninstall") || name.Contains("uninst") || name.Contains("remove"))
            return false;

        return name.Contains("install") || name.Contains("setup");
    }
}
