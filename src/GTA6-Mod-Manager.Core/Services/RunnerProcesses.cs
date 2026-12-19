using System.Diagnostics;
using Gta6ModManager.Core.Infrastructure;
using Gta6ModManager.Core.Models;

namespace Gta6ModManager.Core.Services;

// Whether a runner's game is running, and stopping it. A game counts as running while a session Play started is still
// going, or while a process has the name of the runner's exe (for a known runner also its game exe and its launcher):
// that also finds a game started outside the manager, or one whose launcher has already closed. Under Proton a Windows
// program's process is named after its exe (Linux keeps the first 15 characters of the name).
public static class RunnerProcesses
{
    // Ending gracefully gets this long before the processes are killed.
    public static readonly TimeSpan GraceTime = TimeSpan.FromSeconds(5);

    public static IReadOnlyList<string> ExeNames(ModRunner runnerEntry)
    {
        var names = new List<string>();
        void Add(string? path)
        {
            if (!string.IsNullOrWhiteSpace(path))
                names.Add(Path.GetFileName(path));
        }

        Add(runnerEntry.RunnerExePath);
        if (KnownRunners.Detect(runnerEntry) is { } known)
        {
            Add(known.GameExe);
            Add(known.LauncherExe);
        }

        return names.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    // Whether a process name (as .NET gives it) is one of the exe names.
    public static bool Matches(string processName, IEnumerable<string> exeNames)
    {
        foreach (var exe in exeNames)
        {
            var stem = Path.GetFileNameWithoutExtension(exe);
            if (string.Equals(processName, exe, StringComparison.OrdinalIgnoreCase)
                || string.Equals(processName, stem, StringComparison.OrdinalIgnoreCase)
                || (exe.Length > 15 && string.Equals(processName, exe[..15], StringComparison.OrdinalIgnoreCase)))
                return true;
        }

        return false;
    }

    // Ids of the running processes of this runner's game, launcher or exe.
    public static List<int> Find(ModRunner runnerEntry)
    {
        var names = ExeNames(runnerEntry);
        var found = new List<int>();
        if (names.Count == 0)
            return found;

        var self = Environment.ProcessId;
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    if (process.Id != self && Matches(process.ProcessName, names))
                        found.Add(process.Id);
                }
                catch
                {
                    // Gone, or not ours to look at.
                }
            }
        }

        return found;
    }

    public static bool IsRunning(ModRunner runnerEntry) =>
        RunnerSessions.All.Any(s => s.Info.RunnerId == runnerEntry.Id && s.State == RunnerSessionState.Running) || Find(runnerEntry).Count > 0;

    // Asks the game (and the session's process) to close, and kills whatever is still there after the grace time.
    // Returns how many processes had to be killed.
    public static async Task<int> StopAsync(ModRunner runnerEntry)
    {
        var ids = new HashSet<int>(Find(runnerEntry));
        foreach (var session in RunnerSessions.All.Where(s => s.Info.RunnerId == runnerEntry.Id && s.State == RunnerSessionState.Running))
            if (session.Info.Pid is { } pid)
                ids.Add(pid);
        if (ids.Count == 0)
            return 0;

        RunnerSessions.MarkStopping(runnerEntry.Id);
        Log.Write(LogLevel.Info, "Runner", $"Stopping {runnerEntry.Name} (process {string.Join(", ", ids)}).");
        foreach (var id in ids)
            AskToClose(id);

        var deadline = DateTime.UtcNow + GraceTime;
        while (DateTime.UtcNow < deadline && ids.Any(Alive))
            await Task.Delay(250);

        var killed = 0;
        foreach (var id in ids.Where(Alive))
        {
            try
            {
                using var process = Process.GetProcessById(id);
                process.Kill(entireProcessTree: true);
                killed++;
            }
            catch (Exception ex)
            {
                Log.Write(LogLevel.Warn, "Runner", $"Could not stop process {id}: {ex.Message}");
            }
        }

        // Children that outlived their parent (Wine's helpers) are found by name again.
        foreach (var id in Find(runnerEntry))
        {
            try
            {
                using var process = Process.GetProcessById(id);
                process.Kill(entireProcessTree: true);
                killed++;
            }
            catch
            {
            }
        }

        Log.Write(killed > 0 ? LogLevel.Warn : LogLevel.Info, "Runner",
            killed > 0 ? $"{runnerEntry.Name} didn't close within {GraceTime.TotalSeconds:0}s; killed {killed} process(es)." : $"{runnerEntry.Name} closed.");
        return killed;
    }

    // Windows: close the main window, as clicking X would. Linux: SIGTERM, which Wine turns into closing the program.
    private static void AskToClose(int id)
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                using var process = Process.GetProcessById(id);
                process.CloseMainWindow();
            }
            else
            {
                using var kill = Process.Start(new ProcessStartInfo("kill") { ArgumentList = { "-TERM", id.ToString() }, UseShellExecute = false });
                kill?.WaitForExit(2000);
            }
        }
        catch
        {
            // It is killed after the grace time instead.
        }
    }

    private static bool Alive(int id)
    {
        try
        {
            using var process = Process.GetProcessById(id);
            return !process.HasExited;
        }
        catch
        {
            return false;
        }
    }
}
