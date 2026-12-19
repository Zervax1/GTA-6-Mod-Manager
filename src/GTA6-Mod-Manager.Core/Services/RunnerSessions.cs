using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Gta6ModManager.Core.Infrastructure;
using Gta6ModManager.Core.Models;

namespace Gta6ModManager.Core.Services;

public enum RunnerSessionState
{
    Running,
    // Ended normally.
    Exited,
    // Ended with code 0, but within seconds of starting: usually it never got going.
    ExitedEarly,
    // Ended with a non-zero code.
    Failed,
    // Was still running when the manager closed, and had ended by the time it opened again.
    Unknown
}

// What session.json in a session's folder holds.
public sealed class RunnerSessionInfo
{
    public string RunnerId { get; set; } = string.Empty;
    public string RunnerName { get; set; } = string.Empty;
    public RunnerPlatform Platform { get; set; }
    public DateTime StartedAt { get; set; }
    public DateTime? EndedAt { get; set; }
    public int? Pid { get; set; }
    public int? ExitCode { get; set; }
    public bool ProtonDebugLog { get; set; }
    // Stop was pressed in the manager: its exit code (from being ended) is not a crash.
    public bool StoppedByUser { get; set; }
    // Log files of the runner and its mods (larp, VISE) that the session follows.
    public List<SessionLogFile> Files { get; set; } = new();
}

// One log the Logs tab can show for a session: where to read it, and from which byte.
public sealed record SessionLogView(string Label, string Path, long Offset);

// One start of a runner: its folder in <logs>/runners holds session.json, output.log (what the manager wrote about the
// start and the end, and on Linux everything the game and Proton printed) and, with Proton's debug log on, steam-*.log.
public sealed class RunnerSession
{
    // Ending within this long of starting, even with code 0, is reported as an early exit.
    public static readonly TimeSpan EarlyExit = TimeSpan.FromSeconds(10);

    private Process? _process;
    private Timer? _poll;

    internal RunnerSession(string folder, RunnerSessionInfo info)
    {
        Folder = folder;
        Info = info;
    }

    public string Folder { get; }
    public RunnerSessionInfo Info { get; }
    public string OutputPath => Path.Combine(Folder, "output.log");

    // Proton writes steam-<GAMEID>.log; the newest one in the folder.
    public string? ProtonLogPath =>
        Directory.Exists(Folder)
            ? Directory.EnumerateFiles(Folder, "steam-*.log").OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault()
            : null;

    // Raised (on any thread) when the session ends.
    public event Action<RunnerSession>? Changed;

    public bool IsTracked => _process is not null || _poll is not null;

    public RunnerSessionState State
    {
        get
        {
            if (Info.EndedAt is not { } ended)
                return IsTracked ? RunnerSessionState.Running : RunnerSessionState.Unknown;
            if (Info.StoppedByUser)
                return RunnerSessionState.Exited;
            if (Info.ExitCode is { } code && code != 0)
                return RunnerSessionState.Failed;
            return ended - Info.StartedAt < EarlyExit ? RunnerSessionState.ExitedEarly : RunnerSessionState.Exited;
        }
    }

    public TimeSpan Duration => (Info.EndedAt ?? DateTime.Now) - Info.StartedAt;

    // The logs to show for this session, besides its output: while it runs, the files where the game writes them (once
    // the run has written them); afterwards, the copies kept in the session's folder.
    public List<SessionLogView> LogViews()
    {
        var views = new List<SessionLogView>();
        var running = State == RunnerSessionState.Running;
        foreach (var file in Info.Files)
        {
            if (running || file.CopyName is null)
            {
                if (RunnerLogFiles.WrittenSince(file, Info.StartedAt))
                    views.Add(new SessionLogView(file.Label, file.Path, file.Fresh ? 0 : file.StartLength));
            }
            else if (File.Exists(System.IO.Path.Combine(Folder, file.CopyName)))
            {
                views.Add(new SessionLogView(file.Label, System.IO.Path.Combine(Folder, file.CopyName), 0));
            }
        }

        if (ProtonLogPath is { } proton)
            views.Add(new SessionLogView("Proton", proton, 0));
        return views;
    }

