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

    // Path.Combine for a name that must stay directly inside directory.
    public static string Combine(string directory, string name)
    {
        if (!IsPlainName(name))
            throw new InvalidOperationException($"Refused an unsafe file name: '{name}'.");
        return Path.Combine(directory, name);
    }
}
