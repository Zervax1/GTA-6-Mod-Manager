using System.Text.RegularExpressions;

namespace Gta6ModManager.Core.Services;

public sealed record ProtonInstall(string Name, string Path);

// Finds Proton installations on Linux: Steam's own (steamapps/common/Proton*), custom builds such as GE-Proton
// (compatibilitytools.d), in the default Steam folders, Flatpak Steam and any other Steam library folder.
// A folder counts when it holds a "proton" script.
public static partial class ProtonLocator
{
    public static IReadOnlyList<ProtonInstall> Find(string? home = null, IEnumerable<string>? systemToolDirs = null)
    {
        home ??= Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        systemToolDirs ??= new[] { "/usr/share/steam/compatibilitytools.d", "/usr/local/share/steam/compatibilitytools.d" };

        var steamRoots = new List<string>
        {
            System.IO.Path.Combine(home, ".steam", "steam"),
            System.IO.Path.Combine(home, ".steam", "root"),
            System.IO.Path.Combine(home, ".local", "share", "Steam"),
            System.IO.Path.Combine(home, ".var", "app", "com.valvesoftware.Steam", ".local", "share", "Steam"),
        };

        // ~/.steam/steam and ~/.steam/root are usually just links to ~/.local/share/Steam. Resolve them first and keep each
        // real Steam folder once, in the order above (so the default Steam location wins), or every version is found
        // once per link.
        steamRoots = steamRoots.Select(Resolve).Where(Directory.Exists).Distinct(StringComparer.Ordinal).ToList();

        // Other Steam libraries (another drive) are listed in each root's libraryfolders.vdf.
        var libraries = new List<string>(steamRoots);
        foreach (var root in steamRoots)
            libraries.AddRange(ReadLibraryFolders(root).Select(Resolve));
        libraries = libraries.Distinct(StringComparer.Ordinal).ToList();

        var toolDirs = steamRoots.Select(r => System.IO.Path.Combine(r, "compatibilitytools.d")).Concat(systemToolDirs).ToList();

        var found = new List<ProtonInstall>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        void Consider(string dir)
        {
            try
            {
                if (!File.Exists(System.IO.Path.Combine(dir, "proton")))
                    return;
                // "Proton-GE Latest" style links point at a real build: list that build once, under its own name.
                var real = Resolve(dir);
                if (seen.Add(real))
                    found.Add(new ProtonInstall(System.IO.Path.GetFileName(real), real));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        foreach (var library in libraries)
        {
            var common = System.IO.Path.Combine(library, "steamapps", "common");
            if (Directory.Exists(common))
                foreach (var dir in Directory.EnumerateDirectories(common, "Proton*"))
                    Consider(dir);
        }

        foreach (var tools in toolDirs)
            if (Directory.Exists(tools))
                foreach (var dir in Directory.EnumerateDirectories(tools))
                    Consider(dir);

        return found.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    // The folder a link points to (all the way), or the folder itself.
    private static string Resolve(string dir)
    {
        try
        {
            var full = System.IO.Path.GetFullPath(dir).TrimEnd('/');
            return new DirectoryInfo(full).ResolveLinkTarget(true)?.FullName.TrimEnd('/') ?? full;
        }
        catch (IOException)
        {
            return dir;
        }
    }

    private static IEnumerable<string> ReadLibraryFolders(string steamRoot)
    {
        var file = System.IO.Path.Combine(steamRoot, "steamapps", "libraryfolders.vdf");
        if (!File.Exists(file))
            return Array.Empty<string>();

        try
        {
            return PathLine().Matches(File.ReadAllText(file))
                .Select(m => m.Groups[1].Value.Replace("\\\\", "\\"))
                .Where(Directory.Exists)
                .ToList();
        }
        catch (IOException)
        {
            return Array.Empty<string>();
        }
    }

    [GeneratedRegex("\"path\"\\s+\"([^\"]+)\"")]
    private static partial Regex PathLine();
}
