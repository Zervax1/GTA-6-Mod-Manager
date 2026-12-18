using System.Runtime.CompilerServices;
using System.Text;

namespace Gta6ModManager.Core.Infrastructure;

public enum LogLevel
{
    Debug,
    Info,
    Warn,
    Error
}

// One line of the app's log, as the Logs tab shows it. Source is the part of the app that wrote it (Mods, GitHub, Runner...).
public sealed record LogEntry(DateTime Time, LogLevel Level, string Source, string Message, string? Detail);

// The app's log: one plain-text file per day in <app data>/logs (app-2026-12-17.log), kept for 14 days.
// Each line has the time, level, source, thread and message; exceptions are written in full underneath.
// Debug lines are only written to the file when GTA6MM_DEBUG=1 is set or the app is started with --debug, but the last
// few thousand lines of every level are kept in memory for the Logs tab, which also hears each new one through Entry.
// Writing a log line never throws: logging must not be what breaks the app.
public static class Log
{
    private const long MaxFileBytes = 5 * 1024 * 1024;
    private const int KeepDays = 14;
    private const int KeepInMemory = 5000;
    private static readonly object Gate = new();
    private static readonly Queue<LogEntry> Recent = new();
    private static bool _cleaned;

    public static bool DebugEnabled { get; set; } =
        Environment.GetEnvironmentVariable("GTA6MM_DEBUG") is "1" or "true";

    // Raised on the thread that wrote the line, after it is stored.
    public static event Action<LogEntry>? Entry;

    public static string Directory => Path.Combine(ConfigStore.GetDefaultAppDataDir(), "logs");

    // The lines written since the app started (at most the last 5000), oldest first.
    public static IReadOnlyList<LogEntry> Snapshot()
    {
        lock (Gate)
            return Recent.ToList();
    }

    // Deletes every log file and every finished runner session; returns how many couldn't be deleted (in use).
    public static int Clear()
    {
        var failed = 0;
        lock (Gate)
        {
            if (!System.IO.Directory.Exists(Directory))
                return 0;
            foreach (var file in System.IO.Directory.EnumerateFiles(Directory))
            {
                try { File.Delete(file); } catch { failed++; }
            }
        }

        return failed + Services.RunnerSessions.DeleteFinished();
    }

    public static string CurrentFile => Path.Combine(Directory, $"app-{DateTime.Now:yyyy-MM-dd}.log");

    public static void Debug(string message, [CallerFilePath] string caller = "") =>
        Write(LogLevel.Debug, message, null, SourceOf(caller));

    public static void Info(string message, [CallerFilePath] string caller = "") =>
        Write(LogLevel.Info, message, null, SourceOf(caller));

    public static void Warn(string message, Exception? exception = null, [CallerFilePath] string caller = "") =>
        Write(LogLevel.Warn, message, exception, SourceOf(caller));

    public static void Error(string message, Exception? exception = null, [CallerFilePath] string caller = "") =>
        Write(LogLevel.Error, message, exception, SourceOf(caller));

    // For a line whose source isn't the file that writes it (the runner sessions write for "Runner" from anywhere).
    public static void Write(LogLevel level, string source, string message, Exception? exception = null) =>
        Write(level, message, exception, source);

    // URLs in the log without their query string (tokens and other noise live there).
    public static string Url(string? url)
    {
        if (string.IsNullOrEmpty(url))
            return string.Empty;
        var cut = url.IndexOf('?');
        return cut < 0 ? url : url[..cut];
    }

    // The part of the app a source file belongs to, by its name. Used to filter the Logs tab.
    public static string SourceOf(string callerFile)
    {
        var name = Path.GetFileNameWithoutExtension(callerFile.Replace('\\', '/').Split('/')[^1]);
        if (name.StartsWith("ModManager", StringComparison.Ordinal) || name is "ModClassifier" or "InstallFileItemViewModel")
            return "Mods";
        if (name.StartsWith("GitHub", StringComparison.Ordinal) || name is "ReadmeService" or "RepoHosts")
            return "GitHub";
        if (name.StartsWith("Runner", StringComparison.Ordinal) || name is "ProtonLocator")
            return "Runner";
        if (name is "PortWatchCatalogService" or "BrowseViewModel" or "CatalogModViewModel")
            return "Catalog";
        if (name is "BackupService")
            return "Backup";
        if (name is "AppUpdater" or "AppInstaller" or "ViseInstaller")
            return "Install";
        if (name is "ScriptRunner")
            return "Scripts";
        return "App";
    }

    private static void Write(LogLevel level, string message, Exception? exception, string source)
    {
        try
        {
            var entry = new LogEntry(DateTime.Now, level, source, message.Replace("\r", string.Empty), exception?.ToString().Replace("\r", string.Empty));
            lock (Gate)
            {
                Recent.Enqueue(entry);
                while (Recent.Count > KeepInMemory)
                    Recent.Dequeue();
            }

            if (level != LogLevel.Debug || DebugEnabled)
                WriteFile(entry);

            Entry?.Invoke(entry);
        }
        catch
        {
            // Ignored on purpose.
        }
    }

    public static string Format(LogEntry entry, bool withThread = false)
    {
        var line = new StringBuilder()
            .Append(entry.Time.ToString("yyyy-MM-dd HH:mm:ss.fff"))
            .Append(' ')
            .Append(entry.Level.ToString().ToUpperInvariant().PadRight(5))
            .Append(' ')
            .Append(entry.Source.PadRight(7));
        if (withThread)
            line.Append(" [").Append(Environment.CurrentManagedThreadId.ToString().PadLeft(3)).Append(']');
        line.Append(' ').Append(entry.Message.Replace("\n", "\n    "));
        if (entry.Detail is not null)
            line.Append("\n    ").Append(entry.Detail.Replace("\n", "\n    "));
        return line.ToString();
    }

    private static void WriteFile(LogEntry entry)
    {
        var text = Format(entry, withThread: true) + "\n";
        lock (Gate)
        {
            System.IO.Directory.CreateDirectory(Directory);
            if (!_cleaned)
            {
                _cleaned = true;
                RemoveOldFiles();
            }

            var file = CurrentFile;
            if (File.Exists(file) && new FileInfo(file).Length > MaxFileBytes)
                File.Move(file, file + ".1", overwrite: true); // one older chunk per day is plenty

            File.AppendAllText(file, text);
        }

        System.Diagnostics.Debug.Write(text);
    }

    private static void RemoveOldFiles()
    {
        foreach (var file in System.IO.Directory.EnumerateFiles(Directory, "app-*.log*"))
        {
            if (DateTime.Now - File.GetLastWriteTime(file) > TimeSpan.FromDays(KeepDays))
            {
                try { File.Delete(file); }
                catch { /* in use */ }
            }
        }
    }
}