    // Keeps what this run wrote to the followed files in the session's folder: the next run starts vise.log over.
    internal void KeepLogCopies()
    {
        foreach (var file in Info.Files)
        {
            if (file.CopyName is null || !RunnerLogFiles.WrittenSince(file, Info.StartedAt))
                continue;
            try
            {
                var target = System.IO.Path.Combine(Folder, file.CopyName);
                using var source = new FileStream(file.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                if (!file.Fresh && file.StartLength <= source.Length)
                    source.Seek(file.StartLength, SeekOrigin.Begin);
                using var copy = File.Create(target);
                source.CopyTo(copy);
            }
            catch (Exception ex)
            {
                Log.Write(LogLevel.Warn, "Runner", $"Could not keep a copy of {file.Path} with the session: {ex.Message}");
            }
        }
    }

    internal void Track(Process process)
    {
        _process = process;
        process.EnableRaisingEvents = true;
        process.Exited += (_, _) =>
        {
            int? code = null;
            try { code = process.ExitCode; } catch { /* not ours to read */ }
            End(code);
            process.Dispose();
        };
        // It may have ended before the handler was attached.
        if (process.HasExited)
        {
            int? code = null;
            try { code = process.ExitCode; } catch { }
            End(code);
        }
    }

    // A session that was running when the manager last closed: if its process is still the game, watch it until it ends.
    // A process that isn't our child can't give its exit code, so that stays unknown.
    internal bool Reattach()
    {
        if (Info.Pid is not { } pid)
            return false;
        try
        {
            var process = Process.GetProcessById(pid);
            if (process.HasExited || Math.Abs((process.StartTime - Info.StartedAt).TotalSeconds) > 30)
                return false; // the id now belongs to something else
            process.Dispose();
        }
        catch
        {
            return false;
        }

        _poll = new Timer(_ =>
        {
            bool alive;
            try { using var p = Process.GetProcessById(pid); alive = !p.HasExited; }
            catch { alive = false; }
            if (!alive)
                End(null);
        }, null, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(2));
        return true;
    }

    private int _ended;

    private void End(int? code)
    {
        if (Interlocked.Exchange(ref _ended, 1) == 1)
            return;
        _poll?.Dispose();
        _poll = null;
        _process = null;
        Info.EndedAt = DateTime.Now;
        Info.ExitCode = code;
        KeepLogCopies();
        RunnerSessions.Save(this);

        var codeText = code is { } c ? $"code {RunnerSessions.DescribeExitCode(c)}" : "an unknown code";
        var after = RunnerSessions.FormatDuration(Duration);
        RunnerSessions.AppendNote(this, $"Exited with {codeText} after {after}.");
        var (level, text) = State switch
        {
            RunnerSessionState.Failed => (LogLevel.Error, $"{Info.RunnerName} exited with {codeText} after {after}. Its output is on the Logs tab."),
            _ when Info.StoppedByUser => (LogLevel.Info, $"{Info.RunnerName} was stopped from the manager after {after} ({codeText})."),
            RunnerSessionState.ExitedEarly => (LogLevel.Warn, $"{Info.RunnerName} exited after only {after}. Its output is on the Logs tab."),
            _ => (LogLevel.Info, $"{Info.RunnerName} exited with {codeText} after {after}.")
        };
        Log.Write(level, "Runner", text);
        Changed?.Invoke(this);
        RunnerSessions.RaiseEnded(this);
    }
}

// Every runner session the manager knows about: the ones started now, and the past ones still on disk (kept 14 days,
// and at most the 40 newest).
public static class RunnerSessions
{
    private const int KeepDays = 14;
    private const int KeepCount = 40;
    private static readonly object Gate = new();
    private static List<RunnerSession>? _sessions;

    public static string Root => Path.Combine(Log.Directory, "runners");

    // Raised (on the calling thread) when Play starts a session.
    public static event Action<RunnerSession>? Started;

    // Raised (on any thread) when any session ends, also one watched again from before the manager restarted.
    public static event Action<RunnerSession>? Ended;

    internal static void RaiseEnded(RunnerSession session) => Ended?.Invoke(session);

    // Marks the running sessions of a runner as stopped from the manager, so how they end isn't reported as a crash.
    public static void MarkStopping(string runnerId)
    {
        foreach (var session in All.Where(s => s.Info.RunnerId == runnerId && s.State == RunnerSessionState.Running))
        {
            session.Info.StoppedByUser = true;
            Save(session);
        }
    }

