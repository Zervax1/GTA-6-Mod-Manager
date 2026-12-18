using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Gta6ModManager.Core.Models;
using Gta6ModManager.Core.Services;

namespace Gta6ModManager.App.ViewModels;

// A file that belongs to a mod, shown when its folder row is expanded.
public sealed record ModFileItemViewModel(string Name, string InstalledPath, string SizeText, bool IsInstalled, bool IsMissing,
    string? ModId = null, ModLocation Location = ModLocation.Mods, bool CanEdit = false)
{
    public bool IsNotInstalled => !IsInstalled;
}

// One mod in the library list, shown as a folder that expands to the files installed with it.
public partial class ModItemViewModel : ObservableObject, IEntranceKey
{
    // A mod can contribute files to several tabs. Each tab gets its own first entrance.
    public string EntranceKey { get; }

    public ModItemViewModel(ModEntry entry, string? targetDirectory, bool isExpanded, ModLocation selectedLocation, Func<ModLocation, string?>? directoryFor = null)
    {
        ManagedByInstaller = entry.ManagedByInstaller;
        CanRollback = entry.PreviousVersion != null;
        Id = entry.Id;
        EntranceKey = $"ModItem:{selectedLocation}:{Id}";
        Name = entry.Name;
        Location = entry.Location;
        Type = ModClassifier.DisplayName(entry.Type);
        Enabled = entry.Enabled;
        Notes = entry.Notes;
        RepoHost = entry.RepoHost;
        GitHubOwner = entry.GitHubOwner;
        GitHubRepo = entry.GitHubRepo;
        DownloadedTag = entry.DownloadedTag;
        LatestTag = entry.LatestTag;
        LatestReleaseUrl = entry.LatestReleaseUrl;
        LastCheckedText = entry.LastCheckedAt?.LocalDateTime.ToString("MMM d, yyyy HH:mm") ?? "Never";
        UpdatedText = entry.LastUpdatedAt.LocalDateTime.ToString("MMM d, yyyy");
        UpdatedTip = entry.UpdatedAt is { } updated
            ? $"Updated {updated.LocalDateTime:MMM d, yyyy HH:mm}"
            : $"Added {entry.AddedAt.LocalDateTime:MMM d, yyyy HH:mm}";
        UpdateStatus = entry.UpdateStatus;
        _isPinned = entry.VersionPinned;
        NoRepository = entry.NoRepository;
        _isExpanded = isExpanded;

        // The file list checks every file on disk, so it's built the first time the row is expanded, not with the row:
        // a mod with thousands of files made every refresh and toggle slow.
        _files = new Lazy<IReadOnlyList<ModFileItemViewModel>>(() => BuildFiles(entry, targetDirectory, selectedLocation, directoryFor));
        // The summary ("12 files", or the one file's name) only needs the names, which cost nothing.
        var names = entry.ManagedByInstaller
            ? entry.InstallerFiles.Select(key => (Key: key, Parsed: ModManager.ParseIndexKey(key)))
                .Where(k => k.Parsed.Location == selectedLocation)
                .Select(k => k.Parsed.Location == ModLocation.Mods ? k.Parsed.FileName : k.Key)
            : entry.Files.Where(f => ModManager.FileLocation(entry, f) == selectedLocation).Select(f => f.InstalledName);
        var nameList = names.ToList();
        _fileCount = nameList.Count;
        _firstFileName = nameList.FirstOrDefault();
    }

    private readonly Lazy<IReadOnlyList<ModFileItemViewModel>> _files;
    private readonly int _fileCount;
    private readonly string? _firstFileName;

