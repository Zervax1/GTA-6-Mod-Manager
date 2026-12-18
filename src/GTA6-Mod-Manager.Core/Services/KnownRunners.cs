using Gta6ModManager.Core.Models;

namespace Gta6ModManager.Core.Services;

// A runner the manager knows, found in a game folder: where its game exe and its launcher are.
public sealed record KnownRunner(string Id, string Name, string GameExe, string? LauncherExe)
{
    public bool HasLauncher => LauncherExe is not null;

    // What Play starts: the launcher when asked for (and there is one), otherwise the game exe.
    public string ExeFor(bool useLauncher) => useLauncher && LauncherExe is not null ? LauncherExe : GameExe;

    // The arguments the game exe needs when it is started directly, as its launcher would pass them; null when it needs
    // none. Problem says why they can't be made (larp has no game folder chosen yet).
    public IReadOnlyList<string>? DirectArguments { get; init; }
    public string? DirectProblem { get; init; }
}

// The runners whose layout is known, so their exe doesn't have to be chosen by hand:
//  - larp-more-better: the game folder (where mods go) is bin/, with larp.exe in it; larp-launcher.exe is one folder up.
//    Started directly, larp.exe needs what its launcher passes: run "<game folder>" --execute --console series-x|s, with
//    the game folder from game-dir.txt and the console from options.ini (_console = x or s). Its launcher's other
//    settings (presets, env.ini) only apply when the launcher starts it.
//  - vodka: vodka.exe and vodka-launcher.exe side by side in the game folder.
// The exe is looked for in the game folder and in its bin/ (in case the install folder itself was chosen); the launcher
// beside the exe, or one folder up from it.
public static class KnownRunners
{
    private sealed record Definition(string Id, string Name, string GameExe, string LauncherExe);

    private static readonly Definition[] Definitions =
    [
        new("larp-more-better", "larp-more-better", "larp.exe", "larp-launcher.exe"),
        new("vodka", "vodka", "vodka.exe", "vodka-launcher.exe"),
    ];

    public static KnownRunner? Detect(string? runnerDirectory)
    {
        if (string.IsNullOrWhiteSpace(runnerDirectory) || !Directory.Exists(runnerDirectory))
            return null;

        var folder = Path.GetFullPath(runnerDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        foreach (var definition in Definitions)
        {
            var game = new[] { folder, Path.Combine(folder, "bin") }
                .Select(dir => FindFile(dir, definition.GameExe))
                .FirstOrDefault(path => path is not null);
            if (game is null)
                continue;

            var gameDir = Path.GetDirectoryName(game)!;
            var launcher = new[] { gameDir, Path.GetDirectoryName(gameDir) }
                .Where(dir => !string.IsNullOrEmpty(dir))
                .Select(dir => FindFile(dir!, definition.LauncherExe))
                .FirstOrDefault(path => path is not null);
            var known = new KnownRunner(definition.Id, definition.Name, game, launcher);
            return definition.Id == "larp-more-better" ? WithLarpArguments(known) : known;
        }

        return null;
    }

    public static KnownRunner? Detect(ModProfile profile) => Detect(profile.RunnerDirectory);

    // The arguments to add when Play starts this runner: only for the detected game exe started directly (not the
    // launcher, and not an exe or command the user set themselves).
    public static IReadOnlyList<string>? LaunchArguments(ModProfile profile)
    {
        if (profile.UseLauncher || profile.RunnerExeCustom || Detect(profile) is not { DirectArguments: { } args } known)
            return null;
        return string.Equals(profile.RunnerExePath, known.GameExe, StringComparison.OrdinalIgnoreCase) ? args : null;
    }

    private static KnownRunner WithLarpArguments(KnownRunner known)
    {
        var gameDir = Path.GetDirectoryName(known.GameExe)!;
        var roots = new[] { gameDir, Path.GetDirectoryName(gameDir) }.Where(d => !string.IsNullOrEmpty(d)).Select(d => d!).ToList();
        var titleFile = roots.Select(r => Path.Combine(r, "game-dir.txt")).FirstOrDefault(File.Exists);
        var title = titleFile is null ? null : SafeRead(titleFile)?.Trim().Trim('"');
        if (string.IsNullOrWhiteSpace(title))
            return known with { DirectProblem = "larp-more-better has no game folder yet: start it with its launcher once and choose the game folder there, or switch Start with to Launcher." };

        var console = "series-x";
        var options = roots.Select(r => Path.Combine(r, "options.ini")).FirstOrDefault(File.Exists);
        foreach (var line in (options is null ? null : SafeRead(options))?.Split('\n') ?? [])
        {
            var parts = line.Split('=', 2);
            if (parts.Length == 2 && parts[0].Trim() == "_console")
                console = parts[1].Trim().StartsWith('s') ? "series-s" : "series-x";
        }

        return known with { DirectArguments = ["run", title, "--execute", "--console", console] };
    }

    private static string? SafeRead(string path)
    {
        try { return File.ReadAllText(path); }
        catch { return null; }
    }

    // The file by name in a folder, in whatever case it has on disk.
    private static string? FindFile(string folder, string name)
    {
        try
        {
            if (!Directory.Exists(folder))
                return null;
            return Directory.EnumerateFiles(folder)
                .FirstOrDefault(f => string.Equals(Path.GetFileName(f), name, StringComparison.OrdinalIgnoreCase));
        }
        catch
        {
            return null;
        }
    }
}
