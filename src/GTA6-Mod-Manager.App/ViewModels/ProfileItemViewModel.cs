using CommunityToolkit.Mvvm.ComponentModel;
using Gta6ModManager.Core.Models;

namespace Gta6ModManager.App.ViewModels;

public sealed partial class ProfileItemViewModel : ObservableObject, IEntranceKey
{
    string IEntranceKey.EntranceKey => "ProfileItem:" + Id;
    public ProfileItemViewModel(
        string id,
        string name,
        string? runnerDirectory,
        RunnerPlatform platform,
        ModFileKind fileKind,
        bool isActive,
        bool isCustom = false,
        string? errorText = null,
        bool isInstalled = true,
        RunnerDefinition? definition = null)
    {
        Id = id;
        Name = name;
        RunnerDirectory = runnerDirectory;
        Platform = platform;
        FileKind = fileKind;
        IsActive = isActive;
        IsCustom = isCustom;
        ErrorText = errorText;
        IsInstalled = isInstalled;
        Definition = definition;
    }

    public string Id { get; }
    public string Name { get; }
    public string? RunnerDirectory { get; }
    public RunnerPlatform Platform { get; }
    public ModFileKind FileKind { get; }
    // Added by the user (can be deleted), as opposed to the runner that was there from the start.
    public bool IsCustom { get; }

    // A known runner from the catalog that isn't installed/set up on this machine yet.
    public bool IsInstalled { get; }
    public bool IsNotInstalled => !IsInstalled;
    public RunnerDefinition? Definition { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowSelect))]
    private bool _isActive;

    public bool ShowSelect => !IsActive && IsInstalled;

    // What is missing from this runner ("Missing: Path to runner exe"), or null when it is set up (see RunnerRequirements).
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasErrors))]
    private string? _errorText;

    public bool HasErrors => !string.IsNullOrEmpty(ErrorText);

    // Shown on the profile's chip.
    public string Initial => string.IsNullOrWhiteSpace(Name) ? "?" : Name.Trim()[..1].ToUpperInvariant();

    public string DisplayName
    {
        get
        {
            if (!IsInstalled)
                return $"{Name} (not installed)";
            if (string.IsNullOrWhiteSpace(RunnerDirectory))
                return $"{Name} (no runner yet)";

            var folder = Path.GetFileName(RunnerDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            return string.IsNullOrWhiteSpace(folder) ? Name : $"{Name} — {folder}";
        }
    }
}