    private static IReadOnlyList<ModFileItemViewModel> BuildFiles(ModEntry entry, string? targetDirectory, ModLocation selectedLocation,
        Func<ModLocation, string?>? directoryFor)
    {
        // Installer-managed mods have no stored copies: list what their installer put in place.
        if (entry.ManagedByInstaller)
        {
            return entry.InstallerFiles.Where(key => ModManager.ParseIndexKey(key).Location == selectedLocation).Select(key =>
            {
                var (location, fileName) = ModManager.ParseIndexKey(key);
                var dir = directoryFor?.Invoke(location);
                var path = dir is null ? key : Path.Combine(dir, fileName);
                var info = new FileInfo(path);
                var label = location == ModLocation.Mods ? fileName : key;
                return new ModFileItemViewModel(label, path, info.Exists ? FormatSize(info.Length) : "missing", info.Exists, false);
            }).ToList();
        }

        return entry.Files.Where(f => ModManager.FileLocation(entry, f) == selectedLocation).Select(f =>
        {
            var fileLocation = ModManager.FileLocation(entry, f);
            var fileDirectory = directoryFor?.Invoke(fileLocation) ?? targetDirectory;
            var installedPath = fileDirectory is null ? f.InstalledName : Path.Combine(fileDirectory, f.InstalledName);
            var stored = new FileInfo(f.StoredPath);
            return new ModFileItemViewModel(
                f.InstalledName,
                installedPath,
                stored.Exists ? FormatSize(stored.Length) : "missing",
                fileDirectory is not null && File.Exists(installedPath),
                !stored.Exists,
                entry.Id,
                fileLocation,
                !entry.ManagedByInstaller && stored.Exists && ModManager.IsEditableConfig(f.InstalledName));
        }).ToList();
    }

    public string Id { get; }
    public string Name { get; }
    public ModLocation Location { get; }
    public string Type { get; }
    public string? Notes { get; }
    public string? RepoHost { get; }
    public string? GitHubOwner { get; }
    public string? GitHubRepo { get; }
    public string? LatestReleaseUrl { get; }
    public string UpdatedText { get; }
    public string UpdatedTip { get; }
    public bool NoRepository { get; }
    public IReadOnlyList<ModFileItemViewModel> Files => _files.Value;

    // What the row's file list shows: nothing until the row is expanded.
    public IReadOnlyList<ModFileItemViewModel>? VisibleFiles => IsExpanded ? Files : null;

    public bool ManagedByInstaller { get; }
    public bool CanRollback { get; }
    public bool CanToggle => !ManagedByInstaller;

