using Gta6ModManager.App.Services;
using System.Collections.ObjectModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Gta6ModManager.App.ViewModels;
using Gta6ModManager.Core.Models;
using Gta6ModManager.Core.Services;

namespace Gta6ModManager.App;

public sealed record InstallFilesOptions(
    IReadOnlyList<string> Entries,   // files and/or folders to offer
    ModFileKind FileKind,
    ModLocation Location,            // default destination
    bool ViseInstalled,              // plugins/ and scripts/ are loaded by VISE
    string DefaultName,
    string? RepoUrl,                 // shown bottom-left so the user can read the mod's README
    bool IsUpdate,                   // updates keep the mod's name and destination
    ReadmeInstallSection? InstallNotes = null); // the README's install section, shown above the files

public partial class InstallFilesWindow : Window
{
    private readonly ObservableCollection<InstallFileItemViewModel> _roots = new();
    private readonly InstallFilesOptions _options;
    private ModLocation _location;

    public InstallFilesWindow() : this(new InstallFilesOptions(Array.Empty<string>(), ModFileKind.Windows, ModLocation.Mods, false, "", null, false))
    {
    }

    public InstallFilesWindow(InstallFilesOptions options)
    {
        InitializeComponent();
        _options = options;
        _location = options.Location;

        NameBox.Text = options.DefaultName;
        if (options.IsUpdate)
        {
            HeadingText.Text = "Choose files for this update";
            SubtitleText.Text = "The ticked files replace all of this mod's current files.";
            NamePanel.IsVisible = false;
            ConfirmButton.Content = "Update";
        }

        DestinationPanel.IsVisible = true;

        if (!string.IsNullOrWhiteSpace(options.RepoUrl))
        {
            RepoPanel.IsVisible = true;
            ToolTip.SetTip(RepoLinkButton, "Opens the repository in your browser");
        }

        if (options.InstallNotes is { } notes)
        {
            NotesExpander.IsVisible = true;
            NotesHeadingText.Text = notes.Heading;
            NotesText.Text = notes.Text;
        }

        FilesTree.ItemsSource = _roots;
        BuildTree();

        SearchBox.TextChanged += (_, _) => ApplySearch();

        // Type to search: typing anywhere outside a text field goes into the search box; Esc clears it.
        AddHandler(PointerPressedEvent, OnWindowPointerPressed, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        AddHandler(TextInputEvent, OnWindowTextInput, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        AddHandler(KeyDownEvent, OnWindowKeyDown, Avalonia.Interactivity.RoutingStrategies.Tunnel);
    }

    private void OnWindowPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Source is TextBox)
            return;

        FocusManager?.ClearFocus();
    }

