using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Gta6ModManager.Core.Models;
using Gta6ModManager.Core.Services;

namespace Gta6ModManager.App.ViewModels;

// InstalledFileName is a path relative to the destination folder, e.g. "MyMod/config/settings.ini".
public sealed record InstallSelection(string SourcePath, string InstalledFileName, ModLocation Location);

// What the install dialog returns: the files, grouped as one mod, and where they go.
public sealed record InstallRequest(string Name, ModLocation Location, IReadOnlyList<InstallSelection> Files);

// One file or folder in the install dialog's explorer tree.
// Folder checkboxes cascade to their children; a folder shows indeterminate when its children are mixed.
// Every row can be renamed; a renamed folder renames the path of everything inside it.
public sealed partial class InstallFileItemViewModel : ObservableObject
{
    private bool _syncing;

    private InstallFileItemViewModel(string path, bool isFolder, InstallFileItemViewModel? parent, ModLocation location, bool isDestinationRoot)
    {
        Path = path;
        IsFolder = isFolder;
        Parent = parent;
        _location = location;
        IsDestinationRoot = isDestinationRoot;
        OriginalName = System.IO.Path.GetFileName(path.TrimEnd(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar));
        _renameText = OriginalName;
        _committedName = OriginalName;

        if (!isFolder)
            IsDll = System.IO.Path.GetExtension(path).Equals(".dll", StringComparison.OrdinalIgnoreCase);
    }

    public static InstallFileItemViewModel Create(string path, ModLocation location, ModFileKind fileKind, InstallFileItemViewModel? parent = null)
    {
        var item = CreateTree(path, parent, parent?.Location ?? location);
        item.ApplyLocation(fileKind);
        return item;
    }

    private static InstallFileItemViewModel CreateTree(string path, InstallFileItemViewModel? parent, ModLocation location)
    {
        if (!Directory.Exists(path))
            return new InstallFileItemViewModel(path, isFolder: false, parent, location, isDestinationRoot: false);

        // Only a mods/, plugins/ or scripts/ folder at the top of the download mirrors the runner's own
        // folders. Deeper ones (e.g. Menyoo's menyooStuff/scripts/) belong to the mod and keep their path.
        var detectedLocation = location;
        var isDestinationRoot = parent is null && TryGetDestinationLocation(path, out detectedLocation);
        var folderLocation = isDestinationRoot ? detectedLocation : location;
        var folder = new InstallFileItemViewModel(path, isFolder: true, parent, folderLocation, isDestinationRoot);
        var children = Directory.EnumerateDirectories(path)
            .Where(d => !string.Equals(System.IO.Path.GetFileName(d), "__MACOSX", StringComparison.OrdinalIgnoreCase))
            .OrderBy(d => d, StringComparer.OrdinalIgnoreCase)
            .Concat(Directory.EnumerateFiles(path).OrderBy(f => f, StringComparer.OrdinalIgnoreCase));

        foreach (var child in children)
            folder.Children.Add(CreateTree(child, folder, folderLocation));

        return folder;
    }

    public static bool TryGetDestinationLocation(string path, out ModLocation location)
    {
        var name = System.IO.Path.GetFileName(path.TrimEnd(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar));
        if (string.Equals(name, "plugins", StringComparison.OrdinalIgnoreCase))
        {
            location = ModLocation.Plugins;
            return true;
        }

        if (string.Equals(name, "scripts", StringComparison.OrdinalIgnoreCase))
        {
            location = ModLocation.Scripts;
            return true;
        }

        if (string.Equals(name, "mods", StringComparison.OrdinalIgnoreCase))
        {
            location = ModLocation.Mods;
            return true;
        }

        location = default;
        return false;
    }

    public string Path { get; }
    private ModLocation _location;
    public static IReadOnlyList<ModLocation> AllLocations { get; } = [ModLocation.Mods, ModLocation.Plugins, ModLocation.Scripts];

    // A file's destination folder; setting a folder sets every file inside it.
    public ModLocation Location
    {
        get => _location;
        set
        {
            foreach (var file in Files)
                file.SetOwnLocation(value);
            if (IsFolder) SetOwnLocation(value);
        }
    }

    private void SetOwnLocation(ModLocation value)
    {
        if (_location == value) return;
        _location = value;
        OnPropertyChanged(nameof(Location));
        OnPropertyChanged(nameof(LocationLabel));
    }
    public string LocationLabel => ModManager.LocationFolderName(Location);
    public string OriginalName { get; }
    public bool IsFolder { get; }
    public bool IsDestinationRoot { get; }
    public bool IsFile => !IsFolder;
    public bool IsDll { get; }
    public InstallFileItemViewModel? Parent { get; }
    public ObservableCollection<InstallFileItemViewModel> Children { get; } = new();

    [ObservableProperty]
    private bool? _isChecked;

    [ObservableProperty]
    private bool _isExpanded;

    // Hidden by the dialog's search when neither it nor anything inside it matches.
    [ObservableProperty]
    private bool _isVisible = true;

