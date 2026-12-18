namespace Gta6ModManager.Core.Infrastructure;

// Keeps file operations inside the folders they belong to, whatever names arrive from archives,
// release assets, config.json or the runner's managed-files index. A name like "..\..\x" or an
// absolute path is refused instead of being written or deleted somewhere else.
public static class PathGuard
{
    private static StringComparison Comparison =>
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    // True when path is strictly inside directory (after resolving "." and "..").
    public static bool IsInside(string directory, string? path)
    {
        if (string.IsNullOrWhiteSpace(directory) || string.IsNullOrWhiteSpace(path))
            return false;

        try
        {
            var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory)) + Path.DirectorySeparatorChar;
            return Path.GetFullPath(path).StartsWith(root, Comparison);
        }
        catch
        {
            return false;
        }
    }

    // A single file or folder name: no directory parts, not "." or "..", no characters the OS forbids
    // (on Windows that includes ':' so alternate data streams are out too).
    public static bool IsPlainName(string? name) =>
        !string.IsNullOrWhiteSpace(name) &&
        name is not "." and not ".." &&
        string.Equals(Path.GetFileName(name), name, StringComparison.Ordinal) &&
        name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;

    // A path relative to a mod's folder, such as "MyMod/config/settings.ini": every part a plain name.
    // Returns it with '/' separators (as stored in config.json), or null when any part is unsafe.
    public static string? NormalizeRelative(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return null;

        if (path[0] is '/' or '\\' ||
            path.Length >= 2 && char.IsLetter(path[0]) && path[1] == ':')
            return null;

        var parts = path.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0 || parts.Length > 32 || !parts.All(IsPlainName))
            return null;

        return string.Join('/', parts);
    }

    // Path.Combine for a relative path (see NormalizeRelative) that must stay inside directory.
    public static string CombineRelative(string directory, string relativePath)
    {
        var normalized = NormalizeRelative(relativePath)
                         ?? throw new InvalidOperationException($"Refused an unsafe file path: '{relativePath}'.");
        var full = Path.Combine(new[] { directory }.Concat(normalized.Split('/')).ToArray());
        if (!IsInside(directory, full))
            throw new InvalidOperationException($"Refused a file path outside its folder: '{relativePath}'.");
        return full;
    }

    // After deleting a file: removes the folders it leaves empty, up to (not including) root.
    public static void RemoveEmptyParents(string root, string filePath)
    {
        try
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(filePath));
            while (dir is not null && IsInside(root, dir) && Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any())
            {
                Directory.Delete(dir);
                dir = Path.GetDirectoryName(dir);
            }
        }
        catch
        {
            // Best effort: a folder in use or with new contents stays.
        }
    }

    // Path.Combine for a name that must stay directly inside directory.
    public static string Combine(string directory, string name)
    {
        if (!IsPlainName(name))
            throw new InvalidOperationException($"Refused an unsafe file name: '{name}'.");
        return Path.Combine(directory, name);
    }
}