    private void OnWindowTextInput(object? sender, TextInputEventArgs e)
    {
        // Spaces still tick the selected rows (see OnTreeKeyDown).
        if (e.Source is TextBox || string.IsNullOrWhiteSpace(e.Text) || e.Text.Any(char.IsControl))
            return;

        SearchBox.Text = (SearchBox.Text ?? string.Empty) + e.Text;
        SearchBox.Focus();
        SearchBox.CaretIndex = SearchBox.Text.Length;
        e.Handled = true;
    }

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && !string.IsNullOrEmpty(SearchBox.Text) && (e.Source == SearchBox || e.Source is not TextBox))
        {
            SearchBox.Text = string.Empty;
            e.Handled = true;
        }
        else if (e.Key == Key.F2 && e.Source is not TextBox && SelectedRows.Count == 1)
        {
            SelectedRows[0].BeginRename();
            e.Handled = true;
        }
    }

    private void ApplySearch()
    {
        var search = SearchBox.Text?.Trim() ?? string.Empty;
        foreach (var root in _roots)
            root.ApplyFilter(search);
        UpdateCount();
    }

    // Rename: the Rename button, F2 or double-clicking the name. Enter keeps the new name, Esc cancels.
    private void OnRenameClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: InstallFileItemViewModel item })
            item.BeginRename();
    }

    private void OnNameDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (sender is Control { DataContext: InstallFileItemViewModel item })
            item.BeginRename();
    }

    private void OnRenameBoxAttached(object? sender, Avalonia.VisualTreeAttachmentEventArgs e)
    {
        if (sender is TextBox box)
        {
            box.PropertyChanged += (_, args) =>
            {
                if (args.Property == IsVisibleProperty && box.IsVisible)
                {
                    box.Focus();
                    box.SelectAll();
                }
            };
        }
    }

    private void OnRenameKeyDown(object? sender, KeyEventArgs e)
    {
        if (sender is not TextBox { DataContext: InstallFileItemViewModel item })
            return;

        if (e.Key == Key.Enter)
        {
            CommitRename(item);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            item.CancelRename();
            e.Handled = true;
        }
    }

    private void OnRenameLostFocus(object? sender, RoutedEventArgs e)
    {
        if (sender is TextBox { DataContext: InstallFileItemViewModel { IsRenaming: true } item })
            CommitRename(item);
    }

    private bool CommitRename(InstallFileItemViewModel item)
    {
        var error = item.CommitRename();
        if (error is null)
        {
            ErrorText.IsVisible = false;
            return true;
        }

        ShowError(error);
        return false;
    }

    public InstallRequest? Result { get; private set; }

    // The top level shows what's inside the download or picked folder; the folder itself
    // (and any single wrapper folder an archive puts everything in) isn't shown.
    private static List<string> TopLevelEntries(IEnumerable<string> entries)
    {
        var top = new List<string>();
        foreach (var entry in entries)
        {
            if (Directory.Exists(entry))
                top.AddRange(InstallFileItemViewModel.ListChildren(entry));
            else if (File.Exists(entry))
                top.Add(entry);
        }

        while (top.Count == 1 && Directory.Exists(top[0]))
            top = InstallFileItemViewModel.ListChildren(top[0]).ToList();

        return top
            .OrderBy(e => Directory.Exists(e) ? 0 : 1)
            .ThenBy(e => Path.GetFileName(e), StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    // Built once; changing the destination only updates the rows (see OnDestinationClick).
    private void BuildTree()
    {
        _roots.Clear();
        foreach (var entry in TopLevelEntries(_options.Entries))
            _roots.Add(InstallFileItemViewModel.Create(entry, _location, _options.FileKind));

        UpdateDestinationUi();
    }

    private void UpdateDestinationUi()
    {
        var folder = ModManager.LocationFolderName(_location);
        RecommendText.Text =
            $"Each file shows its destination. Select files or folders, then choose a destination above to move them. Clear Keep folder structure to place files directly in {folder}/. " +
            "Rename anything with its Rename button, F2 or a double-click. Tip: Ctrl/Shift-click to select several rows, then tick one (or press Space) to tick them all." +
            (_location != ModLocation.Mods && !_options.ViseInstalled
                ? $" Note: VISE isn't installed in this runner, so files in {folder}/ won't load until it is."
                : string.Empty);

        UpdateCount();
    }

    private void OnDestinationClick(object? sender, RoutedEventArgs e)
    {
        var location = ReferenceEquals(sender, ModsDestButton)
            ? ModLocation.Mods
            : ReferenceEquals(sender, PluginsDestButton) ? ModLocation.Plugins : ModLocation.Scripts;
        var selected = SelectedRows;
        if (selected.Count == 0)
        {
            ShowError("Select one or more files or folders to move first.");
            return;
        }

        foreach (var item in selected)
            item.SetLocation(location, _options.FileKind);

        _location = location;
        UpdateDestinationUi();
        ErrorText.IsVisible = false;
    }

    private IEnumerable<InstallFileItemViewModel> AllFiles => _roots.SelectMany(r => r.Files);

    private void OnSelectAllClick(object? sender, RoutedEventArgs e) => SetAll(true);

    private void OnDeselectAllClick(object? sender, RoutedEventArgs e) => SetAll(false);

    // While searching, only the files that are shown change.
    private void SetAll(bool value)
    {
        if (string.IsNullOrWhiteSpace(SearchBox.Text))
        {
            foreach (var root in _roots)
                root.SetChecked(value);
        }
        else
        {
            foreach (var file in AllFiles.Where(f => f.IsVisible))
                file.SetChecked(value);
        }

        UpdateCount();
    }

    private IReadOnlyList<InstallFileItemViewModel> SelectedRows =>
        FilesTree.SelectedItems?.OfType<InstallFileItemViewModel>().ToList() ?? new List<InstallFileItemViewModel>();

    // Ticking one of several selected rows ticks (or unticks) all of them.
    private void OnItemCheckClick(object? sender, RoutedEventArgs e)
    {
        if (sender is CheckBox { DataContext: InstallFileItemViewModel item })
        {
            var selected = SelectedRows;
            if (selected.Count > 1 && selected.Contains(item))
            {
                var value = item.IsChecked == true;
                foreach (var row in selected)
                    row.SetChecked(value);
            }
        }

        UpdateCount();
    }

    // Space toggles every selected row.
    private void OnTreeKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Space || e.Source is TextBox) // a space typed while renaming stays a space
            return;

        var selected = SelectedRows;
        if (selected.Count == 0)
            return;

        var value = selected.Any(r => r.IsChecked != true);
        foreach (var row in selected)
            row.SetChecked(value);

        UpdateCount();
        e.Handled = true;
    }

    private void UpdateCount()
    {
        var files = AllFiles.ToList();
        var selected = files.Count(f => f.IsChecked == true);
        var shown = string.IsNullOrWhiteSpace(SearchBox?.Text) ? string.Empty : $"  ·  {files.Count(f => f.IsVisible)} shown";
        CountText.Text = $"{selected} of {files.Count} file(s) selected{shown}";
        ErrorText.IsVisible = false;
    }

    private void OnRepoLinkClick(object? sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_options.RepoUrl))
            return;

        ShellOpen.WebUrl(_options.RepoUrl + "#readme"); // the URL is visible in the dialog
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e)
    {
        Close(false);
    }

    private void OnConfirmClick(object? sender, RoutedEventArgs e)
    {
        var name = NameBox.Text?.Trim();
        if (!_options.IsUpdate && string.IsNullOrWhiteSpace(name))
        {
            ShowError("Enter a name for this mod.");
            return;
        }

        // A name still being edited counts.
        foreach (var editing in _roots.SelectMany(r => r.SelfAndDescendants).Where(r => r.IsRenaming).ToList())
        {
            if (!CommitRename(editing))
                return;
        }

        var selections = new List<InstallSelection>();
        foreach (var item in AllFiles.Where(i => i.IsChecked == true))
        {
            var installPath = KeepFolderStructureCheckBox.IsChecked == true ? item.RelativePath : item.CommittedName;
            var relativePath = Gta6ModManager.Core.Infrastructure.PathGuard.NormalizeRelative(installPath);
            if (relativePath is null)
            {
                ShowError($"'{installPath}' is not a valid file path.");
                return;
            }

            if (selections.Any(s => s.Location == item.Location &&
                                    string.Equals(s.InstalledFileName, relativePath, StringComparison.OrdinalIgnoreCase)))
            {
                ShowError($"Two selected files would be installed as '{relativePath}'. Deselect one or rename it.");
                return;
            }

            selections.Add(new InstallSelection(item.Path, relativePath, item.Location));
        }

        if (selections.Count == 0)
        {
            ShowError("Select at least one file to install.");
            return;
        }

        Result = new InstallRequest(name ?? string.Empty, _location, selections);
        Close(true);
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.IsVisible = true;
    }
}
