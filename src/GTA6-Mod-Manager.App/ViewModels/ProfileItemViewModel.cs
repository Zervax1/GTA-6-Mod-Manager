using CommunityToolkit.Mvvm.ComponentModel;
using Gta6ModManager.Core.Models;

namespace Gta6ModManager.App.ViewModels;

public sealed partial class ProfileItemViewModel : ObservableObject
{
    public ProfileItemViewModel(
        string id,
        string name,
        string? runnerDirectory,
        RunnerPlatform platform,
        ModFileKind fileKind,
        bool isActive)
    {
        Id = id;
        Name = name;
        RunnerDirectory = runnerDirectory;
        Platform = platform;
        FileKind = fileKind;
        IsActive = isActive;
    }

    public string Id { get; }
    public string Name { get; }
    public string? RunnerDirectory { get; }
    public RunnerPlatform Platform { get; }
    public ModFileKind FileKind { get; }

    [ObservableProperty]
    private bool _isActive;

    public string PlatformLabel => Platform switch
    {
        RunnerPlatform.LinuxProton => "Linux (Proton)",
        RunnerPlatform.LinuxNative => "Linux (native)",
        _ => "Windows"
    };

    // Shown on the profile's tile in the sidebar.
    public string Initial => string.IsNullOrWhiteSpace(Name) ? "?" : Name.Trim()[..1].ToUpperInvariant();

    public string FileKindLabel => FileKind == ModFileKind.Linux ? "Linux files" : "Windows files";

    public string DisplayName
    {
        get
        {
            if (string.IsNullOrWhiteSpace(RunnerDirectory))
                return $"{Name} (no runner yet)";

            var folder = Path.GetFileName(RunnerDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            return string.IsNullOrWhiteSpace(folder) ? Name : $"{Name} — {folder}";
        }
    }
}
