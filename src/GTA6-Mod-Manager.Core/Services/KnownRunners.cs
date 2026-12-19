using Gta6ModManager.Core.Models;

namespace Gta6ModManager.Core.Services;

// A runner the manager knows, found in a game folder: where its game exe and its launcher are.
public sealed record KnownRunner(string Id, string Name, string GameExe, string? LauncherExe, RunnerDefinition? Definition = null)
{
    public bool HasLauncher => LauncherExe is not null;

    // What Play starts: the launcher when asked for (and there is one), otherwise the game exe.
    public string ExeFor(bool useLauncher) => useLauncher && LauncherExe is not null ? LauncherExe : GameExe;

    // The arguments the game exe needs when it is started directly, as its launcher would pass them; null when it needs
    // none. Problem says why they can't be made (larp has no game folder chosen yet).
    public IReadOnlyList<string>? DirectArguments { get; init; }
    public string? DirectProblem { get; init; }
}

// The runners whose layout is known, so their exe doesn't have to be chosen by hand.
// Definitions come from Assets/Data/authoritative-runners.json (shipped with the app) and from
// <app data>/custom-runners.json (user additions). See RunnerCatalog.
public static class KnownRunners
{
    public static IReadOnlyList<RunnerDefinition> Definitions => RunnerCatalog.LoadAll().OrderByDescending(d => d.IsAuthoritative).ToList();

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
            var searchDirs = new[] { gameDir, Path.GetDirectoryName(gameDir) }.Where(dir => !string.IsNullOrEmpty(dir)).Select(dir => dir!).ToList();
            string? FindLauncher(string? name) => string.IsNullOrWhiteSpace(name)
                ? null
                : searchDirs.Select(dir => FindFile(dir, name)).FirstOrDefault(path => path is not null);

            // On Linux a native build of the launcher beats the Windows one: it runs without Proton and starts the game itself.
            string? launcher = null;
            if (!OperatingSystem.IsWindows() && FindLauncher(definition.LinuxLauncherExe) is { } native && RunnerLauncher.IsNativeExecutable(native))
                launcher = native;
            launcher ??= FindLauncher(definition.LauncherExe);

            var known = new KnownRunner(definition.Id, definition.Name, game, launcher, definition);
            return ApplySpecialArgs(definition.Id, known);
        }

        return null;
    }

    public static KnownRunner? Detect(ModRunner runnerEntry) => Detect(runnerEntry.RunnerDirectory);

    // The arguments to add when Play starts this runner: only for the detected game exe started directly (not the
    // launcher, and not an exe or command the user set themselves).
    public static IReadOnlyList<string>? LaunchArguments(ModRunner runnerEntry)
    {
        if (runnerEntry.UseLauncher || runnerEntry.RunnerExeCustom || Detect(runnerEntry) is not { DirectArguments: { } args } known)
            return null;
        return string.Equals(runnerEntry.RunnerExePath, known.GameExe, StringComparison.OrdinalIgnoreCase) ? args : null;
    }

    private static KnownRunner ApplySpecialArgs(string id, KnownRunner known)
    {
        // larp-more-better needs arguments derived from files next to the runner when started directly.
        if (string.Equals(id, "larp-more-better", StringComparison.OrdinalIgnoreCase))
            return WithLarpArguments(known);
        return known;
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
