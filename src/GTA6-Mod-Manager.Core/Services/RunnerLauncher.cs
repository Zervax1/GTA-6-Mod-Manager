using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using Gta6ModManager.Core.Models;

namespace Gta6ModManager.Core.Services;

// Starts a runner the way its settings say: on Windows the exe itself; on Linux a Proton runner's saved command, run by
// /bin/sh with the runner's environment lines exported first (so the quoting and $VARS the user typed work as in a shell).
// The game starts in the exe's folder and keeps running after the manager closes. RunnerSessions.Start is what Play
// calls: it adds the session's log file (and Proton's debug log, when the runner has it on) to what is built here.
public static partial class RunnerLauncher
{
    // Why the runner can't be started right now, or null when it can.
    public static string? Problem(ModRunner runnerEntry)
    {
        if (RunnerRequirements.ErrorText(runnerEntry) is { } missing)
            return missing;
        if (!File.Exists(runnerEntry.RunnerExePath))
            return $"The runner exe was not found: {runnerEntry.RunnerExePath}";
        if (UsesVodkaScript(runnerEntry) && VodkaLaunch.Build(runnerEntry, out var vodkaProblem) is null)
            return vodkaProblem;
        if (VodkaWindowsLaunch.Applies(runnerEntry) && VodkaWindowsLaunch.Problem(runnerEntry) is { } vodkaWindowsProblem)
            return vodkaWindowsProblem;
        if (!runnerEntry.UseLauncher && !runnerEntry.RunnerExeCustom && KnownRunners.Detect(runnerEntry) is { DirectProblem: { } direct } known
            && string.Equals(runnerEntry.RunnerExePath, known.GameExe, StringComparison.OrdinalIgnoreCase))
            return direct;
        return null;
    }

    // outputPath: on Linux, the file the game's output (stdout and stderr) is appended to. The shell opens it itself, so the
    // game never writes into a pipe the manager holds: closing the manager can't break it. On Windows a game has no
    // console output to capture.
    // protonLogDir: turns Proton's debug log on and writes it into that folder.
    // extraEnvironment: more variables for the game (larp's LARP_LOG_FILE). On Windows the exe is started directly, not
    // through the shell, so they can be passed; it still keeps running after the manager closes.
    // arguments: added after the exe (a known runner's game exe started directly). Under Proton only while the command is
    // still the plain one for the exe: a command the user wrote is theirs.
    public static ProcessStartInfo BuildStartInfo(ModRunner runnerEntry, string? outputPath = null, string? protonLogDir = null,
        IReadOnlyDictionary<string, string>? extraEnvironment = null, IReadOnlyList<string>? arguments = null)
    {
        var exe = runnerEntry.RunnerExePath!;
        var folder = Path.GetDirectoryName(exe) ?? Environment.CurrentDirectory;

        if (OperatingSystem.IsWindows())
        {
            // VODKA's executable started directly: the command its launcher would run (see VodkaWindowsLaunch).
            if (VodkaWindowsLaunch.Applies(runnerEntry))
                return FromVodkaPlan(VodkaWindowsLaunch.Build(runnerEntry), extraEnvironment);

            var direct = new ProcessStartInfo(exe) { WorkingDirectory = folder, UseShellExecute = false };
            foreach (var argument in arguments ?? [])
                direct.ArgumentList.Add(argument);
            foreach (var (key, value) in extraEnvironment ?? new Dictionary<string, string>())
                direct.Environment[key] = value;
            return direct;
        }

        var info = new ProcessStartInfo("/bin/sh") { WorkingDirectory = folder, UseShellExecute = false };
        info.ArgumentList.Add("-c");

        // A native Linux program (vodka-launcher) runs as it is: no Proton, and no Proton debug log.
        if (IsNativeExecutable(exe))
        {
            var native = ShellQuote(exe) + string.Concat((arguments ?? []).Select(a => " " + ShellQuote(a)));
            info.ArgumentList.Add(BuildScript(runnerEntry.ProtonEnvironment, native, outputPath, null, extraEnvironment));
            return info;
        }

        // VODKA's executable started directly: its own run.sh with the launcher's settings (see VodkaLaunch). The runner's
        // environment lines come after VODKA's, so a variable the user set wins.
        if (UsesVodkaScript(runnerEntry) && VodkaLaunch.Build(runnerEntry, out _) is { } vodka)
        {
            var environment = vodka.Environment + "\n" + (runnerEntry.ProtonEnvironment ?? string.Empty);
            info.ArgumentList.Add(BuildScript(environment, vodka.Command, outputPath, protonLogDir, extraEnvironment));
            return info;
        }

        var command = runnerEntry.ProtonCommand!;
        if (arguments is { Count: > 0 } && command.Trim() == DefaultProtonCommand(exe))
            command = command.Trim() + " " + string.Join(' ', arguments.Select(ShellQuote));
        info.ArgumentList.Add(BuildScript(runnerEntry.ProtonEnvironment, command, outputPath, protonLogDir, extraEnvironment));
        return info;
    }

