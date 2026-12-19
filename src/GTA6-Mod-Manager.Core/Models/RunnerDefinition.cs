namespace Gta6ModManager.Core.Models;

// Describes a runner the manager knows how to detect and/or install from a release repository.
// Authoritative definitions ship with the app; custom ones are stored in the user's app data.
public sealed class RunnerDefinition
{
    public required string Id { get; set; }
    public required string Name { get; set; }
    public required string GameExe { get; set; }
    public string? LauncherExe { get; set; }
    // A native Linux build of the launcher (vodka-launcher), used instead of LauncherExe on Linux when it's there.
    public string? LinuxLauncherExe { get; set; }

    // Where releases are published (used by the "install runner" flow).
    public string? RepoHost { get; set; }
    public string? RepoOwner { get; set; }
    public string? RepoName { get; set; }

    // True when this definition comes from the bundled authoritative list (read-only).
    public bool IsAuthoritative { get; set; }

    public bool HasRepo =>
        !string.IsNullOrWhiteSpace(RepoOwner) && !string.IsNullOrWhiteSpace(RepoName);

    public string? RepoKey => HasRepo
        ? Gta6ModManager.Core.Services.RepoHosts.Key(RepoHost, RepoOwner!, RepoName!)
        : null;
}
