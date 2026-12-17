namespace Gta6ModManager.App.Services;

// Looks through downloaded/extracted mod files for an installer this OS can run:
// .bat/.cmd/.ps1/.exe/.msi on Windows, .sh on Linux, named like "install" or "setup" (never "uninstall").
public static class InstallerDetector
{
    private const int MaxDepth = 4;

    public static string? Find(IEnumerable<string> entries)
    {
        var candidates = new List<(string Path, int Depth)>();
        foreach (var entry in entries)
        {
            if (File.Exists(entry))
                Consider(entry, 0, candidates);
            else if (Directory.Exists(entry))
                Walk(entry, 0, candidates);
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

    private static void Walk(string dir, int depth, List<(string, int)> candidates)
    {
        if (depth > MaxDepth || Path.GetFileName(dir).Equals("__MACOSX", StringComparison.OrdinalIgnoreCase))
            return;

        try
        {
            foreach (var file in Directory.EnumerateFiles(dir))
                Consider(file, depth, candidates);
            foreach (var sub in Directory.EnumerateDirectories(dir))
                Walk(sub, depth + 1, candidates);
        }
        catch (UnauthorizedAccessException)
        {
        }
        catch (IOException)
        {
        }
    }

    private static void Consider(string file, int depth, List<(string, int)> candidates)
    {
        if (IsInstaller(file))
            candidates.Add((file, depth));
    }

    public static bool IsInstaller(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        var matchesOs = OperatingSystem.IsWindows()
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