    // A VODKA runner in Executable mode whose command is still the one the manager wrote: Play uses VODKA's run.sh.
    // A command the user wrote themselves is theirs and runs as it is.
    private static ProcessStartInfo FromVodkaPlan(VodkaWindowsLaunch.Plan plan, IReadOnlyDictionary<string, string>? extraEnvironment)
    {
        var info = new ProcessStartInfo(plan.Program) { WorkingDirectory = plan.WorkingDirectory, UseShellExecute = false };
        foreach (var argument in plan.Arguments)
            info.ArgumentList.Add(argument);
        foreach (var (key, value) in plan.Environment)
        {
            if (value is null)
                info.Environment.Remove(key);
            else
                info.Environment[key] = value;
        }
        foreach (var (key, value) in extraEnvironment ?? new Dictionary<string, string>())
            info.Environment[key] = value;
        return info;
    }

    public static bool UsesVodkaScript(ModRunner runnerEntry) =>
        VodkaLaunch.Applies(runnerEntry)
        && (string.IsNullOrWhiteSpace(runnerEntry.ProtonCommand) || runnerEntry.ProtonCommand.Trim() == DefaultProtonCommand(runnerEntry.RunnerExePath!));

    // A program this system runs itself, without Proton: an ELF executable, on Linux. A Windows exe never is.
    public static bool IsNativeExecutable(string? path)
    {
        if (OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return false;
        try
        {
            Span<byte> magic = stackalloc byte[4];
            using var stream = File.OpenRead(path);
            return stream.Read(magic) == 4 && magic[0] == 0x7F && magic[1] == (byte)'E' && magic[2] == (byte)'L' && magic[3] == (byte)'F';
        }
        catch
        {
            return false;
        }
    }

    // Whether the runner's own environment lines already set this variable (the user's value wins over ours).
    public static bool SetsVariable(string? environment, string key) =>
        (environment ?? string.Empty).Split('\n').Select(l => l.Trim()).Select(l => l.StartsWith("export ", StringComparison.Ordinal) ? l[7..].TrimStart() : l)
            .Any(l => l.StartsWith(key + "=", StringComparison.Ordinal));

    // "export KEY=VALUE" for every valid environment line (blank lines, comments and anything that isn't KEY=... are
    // skipped; a leading "export" is allowed), then the Proton log settings, the output redirect, and "exec <command>".
    public static string BuildScript(string? environment, string command, string? outputPath = null, string? protonLogDir = null,
        IReadOnlyDictionary<string, string>? extraEnvironment = null)
    {
        var script = new StringBuilder();
        foreach (var raw in (environment ?? string.Empty).Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith("export ", StringComparison.Ordinal))
                line = line[7..].TrimStart();
            if (EnvLine().IsMatch(line))
                script.Append("export ").Append(line).Append('\n');
        }

        foreach (var (key, value) in extraEnvironment ?? new Dictionary<string, string>())
            script.Append("export ").Append(key).Append('=').Append(ShellQuote(value)).Append('\n');
        if (protonLogDir is not null)
            script.Append("export PROTON_LOG=1\n").Append("export PROTON_LOG_DIR=").Append(ShellQuote(protonLogDir)).Append('\n');
        if (outputPath is not null)
            script.Append("exec >>").Append(ShellQuote(outputPath)).Append(" 2>&1\n");
        script.Append("exec ").Append(command.Trim());
        return script.ToString();
    }

    // The command the runner form writes for an exe: umu-launcher on it. PROTONPATH, GAMEID and the DLL override are in the
    // environment lines.
    public static string DefaultProtonCommand(string exe) => "umu-run \"" + exe.Replace("\"", "\\\"") + "\"";

    // Single quotes: nothing inside is expanded. A single quote itself closes, is escaped, and reopens.
    public static string ShellQuote(string value) => "'" + value.Replace("'", "'\\''") + "'";

    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]*=")]
    private static partial Regex EnvLine();
}