    public string FilesSummary => ManagedByInstaller && _fileCount == 0 ? "installed by its installer" : _fileCount == 1 ? _firstFileName! : $"{_fileCount} files";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowInstallerNote))]
    [NotifyPropertyChangedFor(nameof(VisibleFiles))]
    private bool _isExpanded;

    public bool ShowInstallerNote => IsExpanded && ManagedByInstaller;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    [NotifyPropertyChangedFor(nameof(ToggleLabel))]
    [NotifyPropertyChangedFor(nameof(ToggleTip))]
    [NotifyPropertyChangedFor(nameof(IsDisabled))]
    private bool _enabled;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VersionText))]
    [NotifyPropertyChangedFor(nameof(HasVersion))]
    [NotifyPropertyChangedFor(nameof(HasNoVersion))]
    private string? _downloadedTag;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UpdateTip))]
    private string? _latestTag;

    [ObservableProperty]
    private string? _lastCheckedText;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUpdate))]
    [NotifyPropertyChangedFor(nameof(ShowCheckButton))]
    [NotifyPropertyChangedFor(nameof(IsUpToDate))]
    [NotifyPropertyChangedFor(nameof(HasCheckError))]
    [NotifyPropertyChangedFor(nameof(UpdateStatusText))]
    [NotifyPropertyChangedFor(nameof(IsStatusNeutral))]
    [NotifyPropertyChangedFor(nameof(StatusCellText))]
    private GitHubUpdateStatus _updateStatus;

    // Pinned mods stay on their version: no update arrow, no "update available", skipped by update checks.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUpdate))]
    [NotifyPropertyChangedFor(nameof(ShowCheckButton))]
    [NotifyPropertyChangedFor(nameof(UpdateStatusText))]
    [NotifyPropertyChangedFor(nameof(IsStatusNeutral))]
    [NotifyPropertyChangedFor(nameof(PinTip))]
    [NotifyPropertyChangedFor(nameof(IsUpToDate))]
    [NotifyPropertyChangedFor(nameof(HasCheckError))]
    [NotifyPropertyChangedFor(nameof(PinLabel))]
    [NotifyPropertyChangedFor(nameof(StatusCellText))]
    private bool _isPinned;

    public bool CanPin => HasGitHubLink && HasVersion;
    public string PinLabel => IsPinned ? "Unpin version" : "Pin version";
    public string PinTip => IsPinned ? "Pinned to this version. Click to allow updates again" : "Pin this version: skip update checks for this mod";

    public string StatusText => ManagedByInstaller ? "Installed" : Enabled ? "Enabled" : "Disabled";
    public bool IsDisabled => !Enabled;
    public string ToggleLabel => Enabled ? "Disable" : "Enable";
    public string UpdateTip => string.IsNullOrWhiteSpace(LatestTag) ? "Install the update" : $"Update to {LatestTag}";
    public string ToggleTip => ManagedByInstaller ? "Installed by its own installer" : Enabled ? "Untick to disable" : "Tick to enable";

    public bool HasGitHubLink => !string.IsNullOrWhiteSpace(GitHubOwner) && !string.IsNullOrWhiteSpace(GitHubRepo);
    public string GitHubLabel => HasGitHubLink ? RepoHosts.Label(RepoHost, GitHubOwner!, GitHubRepo!) : "No repository link";
    // The question mark beside the checkbox: no repository linked, and the user hasn't said it has none.
    public bool ShowUnlinkedIcon => !HasGitHubLink && !NoRepository;
    public string RepoHostButtonText => RepoHosts.DisplayName(RepoHost);
    public string VersionText => string.IsNullOrWhiteSpace(DownloadedTag) ? "" : DownloadedTag!;
    public bool HasVersion => !string.IsNullOrWhiteSpace(VersionText);

    public bool HasUpdate => !IsPinned && UpdateStatus == GitHubUpdateStatus.UpdateAvailable;
    // The row's check-for-updates button; the update arrow takes its place once there's an update.
    public bool ShowCheckButton => HasGitHubLink && !HasUpdate && !IsPinned;
    public bool IsUpToDate => !IsPinned && UpdateStatus == GitHubUpdateStatus.UpToDate;
    public bool HasCheckError => !IsPinned && UpdateStatus == GitHubUpdateStatus.Error;
    public bool IsStatusNeutral => IsPinned || (!HasUpdate && !IsUpToDate && !HasCheckError);
    // The table's Status column, which also covers mods with no repository.
    public string StatusCellText => HasGitHubLink ? UpdateStatusText : NoRepository ? "No repository" : "Not linked";
    public bool HasNoVersion => !HasVersion;
    public string UpdateStatusText => IsPinned ? "Pinned" : HasUpdate ? $"Update: {LatestTag}" : GitHubReleaseComparer.StatusText(UpdateStatus);

    // Shown instead of an icon: up to two letters from the name, in a colour that stays the same for that name.
    public string Initials => MakeInitials(Name);
    public IBrush InitialsBrush => BadgeBrushes[StableHash(Name) % BadgeBrushes.Length];

    private static readonly IBrush[] BadgeBrushes =
        new[] { "#E11D74", "#A21CAF", "#6D28D9", "#2563EB", "#0E7490", "#047857", "#B45309", "#C2410C" }
            .Select(c => (IBrush)new SolidColorBrush(Color.Parse(c)))
            .ToArray();

    // "Better Traffic" -> BT, "NativeTrainer" -> NT, "vise-menu" -> VM, "Speedo" -> SP.
    internal static string MakeInitials(string name)
    {
        var words = new List<string>();
        foreach (var part in name.Split(new[] { ' ', '-', '_', '.', '(', ')', '[', ']' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var start = 0;
            for (var i = 1; i < part.Length; i++)
            {
                if (char.IsUpper(part[i]) && char.IsLower(part[i - 1]))
                {
                    words.Add(part[start..i]);
                    start = i;
                }
            }
            words.Add(part[start..]);
        }

        words = words.Where(w => char.IsLetterOrDigit(w[0])).ToList();
        if (words.Count == 0)
            return "?";
        if (words.Count == 1)
        {
            var w = words[0];
            return (w.Length > 1 ? $"{w[0]}{w[1]}" : w).ToUpperInvariant();
        }

        return $"{words[0][0]}{words[1][0]}".ToUpperInvariant();
    }

    private static int StableHash(string value)
    {
        unchecked
        {
            var hash = 17;
            foreach (var c in value.ToLowerInvariant())
                hash = hash * 31 + c;
            return hash & int.MaxValue;
        }
    }

    private static string FormatSize(long bytes) => bytes switch
    {
        >= 1024 * 1024 => $"{bytes / 1024d / 1024d:0.0} MB",
        >= 1024 => $"{bytes / 1024d:0.0} KB",
        _ => $"{bytes} B"
    };
}
