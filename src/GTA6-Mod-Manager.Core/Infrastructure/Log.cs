using System.Text;

namespace Gta6ModManager.Core.Infrastructure;

public enum LogLevel
{
    Debug,
    Info,
    Warn,
    Error
}

// The app's log: one plain-text file per day in <app data>/logs (app-2026-12-17.log), kept for 14 days.
// Each line has the time, level, thread and message; exceptions are written in full underneath.
// Debug lines are only written when GTA6MM_DEBUG=1 is set or the app is started with --debug.
// Writing a log line never throws: logging must not be what breaks the app.
public static class Log
{
    private const long MaxFileBytes = 5 * 1024 * 1024;
    private const int KeepDays = 14;
    private static readonly object Gate = new();
    private static bool _cleaned;

    public static bool DebugEnabled { get; set; } =
        Environment.GetEnvironmentVariable("GTA6MM_DEBUG") is "1" or "true";

    public static string Directory => Path.Combine(ConfigStore.GetDefaultAppDataDir(), "logs");

    // Deletes every log file; returns how many couldn't be deleted (in use).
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

        return failed;
    }

    public static string CurrentFile => Path.Combine(Directory, $"app-{DateTime.Now:yyyy-MM-dd}.log");

    public static void Debug(string message)
    {
        if (DebugEnabled)
            Write(LogLevel.Debug, message, null);
    }

    public static void Info(string message) => Write(LogLevel.Info, message, null);

    public static void Warn(string message, Exception? exception = null) => Write(LogLevel.Warn, message, exception);

    public static void Error(string message, Exception? exception = null) => Write(LogLevel.Error, message, exception);

    // URLs in the log without their query string (tokens and other noise live there).
    public static string Url(string? url)
    {
        if (string.IsNullOrEmpty(url))
            return string.Empty;
        var cut = url.IndexOf('?');
        return cut < 0 ? url : url[..cut];
    }

    private static void Write(LogLevel level, string message, Exception? exception)
    {
        try
        {
            var line = new StringBuilder()
                .Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff"))
                .Append(' ')
                .Append(level.ToString().ToUpperInvariant().PadRight(5))
                .Append(" [")
                .Append(Environment.CurrentManagedThreadId.ToString().PadLeft(3))
                .Append("] ")
                .Append(message.Replace("\r", string.Empty).Replace("\n", "\n    "));
            if (exception is not null)
                line.Append("\n    ").Append(exception.ToString().Replace("\r", string.Empty).Replace("\n", "\n    "));
            line.Append('\n');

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

                File.AppendAllText(file, line.ToString());
            }

            System.Diagnostics.Debug.Write(line.ToString());
        }
        catch
        {
            // Ignored on purpose.
        }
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