    // The name being typed while renaming; CommittedName is what the row installs as.
    [ObservableProperty]
    private string _renameText;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotRenaming))]
    private bool _isRenaming;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayName))]
    [NotifyPropertyChangedFor(nameof(IsRenamed))]
    private string _committedName;

    public bool IsNotRenaming => !IsRenaming;
    public bool IsRenamed => !string.Equals(CommittedName, OriginalName, StringComparison.Ordinal);
    public string DisplayName => CommittedName;

    // Only shown after a rename (of this row or a folder above it): where it will now install.
    public bool HasDetail => !string.Equals(RelativePath, OriginalRelativePath, StringComparison.Ordinal);
    public string DetailText => HasDetail ? $"installs as {RelativePath}" : string.Empty;

    // The path this row installs to inside the destination folder, using every renamed ancestor.
    public string RelativePath => Parent is null || Parent.IsDestinationRoot ? CommittedName : $"{Parent.RelativePath}/{CommittedName}";
    private string OriginalRelativePath => Parent is null ? OriginalName : $"{Parent.OriginalRelativePath}/{OriginalName}";

    public IEnumerable<InstallFileItemViewModel> Files =>
        IsFolder ? Children.SelectMany(c => c.Files) : new[] { this };

    public IEnumerable<InstallFileItemViewModel> SelfAndDescendants =>
        new[] { this }.Concat(Children.SelectMany(c => c.SelfAndDescendants));

    // Default ticks: only files inside a mods/, plugins/ or scripts/ folder of the download (see
    // SetDestinationRootSelection); everything else starts unticked.
    public void ApplyLocation(ModFileKind fileKind)
    {
        if (IsFolder)
        {
            foreach (var child in Children)
                child.ApplyLocation(fileKind);
            if (IsDestinationRoot)
                SetDestinationRootSelection();
            else
                SyncFromChildrenLocal();
            return;
        }

        _syncing = true;
        IsChecked = false;
        _syncing = false;
    }

    // Never ticked by default, wherever they are: readmes, licences and notes, and the mod's own
    // install/update/deploy scripts (run by hand, not loaded by the game).
    private static bool IsDocumentFile(string path) =>
        System.IO.Path.GetExtension(path).ToLowerInvariant() is
            ".md" or ".markdown" or ".txt" or ".sh" or ".ps1" or ".cmd" or ".bat" or ".command";

    private void SetDestinationRootSelection()
    {
        if (IsFolder)
        {
            foreach (var child in Children)
                child.SetDestinationRootSelection();
            SyncFromChildrenLocal();
            return;
        }

        // Inside a mods/, plugins/ or scripts/ folder everything belongs to the mod (its .dll/.asi,
        // config .ini, fonts, data), except documentation.
        _syncing = true;
        IsChecked = !IsDocumentFile(Path);
        _syncing = false;
    }

    public void BeginRename()
    {
        RenameText = CommittedName;
        IsRenaming = true;
    }

    public void CancelRename()
    {
        RenameText = CommittedName;
        IsRenaming = false;
    }

    // Returns an error message, or null when the new name was taken.
    public string? CommitRename()
    {
        var name = (RenameText ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(name))
            name = OriginalName;

        if (!Gta6ModManager.Core.Infrastructure.PathGuard.IsPlainName(name) || name.Contains('/') || name.Contains('\\'))
            return $"'{name}' isn't a valid {(IsFolder ? "folder" : "file")} name.";

        // A renamed .dll stays a .dll, or the runner won't load it.
        if (IsDll && !name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
            name += ".dll";

        if (Parent is not null && Parent.Children.Any(c => !ReferenceEquals(c, this) &&
                                                          string.Equals(c.CommittedName, name, StringComparison.OrdinalIgnoreCase)))
        {
            return $"'{name}' is already used by another item in this folder.";
        }

        CommittedName = name;
        RenameText = name;
        IsRenaming = false;
        RefreshDetails();
        return null;
    }

    // Detail lines show the full install path, which changes for every descendant of a renamed folder.
    private void RefreshDetails()
    {
        foreach (var item in SelfAndDescendants)
        {
            item.OnPropertyChanged(nameof(DetailText));
            item.OnPropertyChanged(nameof(HasDetail));
        }
    }

    partial void OnIsCheckedChanged(bool? value)
    {
        if (_syncing)
            return;

        if (IsFolder)
        {
            var state = value == true;
            foreach (var child in Children)
                child.SetCheckedFromParent(state);
        }

        Parent?.SyncFromChildren();
    }

    // Visible folder contents, skipping macOS archive junk.
    public static IEnumerable<string> ListChildren(string directory) =>
        Directory.EnumerateFileSystemEntries(directory)
            .Where(e => !string.Equals(System.IO.Path.GetFileName(e), "__MACOSX", StringComparison.OrdinalIgnoreCase));

    public void SetChecked(bool value)
    {
        // Goes through OnIsCheckedChanged so folders cascade and parents update.
        IsChecked = value;
    }

    // Search: shows rows whose name (original or new) contains the text, and the folders leading to them.
    // Returns whether this row is visible.
    public bool ApplyFilter(string search)
    {
        var matchesSelf = search.Length == 0 ||
                          OriginalName.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                          CommittedName.Contains(search, StringComparison.OrdinalIgnoreCase);

        var anyChild = false;
        foreach (var child in Children)
            anyChild |= child.ApplyFilter(matchesSelf ? string.Empty : search); // a matching folder shows all of itself

        IsVisible = matchesSelf || anyChild;
        if (IsFolder && search.Length > 0 && anyChild)
            IsExpanded = true;
        return IsVisible;
    }

    private void SetCheckedFromParent(bool value)
    {
        _syncing = true;
        IsChecked = value;
        _syncing = false;

        foreach (var child in Children)
            child.SetCheckedFromParent(value);
    }

    private void SyncFromChildren()
    {
        SyncFromChildrenLocal();
        Parent?.SyncFromChildren();
    }

    private void SyncFromChildrenLocal()
    {
        if (!IsFolder)
            return;

        bool? state;
        if (Children.Count == 0)
            state = false;
        else if (Children.All(c => c.IsChecked == true))
            state = true;
        else if (Children.All(c => c.IsChecked == false))
            state = false;
        else
            state = null;

        _syncing = true;
        IsChecked = state;
        _syncing = false;
    }
}
