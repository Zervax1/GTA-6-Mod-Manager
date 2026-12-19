using Gta6ModManager.Core.Models;

namespace Gta6ModManager.Core.Services;

// A log file a runner or a mod writes somewhere of its own, followed by the session that started it.
public sealed class SessionLogFile
{
    public string Label { get; set; } = string.Empty;
    // Where the game writes it.
    public string Path { get; set; } = string.Empty;
    // True for a file each run starts over (vise.log, larp's log): all of it belongs to the session once it was written
    // after the start. False for one that only grows (vise_console.log, crashes.log): only what came after StartLength.
    public bool Fresh { get; set; }
    public long StartLength { get; set; }
    // The copy kept in the session's folder when the session ended (the next run overwrites a fresh file). Null for a
    // file that is already in the session's folder.
    public string? CopyName { get; set; }
}

// Which log files to follow for a runner, from what VISE and larp-more-better write:
//  - VISE (vise_core.dll beside the game): vise.log in that folder, started over at each launch, lines "[LEVEL] message";
//    vise_console.log (the native console's log, appended to) and vise_native_trace.log (a tracer dump, replaced).
//  - larp-more-better: logs to stderr (the session's output on Linux). LARP_LOG_FILE also mirrors every line to a file,
//    started over each run, which is how its log is caught on Windows too: the session sets it to larp.log in its own
//    folder. larp-launcher.exe writes logs/play.log, play.log.err and system.log beside it, and crashes go to
//    data/<title id>/crashes.log; larp and its mods write more logs straight into data/.
public static class RunnerLogFiles
{
    public const string LarpLogName = "larp.log";

    // larp.exe or its launcher is the exe, or sits beside it (or in its bin folder).
    public static bool IsLarp(ModRunner runnerEntry)
    {
        if (runnerEntry.RunnerExePath is not { } exe)
            return false;
        if (System.IO.Path.GetFileName(exe).StartsWith("larp", StringComparison.OrdinalIgnoreCase))
            return true;
        return LarpRoots(exe).Any(root =>
            File.Exists(System.IO.Path.Combine(root, "larp.exe")) || File.Exists(System.IO.Path.Combine(root, "larp-launcher.exe"))
            || File.Exists(System.IO.Path.Combine(root, "bin", "larp.exe")));
    }

    // The folder of the exe, and its parent when the exe is in bin/.
    private static IEnumerable<string> LarpRoots(string exe)
    {
        var dir = System.IO.Path.GetDirectoryName(exe);
        if (string.IsNullOrEmpty(dir))
            yield break;
        yield return dir;
        if (string.Equals(System.IO.Path.GetFileName(dir), "bin", StringComparison.OrdinalIgnoreCase)
            && System.IO.Path.GetDirectoryName(dir) is { Length: > 0 } parent)
            yield return parent;
    }

    // The files to follow, as they are right now (their length, for the ones that only grow).
    public static List<SessionLogFile> Find(ModRunner runnerEntry, string sessionFolder, bool larpLogFile)
    {
        var files = new List<SessionLogFile>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Add(string label, string path, bool fresh, string? copyName)
        {
            if (!seen.Add(System.IO.Path.GetFullPath(path)))
                return;
            long length = 0;
            try { if (File.Exists(path)) length = new FileInfo(path).Length; } catch { }
            files.Add(new SessionLogFile { Label = label, Path = path, Fresh = fresh, StartLength = length, CopyName = copyName });
        }

        if (larpLogFile)
            Add("larp", System.IO.Path.Combine(sessionFolder, LarpLogName), fresh: true, copyName: null);

        // VISE runs from the game folder (where the mods go), or beside the exe.
        var viseFolders = new[] { runnerEntry.RunnerDirectory, System.IO.Path.GetDirectoryName(runnerEntry.RunnerExePath ?? string.Empty) }
            .Where(d => !string.IsNullOrWhiteSpace(d) && ModManager.HasViseCoreIn(d))
            .Distinct(StringComparer.OrdinalIgnoreCase);
        foreach (var dir in viseFolders)
        {
            Add("VISE", System.IO.Path.Combine(dir!, "vise.log"), fresh: true, copyName: "vise.log");
            Add("VISE console", System.IO.Path.Combine(dir!, "vise_console.log"), fresh: false, copyName: "vise_console.log");
            Add("VISE trace", System.IO.Path.Combine(dir!, "vise_native_trace.log"), fresh: true, copyName: "vise_native_trace.log");
        }

        if (IsLarp(runnerEntry))
        {
            foreach (var root in LarpRoots(runnerEntry.RunnerExePath!))
            {
                var logs = System.IO.Path.Combine(root, "logs");
                Add("play.log", System.IO.Path.Combine(logs, "play.log"), fresh: true, copyName: "play.log");
                Add("play.log.err", System.IO.Path.Combine(logs, "play.log.err"), fresh: true, copyName: "play.log.err");
                Add("system.log", System.IO.Path.Combine(logs, "system.log"), fresh: true, copyName: "system.log");

                // larp and its mods also write logs straight into data/ (stalls.log, phonemod.log, pengvin-menu.log...).
                var data = System.IO.Path.Combine(root, "data");
                try
                {
                    if (Directory.Exists(data))
                        foreach (var log in Directory.EnumerateFiles(data, "*.log").Order(StringComparer.OrdinalIgnoreCase))
                            Add(System.IO.Path.GetFileNameWithoutExtension(log), log, fresh: false, copyName: "data-" + System.IO.Path.GetFileName(log));
                    // Crash logs are kept per title, in a folder named after the title id (8 hex digits).
                    if (Directory.Exists(data))
                        foreach (var title in Directory.EnumerateDirectories(data).Where(d =>
                                     System.Text.RegularExpressions.Regex.IsMatch(System.IO.Path.GetFileName(d), "^[0-9A-Fa-f]{8}$")))
                            Add("crashes", System.IO.Path.Combine(title, "crashes.log"), fresh: false,
                                copyName: $"crashes-{System.IO.Path.GetFileName(title)}.log");
                }
                catch
                {
                    // An unreadable data folder: no crash log to follow.
                }
            }
        }

        return files;
    }

    // Whether the session's run wrote this file: a fresh one written since the start, or one whose size changed (one that
    // started over and is shorter now is read from its start).
    public static bool WrittenSince(SessionLogFile file, DateTime start)
    {
        try
        {
            if (!File.Exists(file.Path))
                return false;
            return file.Fresh
                ? File.GetLastWriteTime(file.Path) >= start.AddSeconds(-2)
                : new FileInfo(file.Path).Length != file.StartLength;
        }
        catch
        {
            return false;
        }
    }

    // A path as a Windows program under Wine sees it (Wine maps Z: to /).
    public static string WinePath(string unixPath) => "Z:" + unixPath.Replace('/', '\\');
}