    // An exit code as a person can read it: Windows status codes in hex (0xC0000005 is an access violation), and on Linux
    // a process ended by a signal (128 + its number) named after the signal.
    public static string DescribeExitCode(int code)
    {
        if (code < 0 || code > 0xFFFF)
        {
            var hex = $"0x{unchecked((uint)code):X8}";
            return unchecked((uint)code) switch
            {
                0xC0000005 => $"{hex}, access violation",
                0xC00000FD => $"{hex}, stack overflow",
                0xC0000409 => $"{hex}, stack buffer overrun",
                0xC0000374 => $"{hex}, heap corruption",
                0xE06D7363 => $"{hex}, unhandled C++ exception",
                _ => hex
            };
        }

        if (!OperatingSystem.IsWindows() && code > 128 && code < 160)
        {
            var signal = (code - 128) switch
            {
                4 => "SIGILL", 6 => "SIGABRT", 7 => "SIGBUS", 8 => "SIGFPE", 9 => "SIGKILL",
                11 => "SIGSEGV, a crash", 15 => "SIGTERM", _ => $"signal {code - 128}"
            };
            return $"{code}, ended by {signal}";
        }

        return code.ToString();
    }

    // Newest first.
    public static IReadOnlyList<RunnerSession> All
    {
        get
        {
            lock (Gate)
                return (_sessions ??= Load()).ToList();
        }
    }

