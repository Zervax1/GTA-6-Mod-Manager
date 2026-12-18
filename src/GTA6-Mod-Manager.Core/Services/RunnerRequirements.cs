using Gta6ModManager.Core.Models;

namespace Gta6ModManager.Core.Services;

// What a runner must have before it counts as set up. A runner that is missing any of these shows a red exclamation on its
// card and on the My Mods title. Saving from the runner form is blocked while required fields are empty, so this only finds
// runners that predate a requirement. Add a line to MissingFields when a new field becomes required.
public static class RunnerRequirements
{
    public static IReadOnlyList<string> MissingFields(ModProfile profile)
    {
        var missing = new List<string>();
        if (string.IsNullOrWhiteSpace(profile.RunnerDirectory))
            missing.Add("Runner directory");
        if (string.IsNullOrWhiteSpace(profile.RunnerExePath))
            missing.Add("Path to runner exe");
        if (profile.Platform == RunnerPlatform.LinuxProton)
        {
            if (string.IsNullOrWhiteSpace(profile.ProtonPath))
                missing.Add("Proton version");
            if (string.IsNullOrWhiteSpace(profile.ProtonCommand))
                missing.Add("Proton command");
        }
        return missing;
    }

    // "Missing: Runner directory, Path to runner exe", or null when nothing is missing.
    public static string? ErrorText(ModProfile profile)
    {
        var missing = MissingFields(profile);
        return missing.Count == 0 ? null : "Missing: " + string.Join(", ", missing);
    }
}
