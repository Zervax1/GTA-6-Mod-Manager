using System.Diagnostics;
using System.Text;
using Gta6ModManager.Core.Infrastructure;

namespace Gta6ModManager.App.Services;

public sealed record ScriptResult(int ExitCode, string Output, string LogPath)
{
    public bool Succeeded => ExitCode == 0;

    public string Tail(int lines = 12) =>
        string.Join(Environment.NewLine, Output.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Length > 0).TakeLast(lines));
}

// Runs installer scripts either hidden (no window; output captured to a log) or in a visible terminal.
public static class ScriptRunner
{
    private static string LogDirectory => Path.Combine(ConfigStore.GetDefaultAppDataDir(), "logs");

    // No window at all. Stdin is closed so a script that unexpectedly prompts gets EOF instead of hanging.
    public static async Task<ScriptResult> RunHiddenAsync(string script, IReadOnlyList<string> args, string logName)
    {
        ProcessStartInfo psi;
        if (OperatingSystem.IsWindows())
        {
            // cmd /c strips the outer quotes, leaving: "script" "arg1" "arg2"
            var quoted = string.Join(' ', new[] { script }.Concat(args).Select(CmdQuote));
            psi = new ProcessStartInfo("cmd.exe") { Arguments = $"/c \"{quoted}\"" };
        }
        else
        {
            psi = new ProcessStartInfo("bash");
            psi.ArgumentList.Add(script);
            foreach (var arg in args)
                psi.ArgumentList.Add(arg);
        }

        psi.UseShellExecute = false;
        psi.CreateNoWindow = true;
        psi.RedirectStandardOutput = true;
        psi.RedirectStandardError = true;
        psi.RedirectStandardInput = true;
        psi.WorkingDirectory = Path.GetDirectoryName(script) ?? Environment.CurrentDirectory;

        var output = new StringBuilder();
        using var process = new Process { StartInfo = psi };
        process.OutputDataReceived += (_, e) => { if (e.Data is not null) lock (output) output.AppendLine(e.Data); };
        process.ErrorDataReceived += (_, e) => { if (e.Data is not null) lock (output) output.AppendLine(e.Data); };

        process.Start();
        process.StandardInput.Close();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        await process.WaitForExitAsync();

        string text;
        lock (output)
            text = output.ToString();

        var logPath = WriteLog(logName, script, args, process.ExitCode, text);
        if (process.ExitCode == 0)
            Log.Info($"Script {Path.GetFileName(script)} {string.Join(' ', args)} finished (exit 0). Output: {logPath}");
        else
            Log.Warn($"Script {Path.GetFileName(script)} {string.Join(' ', args)} failed with exit code {process.ExitCode}. Output: {logPath}");
        return new ScriptResult(process.ExitCode, text, logPath);
    }

    private static string WriteLog(string logName, string script, IReadOnlyList<string> args, int exitCode, string output)
    {
        try
        {
            Directory.CreateDirectory(LogDirectory);
            var path = Path.Combine(LogDirectory, $"{logName}-{DateTime.Now:yyyyMMdd-HHmmss}.log");
            File.WriteAllText(path, $"> {script} {string.Join(' ', args)}{Environment.NewLine}{output}{Environment.NewLine}exit code {exitCode}{Environment.NewLine}");
            return path;
        }
        catch
        {
            return string.Empty;
        }
    }

    // A mod's own installer, shown to the user so they can answer its questions.
    // The window stays open at the end so its result can be read.
    public static (Process? Process, string Note) RunVisible(string installer)
    {
        Log.Info($"Running the mod installer {installer} in a visible window.");
        var workingDir = Path.GetDirectoryName(installer) ?? Environment.CurrentDirectory;
        var ext = Path.GetExtension(installer).ToLowerInvariant();

        if (OperatingSystem.IsWindows())
        {
            ProcessStartInfo psi = ext switch
            {
                ".exe" or ".msi" => new ProcessStartInfo(installer) { UseShellExecute = true },
                ".ps1" => new ProcessStartInfo("powershell.exe")
                {
                    Arguments = $"-NoProfile -ExecutionPolicy Bypass -NoExit -File {CmdQuote(installer)}",
                    UseShellExecute = true
                },
                _ => new ProcessStartInfo("cmd.exe") { Arguments = $"/k \"{CmdQuote(installer)}\"", UseShellExecute = true }
            };
            psi.WorkingDirectory = workingDir;
            return (Process.Start(psi), ext is ".exe" or ".msi" ? "The installer window is open." : "The installer is running in a terminal.");
        }

        var command =
            $"cd {ShellQuote(workingDir)} && bash {ShellQuote(installer)}; status=$?; echo; " +
            "echo \"Installer finished (exit code $status).\"; read -r -p \"Press Enter to close...\" _";
        return RunInTerminal(command);
    }

    private static (Process? Process, string Note) RunInTerminal(string shellCommand)
    {
        var terminals = new (string FileName, string[] Args)[]
        {
            ("konsole", new[] { "--nofork", "-e", "bash", "-lc", shellCommand }),
            ("gnome-terminal", new[] { "--wait", "--", "bash", "-lc", shellCommand }),
            ("xfce4-terminal", new[] { "--disable-server", "-x", "bash", "-lc", shellCommand }),
            ("alacritty", new[] { "-e", "bash", "-lc", shellCommand }),
            ("kitty", new[] { "bash", "-lc", shellCommand }),
            ("xterm", new[] { "-e", "bash", "-lc", shellCommand })
        };

        foreach (var (fileName, args) in terminals)
        {
            if (FindExecutable(fileName) is null)
                continue;

            var psi = new ProcessStartInfo(fileName) { UseShellExecute = false };
            foreach (var arg in args)
                psi.ArgumentList.Add(arg);
            return (Process.Start(psi), $"The installer is running in {fileName}.");
        }

        throw new InvalidOperationException("No terminal emulator was found (tried konsole, gnome-terminal, xfce4-terminal, alacritty, kitty, xterm).");
    }

    private static string? FindExecutable(string name)
    {
        var path = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(path))
            return null;

        foreach (var dir in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(dir, name);
            if (File.Exists(candidate))
                return candidate;
        }

        return null;
    }

    private static string CmdQuote(string value) => $"\"{value.Replace("\"", "\\\"")}\"";

    // Single quotes: bash expands nothing inside them. File names come from mod archives, so they're untrusted.
    private static string ShellQuote(string value) => "'" + value.Replace("'", "'\\''") + "'";
}