    // Starts the runner and its session. Throws when the runner can't be started (for example umu-run isn't installed).
    public static RunnerSession Start(ModRunner runnerEntry)
    {
        if (RunnerLauncher.Problem(runnerEntry) is { } problem)
            throw new InvalidOperationException(problem);

        var now = DateTime.Now;
        var folder = Path.Combine(Root, $"{now:yyyyMMdd-HHmmss}-{Slug(runnerEntry.Name)}");
        for (var n = 2; Directory.Exists(folder); n++)
            folder = Path.Combine(Root, $"{now:yyyyMMdd-HHmmss}-{Slug(runnerEntry.Name)}-{n}");
        Directory.CreateDirectory(folder);

        var proton = !OperatingSystem.IsWindows() && runnerEntry.Platform == RunnerPlatform.LinuxProton;
        var session = new RunnerSession(folder, new RunnerSessionInfo
        {
            RunnerId = runnerEntry.Id,
            RunnerName = runnerEntry.Name,
            Platform = runnerEntry.Platform,
            StartedAt = now,
            ProtonDebugLog = proton && runnerEntry.ProtonDebugLog
        });

        // larp-more-better mirrors its log to LARP_LOG_FILE (a Windows path under Proton), unless the runner sets it itself.
        var extra = new Dictionary<string, string>();
        var larpFile = RunnerLogFiles.IsLarp(runnerEntry) && !RunnerLauncher.SetsVariable(proton ? runnerEntry.ProtonEnvironment : null, "LARP_LOG_FILE");
        if (larpFile)
        {
            var path = Path.Combine(folder, RunnerLogFiles.LarpLogName);
            extra["LARP_LOG_FILE"] = proton ? RunnerLogFiles.WinePath(path) : path;
        }
        session.Info.Files = RunnerLogFiles.Find(runnerEntry, folder, larpFile);

        // Recorded in the session (shown on the Logs tab) before the error goes to the caller.
        void Fail(Exception ex)
        {
            AppendNote(session, $"Could not start: {ex.Message}");
            session.Info.EndedAt = DateTime.Now;
            session.Info.ExitCode = -1;
            Save(session);
            Add(session);
            Log.Write(LogLevel.Error, "Runner", $"Could not start {runnerEntry.Name}.", ex);
        }

        ProcessStartInfo info;
        try
        {
            info = RunnerLauncher.BuildStartInfo(runnerEntry,
                outputPath: OperatingSystem.IsWindows() ? null : session.OutputPath,
                protonLogDir: session.Info.ProtonDebugLog ? folder : null,
                extraEnvironment: extra,
                arguments: KnownRunners.LaunchArguments(runnerEntry));
        }
        catch (Exception ex)
        {
            Fail(ex);   // e.g. VODKA's launcher couldn't prepare the Play command
            throw;
        }

        var header = new StringBuilder()
            .Append($"Starting {runnerEntry.Name} at {now:yyyy-MM-dd HH:mm:ss}\n")
            .Append($"Platform: {(proton ? "Linux (Proton)" : runnerEntry.Platform.ToString())}\n")
            .Append($"Folder: {info.WorkingDirectory}\n");
        if (OperatingSystem.IsWindows())
        {
            header.Append($"Exe: {info.FileName}\n");
            if (info.ArgumentList.Count > 0)
                header.Append($"Arguments: {string.Join(' ', info.ArgumentList)}\n");
            header.Append("Windows games print no output here; the start and the exit are recorded.\n");
        }
        else
            header.Append("Script:\n").Append("    ").Append(info.ArgumentList[^1].Replace("\n", "\n    ")).Append('\n');
        if (session.Info.ProtonDebugLog)
            header.Append("Proton debug log: on (PROTON_LOG=1), written to this session's folder.\n");
        foreach (var file in session.Info.Files)
            header.Append($"Following {file.Label}: {file.Path}\n");
        AppendNote(session, header.ToString().TrimEnd('\n'));

        Process process;
        try
        {
            process = StartProcess(info);
        }
        catch (Exception ex)
        {
            Fail(ex);
            throw;
        }

        session.Info.Pid = process.Id;
        Save(session);
        Add(session);
        Log.Write(LogLevel.Info, "Runner",
            $"Started {runnerEntry.Name} (process {process.Id}){(session.Info.ProtonDebugLog ? " with Proton's debug log on" : string.Empty)}. Session folder: {folder}");
        session.Track(process);
        Started?.Invoke(session);
        return session;
    }

    private static Process StartProcess(ProcessStartInfo info)
    {
        try
        {
            return Process.Start(info) ?? throw new InvalidOperationException("The runner did not start.");
        }
        catch (System.ComponentModel.Win32Exception ex) when (OperatingSystem.IsWindows() && ex.NativeErrorCode == 740)
        {
            // The exe asks to run as administrator, which only the shell can do: start it that way, without the extra
            // variables (a larp log mirror is the only thing lost).
            var shell = new ProcessStartInfo(info.FileName) { WorkingDirectory = info.WorkingDirectory, UseShellExecute = true };
            return Process.Start(shell) ?? throw new InvalidOperationException("The runner did not start.");
        }
    }

    // Deletes the folders of sessions that have ended; returns how many couldn't be deleted.
    public static int DeleteFinished()
    {
        var failed = 0;
        lock (Gate)
        {
            _sessions ??= Load();
            foreach (var session in _sessions.Where(s => s.State != RunnerSessionState.Running).ToList())
            {
                try
                {
                    if (Directory.Exists(session.Folder))
                        Directory.Delete(session.Folder, recursive: true);
                    _sessions.Remove(session);
                }
                catch
                {
                    failed++;
                }
            }
        }

        return failed;
    }

    internal static void Save(RunnerSession session)
    {
        try
        {
            File.WriteAllText(Path.Combine(session.Folder, "session.json"),
                JsonSerializer.Serialize(session.Info, CoreJsonContext.Default.RunnerSessionInfo));
        }
        catch (Exception ex)
        {
            Log.Write(LogLevel.Warn, "Runner", $"Could not save the session file in {session.Folder}.", ex);
        }
    }

    // A line from the manager in the session's output, marked with "==" so it stands apart from what the game printed.
    internal static void AppendNote(RunnerSession session, string text)
    {
        try
        {
            var lines = text.Split('\n').Select(l => "== " + l);
            File.AppendAllText(session.OutputPath, string.Join('\n', lines) + "\n");
        }
        catch
        {
            // The session still runs without its notes.
        }
    }

    public static string FormatDuration(TimeSpan time) =>
        time.TotalHours >= 1 ? $"{(int)time.TotalHours}h {time.Minutes}m"
        : time.TotalMinutes >= 1 ? $"{time.Minutes}m {time.Seconds}s"
        : $"{Math.Max(0, time.TotalSeconds):0.#}s";

    private static void Add(RunnerSession session)
    {
        lock (Gate)
        {
            _sessions ??= Load();
            _sessions.Insert(0, session);
        }
    }

    private static List<RunnerSession> Load()
    {
        var sessions = new List<RunnerSession>();
        try
        {
            if (!Directory.Exists(Root))
                return sessions;

            var folders = Directory.EnumerateDirectories(Root).OrderByDescending(Path.GetFileName, StringComparer.Ordinal).ToList();
            for (var i = 0; i < folders.Count; i++)
            {
                var folder = folders[i];
                RunnerSessionInfo? info = null;
                try
                {
                    var file = Path.Combine(folder, "session.json");
                    if (File.Exists(file))
                        info = JsonSerializer.Deserialize(File.ReadAllText(file), CoreJsonContext.Default.RunnerSessionInfo);
                }
                catch
                {
                    // A broken session file: the folder is treated as old.
                }

                var session = info is null ? null : new RunnerSession(folder, info);
                var running = session is not null && info!.EndedAt is null && session.Reattach();
                var tooOld = info is null || DateTime.Now - info.StartedAt > TimeSpan.FromDays(KeepDays) || sessions.Count >= KeepCount;
                if (tooOld && !running)
                {
                    try { Directory.Delete(folder, recursive: true); } catch { /* in use: try again next time */ }
                    continue;
                }

                if (running)
                    Log.Write(LogLevel.Info, "Runner", $"{info!.RunnerName} is still running from before (process {info.Pid}); watching it again.");
                sessions.Add(session!);
            }
        }
        catch (Exception ex)
        {
            Log.Write(LogLevel.Warn, "Runner", "Could not read the past runner sessions.", ex);
        }

        return sessions;
    }

    private static string Slug(string name)
    {
        var chars = name.Select(c => char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : '-').ToArray();
        var slug = new string(chars).Trim('-');
        while (slug.Contains("--", StringComparison.Ordinal))
            slug = slug.Replace("--", "-", StringComparison.Ordinal);
        return slug.Length == 0 ? "runner" : slug[..Math.Min(slug.Length, 40)];
    }
}

// Reads what has been added to a file since the last call, line by line, while something else may still be writing it.
// A very large file starts near its end (the last 4 MB), and a file that shrank (deleted and started over) is read again
// from the start.
public sealed class FileTail
{
    private const long StartWindow = 4 * 1024 * 1024;
    private readonly string _path;
    private readonly StringBuilder _partial = new();
    private readonly Decoder _decoder = Encoding.UTF8.GetDecoder();
    private long _offset = -1;
    private readonly long _start;

