using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Gta6ModManager.Core.Models;
using Gta6ModManager.Core.Services;

namespace Gta6ModManager.App.ViewModels;

public sealed record InstallSelection(string SourcePath, string InstalledFileName);

// What the install dialog returns: the files, grouped as one mod, and where they go.
public sealed record InstallRequest(string Name, ModLocation Location, IReadOnlyList<InstallSelection> Files);

// One file or folder in the install dialog's explorer tree.
// Folder checkboxes cascade to their children; a folder shows indeterminate when its children are mixed.
public sealed partial class InstallFileItemViewModel : ObservableObject
{
    private bool _syncing;

    private InstallFileItemViewModel(string path, bool isFolder, InstallFileItemViewModel? parent, ModLocation location, ModFileKind fileKind)
    {
        Path = path;
        IsFolder = isFolder;
        Parent = parent;
        OriginalName = System.IO.Path.GetFileName(path.TrimEnd(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar));
        _renameText = OriginalName;

        if (isFolder)
        {
            IsDll = false;
            IsRecommended = false;
            return;
        }

        var extension = System.IO.Path.GetExtension(path);
        IsDll = extension.Equals(".dll", StringComparison.OrdinalIgnoreCase);
        IsRecommended = ModClassifier.IsRecommendedInstallFile(path, location, fileKind);
        SizeText = FormatSize(new FileInfo(path).Length);
        _isChecked = ModClassifier.IsDefaultInstallFile(path, location, fileKind);
    }

    public static InstallFileItemViewModel Create(string path, ModLocation location, ModFileKind fileKind, InstallFileItemViewModel? parent = null)
    {
        if (!Directory.Exists(path))
            return new InstallFileItemViewModel(path, isFolder: false, parent, location, fileKind);

        var folder = new InstallFileItemViewModel(path, isFolder: true, parent, location, fileKind);
        var children = Directory.EnumerateDirectories(path)
            .Where(d => !string.Equals(System.IO.Path.GetFileName(d), "__MACOSX", StringComparison.OrdinalIgnoreCase))
            .OrderBy(d => d, StringComparer.OrdinalIgnoreCase)
            .Concat(Directory.EnumerateFiles(path).OrderBy(f => f, StringComparer.OrdinalIgnoreCase));

        foreach (var child in children)
            folder.Children.Add(Create(child, location, fileKind, folder));

        folder.SyncFromChildren();
        return folder;
    }

    public string Path { get; }
    public string OriginalName { get; }
    public bool IsFolder { get; }
    public bool IsFile => !IsFolder;
    public bool IsDll { get; }
    public bool CanRename => IsDll;
    public bool IsRecommended { get; }
    public string SizeText { get; } = string.Empty;
    public InstallFileItemViewModel? Parent { get; }
    public ObservableCollection<InstallFileItemViewModel> Children { get; } = new();

    [ObservableProperty]
    private bool? _isChecked;

    [ObservableProperty]
    private bool _isExpanded = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DetailText))]
    private string _renameText;

    public string DetailText
    {
        get
        {
            if (IsFolder)
                return $"{Children.Count} item(s)";
            return IsDll && !string.Equals(RenameText, OriginalName, StringComparison.Ordinal)
                ? $"{SizeText}  ·  installs as {RenameText}"
                : SizeText;
        }
    }

    public IEnumerable<InstallFileItemViewModel> Files =>
        IsFolder ? Children.SelectMany(c => c.Files) : new[] { this };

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

        Parent?.SyncFromChildren();
    }

    private static string FormatSize(long bytes) => bytes switch
    {
        >= 1024 * 1024 => $"{bytes / 1024d / 1024d:0.0} MB",
        >= 1024 => $"{bytes / 1024d:0.0} KB",
        _ => $"{bytes} B"
    };
}
