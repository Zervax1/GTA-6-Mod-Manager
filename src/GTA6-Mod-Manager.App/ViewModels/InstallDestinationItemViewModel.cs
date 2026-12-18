using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Gta6ModManager.Core.Models;

namespace Gta6ModManager.App.ViewModels;

public sealed record InstallDestinationOption(ModLocation Location, string Label);

// One row in Choose Install Folders: a file, or a folder of its installed path. Folders start
// collapsed; choosing a folder's destination sets everything inside it, and a folder whose contents
// go to different places shows no choice ("Mixed"). Any row can be renamed (double-click or F2); a
// renamed folder changes the installed path of everything inside it.
public sealed partial class InstallDestinationItemViewModel : ObservableObject
{
    private bool _syncing;

    private InstallDestinationItemViewModel(string name, InstallSelection? selection, InstallDestinationItemViewModel? parent,
        IReadOnlyList<InstallDestinationOption> destinations)
    {
        _name = name;
        _renameText = name;
        Selection = selection;
        Parent = parent;
        Destinations = destinations;
        if (selection is not null)
            _selectedDestination = destinations.First(option => option.Location == selection.Location);
    }

    [ObservableProperty]
    private string _name;

    // The name being typed while renaming.
    [ObservableProperty]
    private string _renameText;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotRenaming))]
    private bool _isRenaming;

    public bool IsNotRenaming => !IsRenaming;

    public InstallSelection? Selection { get; }
    public InstallDestinationItemViewModel? Parent { get; }
    public IReadOnlyList<InstallDestinationOption> Destinations { get; }
    public ObservableCollection<InstallDestinationItemViewModel> Children { get; } = new();

    public bool IsFolder => Selection is null;
    public bool IsFile => !IsFolder;
    // The path this row installs to, using every (renamed) folder above it.
    public string FullPath => Parent is null ? Name : $"{Parent.FullPath}/{Name}";

    // The rows beside this one: its folder's contents, or the top level.
    private IList<InstallDestinationItemViewModel> _siblings = new List<InstallDestinationItemViewModel>();

    public void BeginRename()
    {
        RenameText = Name;
        IsRenaming = true;
    }

    public void CancelRename()
    {
        RenameText = Name;
        IsRenaming = false;
    }

    // Returns an error message, or null when the new name was taken.
    public string? CommitRename()
    {
        var name = (RenameText ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(name))
            name = Name;

        if (!Gta6ModManager.Core.Infrastructure.PathGuard.IsPlainName(name) || name.Contains('/') || name.Contains('\\'))
            return $"'{name}' isn't a valid {(IsFolder ? "folder" : "file")} name.";

        // A renamed .dll stays a .dll, or the runner won't load it.
        if (IsFile && Name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) && !name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
            name += ".dll";

        // A file and a folder can't share a name either.
        if (_siblings.Any(s => !ReferenceEquals(s, this) && string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            return $"'{name}' is already used by another item in this folder.";
        }

        Name = name;
        RenameText = name;
        IsRenaming = false;
        foreach (var item in SelfAndDescendants)
            item.OnPropertyChanged(nameof(FullPath));
        return null;
    }

    public IEnumerable<InstallDestinationItemViewModel> SelfAndDescendants =>
        new[] { this }.Concat(Children.SelectMany(c => c.SelfAndDescendants));

    [ObservableProperty]
    private InstallDestinationOption? _selectedDestination;

    public IEnumerable<InstallDestinationItemViewModel> Files =>
        IsFolder ? Children.SelectMany(c => c.Files) : new[] { this };

    // Builds the tree from the installed paths ("MyMod/cfg/x.ini" becomes MyMod > cfg > x.ini).
    public static IReadOnlyList<InstallDestinationItemViewModel> BuildTree(
        IEnumerable<InstallSelection> files, IReadOnlyList<InstallDestinationOption> destinations)
    {
        var roots = new List<InstallDestinationItemViewModel>();
        foreach (var file in files)
        {
            var parts = file.InstalledFileName.Split('/');
            InstallDestinationItemViewModel? parent = null;
            var siblings = roots;
            for (var i = 0; i < parts.Length - 1; i++)
            {
                var folder = siblings.FirstOrDefault(n => n.IsFolder && string.Equals(n.Name, parts[i], StringComparison.OrdinalIgnoreCase));
                if (folder is null)
                {
                    folder = new InstallDestinationItemViewModel(parts[i], null, parent, destinations);
                    if (parent is null) roots.Add(folder); else parent.Children.Add(folder);
                }

                parent = folder;
                siblings = folder.Children.ToList();
            }

            var leaf = new InstallDestinationItemViewModel(parts[^1], file, parent, destinations);
            if (parent is null) roots.Add(leaf); else parent.Children.Add(leaf);
        }

        foreach (var root in roots)
            root.SortAndSync();
        var sortedRoots = roots.OrderBy(n => n.IsFile).ThenBy(n => n.Name, StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var root in sortedRoots)
            root._siblings = sortedRoots;
        return sortedRoots;
    }

    private void SortAndSync()
    {
        if (!IsFolder)
            return;

        var sorted = Children.OrderBy(n => n.IsFile).ThenBy(n => n.Name, StringComparer.OrdinalIgnoreCase).ToList();
        Children.Clear();
        foreach (var child in sorted)
        {
            Children.Add(child);
            child._siblings = Children;
            child.SortAndSync();
        }

        SyncFromChildren(recurseUp: false);
    }

    partial void OnSelectedDestinationChanged(InstallDestinationOption? value)
    {
        if (_syncing)
            return;

        // A folder's choice applies to everything inside it.
        if (IsFolder && value is not null)
        {
            foreach (var child in Children)
                child.SetFromParent(value);
        }

        Parent?.SyncFromChildren(recurseUp: true);
    }

    private void SetFromParent(InstallDestinationOption value)
    {
        _syncing = true;
        SelectedDestination = value;
        _syncing = false;
        foreach (var child in Children)
            child.SetFromParent(value);
    }

    private void SyncFromChildren(bool recurseUp)
    {
        var choices = Children.Select(c => c.SelectedDestination).Distinct().ToList();
        _syncing = true;
        SelectedDestination = choices.Count == 1 ? choices[0] : null;
        _syncing = false;
        if (recurseUp)
            Parent?.SyncFromChildren(recurseUp: true);
    }
}
