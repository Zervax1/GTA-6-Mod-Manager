using Gta6ModManager.Core.Models;

namespace Gta6ModManager.Core.Services;

// What a runner must have before it counts as set up. A runner that is missing any of these shows a red exclamation on its
// card and on the My Mods title. Saving from the runner form is blocked while required fields are empty, so this only finds
// runners that predate a requirement. Add a line to MissingFields when a new field becomes required.
public static class RunnerRequirements
{
    public static IReadOnlyList<string> MissingFields(ModRunner runnerEntry)
    {
        var missing = new List<string>();
        if (string.IsNullOrWhiteSpace(runnerEntry.RunnerDirectory))
            missing.Add("Runner directory");
        if (string.IsNullOrWhiteSpace(runnerEntry.RunnerExePath))
            missing.Add("Path to runner exe");
        // A native Linux launcher runs without Proton, so it needs no Proton settings.
        if (runnerEntry.Platform == RunnerPlatform.LinuxProton && !RunnerLauncher.IsNativeExecutable(runnerEntry.RunnerExePath))
        {
            if (string.IsNullOrWhiteSpace(runnerEntry.ProtonPath))
                missing.Add("Proton version");
            if (string.IsNullOrWhiteSpace(runnerEntry.ProtonCommand) && !VodkaLaunch.Applies(runnerEntry))
                missing.Add("Proton command");
        }
        return missing;
    }

    // "Missing: Runner directory, Path to runner exe", or null when nothing is missing.
    public static string? ErrorText(ModRunner runnerEntry)
    {
        var missing = MissingFields(runnerEntry);
        return missing.Count == 0 ? null : "Missing: " + string.Join(", ", missing);
    }
}
