using System.Diagnostics;
using System.Text.Json;
using Gta6ModManager.Core.Models;

namespace Gta6ModManager.Core.Services;

// Starting VODKA's executable directly on Windows, without opening its launcher. vodka.exe needs the game, the
// "run ... --execute" arguments and the launcher's settings as LARP_* variables, so the launcher is asked for its own
// Play command: "vodka-launcher.exe --playtest-plan <settings folder>" prints the program, working folder, arguments and
// environment it would use (launcher/src-tauri/src/process/plan.rs, "localWarm"), and that is started as it is.
// The Linux counterpart, which goes through VODKA's run.sh, is VodkaLaunch.
public static class VodkaWindowsLaunch
{
    public sealed record Plan(
        string Program,
        string WorkingDirectory,
        IReadOnlyList<string> Arguments,
        IReadOnlyDictionary<string, string?> Environment);   // a null value removes the variable

    private static readonly TimeSpan PlanTimeout = TimeSpan.FromSeconds(30);

    // A VODKA runner on Windows that starts vodka.exe itself rather than its launcher.
    public static bool Applies(ModRunner runner) =>
        OperatingSystem.IsWindows()
        && !runner.UseLauncher
        && string.Equals(Path.GetFileName(runner.RunnerExePath), "vodka.exe", StringComparison.OrdinalIgnoreCase)
        && KnownRunners.Detect(runner) is { Id: "vodka" };

    // Where the launcher keeps launcher-config.json: beside it in portable mode, otherwise Tauri's app config folder,
    // %APPDATA%\app.skuza.vodka (launcher/src-tauri/src/platform/windows/paths.rs).
    public static string SettingsDirectory(string launcherDirectory)
    {
        if (File.Exists(Path.Combine(launcherDirectory, "launcher-config.json")) || File.Exists(Path.Combine(launcherDirectory, "vodka-portable.txt")))
            return launcherDirectory;
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "app.skuza.vodka");
    }

    // Why Play can't start vodka.exe yet, without running anything; null when it can try. Building the plan runs the
    // launcher, so that waits for Play.
    public static string? Problem(ModRunner runner)
    {
        if (Launcher(runner) is not { } launcher)
            return "VODKA's launcher (vodka-launcher.exe) wasn't found next to vodka.exe. It prepares the game's settings, so " +
                   "reinstall VODKA or switch Start with to Launcher.";
        var settings = Path.Combine(SettingsDirectory(Path.GetDirectoryName(launcher)!), "launcher-config.json");
        if (!File.Exists(settings))
            return "VODKA has no saved settings yet. Open VODKA's launcher once and choose the game folder, or switch Start with to Launcher.";
        return null;
    }

    // Asks the launcher for its Play command. Throws with the launcher's own message when it can't make one.
    public static Plan Build(ModRunner runner)
    {
        var launcher = Launcher(runner) ?? throw new InvalidOperationException(Problem(runner));
        var info = new ProcessStartInfo(launcher)
        {
            WorkingDirectory = Path.GetDirectoryName(launcher)!,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        info.ArgumentList.Add("--playtest-plan");
        info.ArgumentList.Add(SettingsDirectory(info.WorkingDirectory));

        using var process = Process.Start(info) ?? throw new InvalidOperationException("VODKA's launcher didn't start.");
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(PlanTimeout))
        {
            try { process.Kill(entireProcessTree: true); } catch { }
            throw new InvalidOperationException("VODKA's launcher took too long to prepare Play. Try starting it with Start with set to Launcher.");
        }

        if (process.ExitCode != 0)
        {
            var reason = error.Result.Trim();
            throw new InvalidOperationException("VODKA's launcher couldn't prepare Play" +
                (reason.Length > 0 ? $": {reason}" : $" (exit code {process.ExitCode}).") +
                " Open the launcher to check its settings, or switch Start with to Launcher.");
        }

        return Parse(output.Result);
    }

    // The "localWarm" command from the launcher's plan: Play with the shaders it has already prepared.
    internal static Plan Parse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var play = doc.RootElement.GetProperty("localWarm");
            var program = play.GetProperty("program").GetString();
            var cwd = play.GetProperty("cwd").GetString();
            if (string.IsNullOrWhiteSpace(program) || string.IsNullOrWhiteSpace(cwd))
                throw new InvalidOperationException("VODKA's launcher gave an empty Play command.");

            var arguments = play.GetProperty("args").EnumerateArray().Select(a => a.GetString() ?? string.Empty).ToList();
            var environment = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            if (play.TryGetProperty("env", out var env) && env.ValueKind == JsonValueKind.Object)
                foreach (var variable in env.EnumerateObject())
                    environment[variable.Name] = variable.Value.ValueKind == JsonValueKind.Null ? null : variable.Value.GetString();

            return new Plan(program, cwd, arguments, environment);
        }
        // JsonElement throws InvalidOperationException for a value of the wrong kind.
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            throw new InvalidOperationException($"VODKA's launcher gave a Play command this version can't read ({ex.Message}). Switch Start with to Launcher.", ex);
        }
    }

    private static string? Launcher(ModRunner runner) =>
        KnownRunners.Detect(runner) is { Id: "vodka", LauncherExe: { } launcher } && launcher.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? launcher
            : null;
}