    // startOffset: where the part to read begins (for a file that only grows, where it ended when the session started).
    public FileTail(string path, long startOffset = 0)
    {
        _path = path;
        _start = Math.Max(0, startOffset);
    }

    public string Path => _path;

    // True when the first read skipped the start of a large file.
    public bool SkippedStart { get; private set; }

    public List<string> ReadNew()
    {
        var lines = new List<string>();
        try
        {
            if (!File.Exists(_path))
                return lines;

            using var stream = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var skipFirst = false;
            if (_offset < 0)
            {
                _offset = _start <= stream.Length ? _start : 0;
                if (stream.Length - _offset > StartWindow)
                {
                    _offset = stream.Length - StartWindow;
                    SkippedStart = skipFirst = true;
                }
            }
            else if (stream.Length < _offset)
            {
                _offset = 0;
                _partial.Clear();
            }

            if (stream.Length == _offset)
                return lines;

            stream.Seek(_offset, SeekOrigin.Begin);
            var bytes = new byte[64 * 1024];
            var chars = new char[Encoding.UTF8.GetMaxCharCount(bytes.Length)];
            int read;
            while ((read = stream.Read(bytes, 0, bytes.Length)) > 0)
            {
                _offset += read;
                var count = _decoder.GetChars(bytes, 0, read, chars, 0);
                for (var i = 0; i < count; i++)
                {
                    var c = chars[i];
                    if (c == '\n')
                    {
                        if (skipFirst)
                            skipFirst = false;
                        else
                            lines.Add(_partial.ToString().TrimEnd('\r'));
                        _partial.Clear();
                    }
                    else
                    {
                        _partial.Append(c);
                    }
                }
            }
        }
        catch
        {
            // Unreadable right now: try again on the next call.
        }

        return lines;
    }
}
