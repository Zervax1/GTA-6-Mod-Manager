using System.Collections.ObjectModel;
using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Gta6ModManager.App.Services;
using Gta6ModManager.App.ViewModels;
using Gta6ModManager.Core.Infrastructure;
using Gta6ModManager.Core.Models;
using Gta6ModManager.Core.Services;

namespace Gta6ModManager.App;

public sealed record InstallPreviewOptions(
    IReadOnlyList<string> Entries,   // files and/or folders to offer
    ModFileKind FileKind,
    ModLocation Location,            // default destination
    bool ViseInstalled,              // plugins/ and scripts/ are loaded by VISE
    string DefaultName,
    string? RepoUrl,                 // lets the user read the mod's README
    bool IsUpdate,                   // updates keep the mod's name
    string? Version,
    string? ActiveRunnerName,
    Func<IReadOnlyList<InstallSelection>, InstallPreview> Evaluate, // conflicts, same version, kept config files
    ReadmeInstallSection? InstallNotes = null,
    string? InstallerPath = null,    // an installer or update script in the files, offered instead of copying
    string? InstallerText = null,
    string? InstallerButton = null);

// The single review step before anything is written: what will be installed and where, with every
// decision (already installed, update, kept config files, conflicts, installer) shown up front.
public partial class InstallPreviewWindow : Window
{
    private readonly ObservableCollection<InstallFileItemViewModel> _roots = new();
    private readonly InstallPreviewOptions _options;
    private readonly ModLocation _location;
    private bool _refreshQueued;
    private bool _expandedForProblem;
    private bool _ready;

    public InstallPreviewWindow() : this(new InstallPreviewOptions(Array.Empty<string>(), ModFileKind.Windows, ModLocation.Mods,
        false, "", null, false, null, null, _ => new InstallPreview([], false, null, [])))
    {
    }

    public InstallPreviewWindow(InstallPreviewOptions options)
    {
        InitializeComponent();
        _options = options;
        _location = options.Location;

        NameBox.Text = options.DefaultName;
        var version = string.IsNullOrWhiteSpace(options.Version) ? null : options.Version.Trim();
        HeadingText.Text = options.IsUpdate ? $"Update {options.DefaultName}" : "Install mod";
        SubtitleText.Text = string.Join("  ·  ", new[]
        {
            options.IsUpdate ? null : options.DefaultName,
            version,
            options.ActiveRunnerName is { Length: > 0 } runnerEntry ? $"Runner: {runnerEntry}" : null
        }.Where(s => !string.IsNullOrWhiteSpace(s)));
        SubtitleText.IsVisible = SubtitleText.Text.Length > 0;

        if (options.IsUpdate)
        {
            NamePanel.IsVisible = false;
            ConfirmButton.Content = "Update";
        }

        if (!string.IsNullOrWhiteSpace(options.RepoUrl))
        {
            RepoLinkButton.IsVisible = true;
            ToolTip.SetTip(RepoLinkButton, "Opens the repository in your browser");
        }

        if (options.InstallNotes is { } notes)
        {
            NotesExpander.IsVisible = true;
            NotesHeadingText.Text = notes.Heading;
            NotesText.Text = notes.Text;
        }

        if (options.InstallerText is { Length: > 0 } installerText)
        {
            InstallerPanel.IsVisible = true;
            InstallerText.Text = installerText;
            InstallerButton.Content = options.InstallerButton ?? "Run installer";
            InstallerButton.IsVisible = options.InstallerPath is not null;
        }

        FilesTree.ItemsSource = _roots;
        BuildTree();

        // Straightforward mods (files inside mods/, plugins/ or scripts/) need no review; anything else opens it.
        ReviewExpander.IsExpanded = !AllFiles.Any(f => f.IsChecked == true) ||
            _roots.Count(r => r.IsFolder && !r.IsDestinationRoot) > 1;

        SearchBox.TextChanged += (_, _) => ApplySearch();
        NameBox.TextChanged += (_, _) => QueueRefresh();

        AddHandler(PointerPressedEvent, OnWindowPointerPressed, RoutingStrategies.Tunnel);
        AddHandler(TextInputEvent, OnWindowTextInput, RoutingStrategies.Tunnel);
        AddHandler(KeyDownEvent, OnWindowKeyDown, RoutingStrategies.Tunnel);

        _ready = true;
        Refresh();
    }

    public InstallRequest? Result { get; private set; }

    // Set when the user chose the installer instead of copying files.
    public string? InstallerToRun { get; private set; }

    private IEnumerable<InstallFileItemViewModel> AllFiles => _roots.SelectMany(r => r.Files);

    private IReadOnlyList<InstallFileItemViewModel> SelectedRows =>
        FilesTree.SelectedItems?.OfType<InstallFileItemViewModel>().ToList() ?? new List<InstallFileItemViewModel>();

    private void OnWindowPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Source is not TextBox)
            FocusManager?.ClearFocus();
    }

    // Type to search while the review is open: typing outside a text field goes into the search box.
    private void OnWindowTextInput(object? sender, TextInputEventArgs e)
    {
        if (!ReviewExpander.IsExpanded || e.Source is TextBox || e.Source is ComboBox || string.IsNullOrWhiteSpace(e.Text) ||
            e.Text.Any(char.IsControl))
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
            FocusManager?.ClearFocus();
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
        UpdateSelectAllBox();
    }

    // Rename: double-click the name, or F2. Enter keeps the new name, Esc cancels.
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
                    RenameSelection.SelectName(box, box.DataContext is InstallFileItemViewModel { IsFolder: true });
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
            QueueRefresh();
            return true;
        }

        ShowError(error);
        return false;
    }

    // The top level shows what's inside the download or picked folder; the folder itself
    // (and any single wrapper folder an archive puts everything in) isn't shown.
    private static List<string> TopLevelEntries(IEnumerable<string> entries)
    {
        var top = new List<string>();
        foreach (var entry in entries)
        {
            if (Directory.Exists(entry))
            {
                if (InstallFileItemViewModel.TryGetDestinationLocation(entry, out _))
                    top.Add(entry);
                else
                    top.AddRange(InstallFileItemViewModel.ListChildren(entry));
            }
            else if (File.Exists(entry))
                top.Add(entry);
        }

        while (top.Count == 1 && Directory.Exists(top[0]) &&
               !InstallFileItemViewModel.TryGetDestinationLocation(top[0], out _))
            top = InstallFileItemViewModel.ListChildren(top[0]).ToList();

        return top
            .OrderBy(e => Directory.Exists(e) ? 0 : 1)
            .ThenBy(e => Path.GetFileName(e), StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private void BuildTree()
    {
        _roots.Clear();
        foreach (var entry in TopLevelEntries(_options.Entries))
        {
            var root = InstallFileItemViewModel.Create(entry, _location, _options.FileKind);
            foreach (var item in root.SelfAndDescendants)
                item.PropertyChanged += OnItemChanged;
            _roots.Add(root);
        }

        UpdateSelectAllBox();
    }

    private void OnItemChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(InstallFileItemViewModel.IsChecked) or nameof(InstallFileItemViewModel.Location))
            QueueRefresh();
    }

    // Ticking a folder changes many rows at once; refresh once afterwards.
    private void QueueRefresh()
    {
        if (!_ready || _refreshQueued) return;
        _refreshQueued = true;
        Dispatcher.UIThread.Post(() =>
        {
            _refreshQueued = false;
            Refresh();
        }, DispatcherPriority.Background);
    }

    // The selection as it would be installed, or an error saying why it can't be.
    private List<InstallSelection> BuildSelections(out string? error)
    {
        error = null;
        var selections = new List<InstallSelection>();
        foreach (var item in AllFiles.Where(i => i.IsChecked == true))
        {
            var relativePath = PathGuard.NormalizeRelative(item.RelativePath);
            if (relativePath is null)
            {
                error = $"'{item.RelativePath}' is not a valid file path.";
                return selections;
            }

            if (selections.Any(s => s.Location == item.Location &&
                                    string.Equals(s.InstalledFileName, relativePath, StringComparison.OrdinalIgnoreCase)))
            {
                error = $"Two selected files would be installed as '{ModManager.LocationFolderName(item.Location)}/{relativePath}'. Deselect one or rename it.";
                return selections;
            }

            selections.Add(new InstallSelection(item.Path, relativePath, item.Location));
        }

        return selections;
    }

    private bool _canInstall;

    private void Refresh()
    {
        UpdateSelectAllBox();
        var selections = BuildSelections(out var error);
        var preview = new InstallPreview([], false, null, []);
        if (error is null && selections.Count > 0)
        {
            try { preview = _options.Evaluate(selections); }
            catch (Exception ex) { error = ex.Message; }
        }

        var verb = _options.IsUpdate ? "Update with" : "Install";
        SummaryText.Text = selections.Count == 0
            ? "No files selected. Open Review files and tick what to install."
            : $"{verb} {selections.Count} file{(selections.Count == 1 ? "" : "s")} into " +
              string.Join(" and ", selections.GroupBy(s => s.Location).Select(g => ModManager.LocationFolderName(g.Key) + "/")) +
              (string.IsNullOrWhiteSpace(_options.ActiveRunnerName) ? "" : $" ({_options.ActiveRunnerName})");

        NoticePanel.Children.Clear();
        void Notice(string text, bool blocking = false) => NoticePanel.Children.Add(new TextBlock
        {
            Text = text,
            FontSize = 12,
            TextWrapping = Avalonia.Media.TextWrapping.Wrap,
            Classes = { blocking ? "error" : "subtle" }
        });

        if (preview.AlreadyInstalled)
            Notice($"Already installed: this mod is already at {preview.InstalledVersion}. Nothing will change.", blocking: true);
        else if (_options.IsUpdate)
            Notice(string.IsNullOrWhiteSpace(preview.InstalledVersion)
                ? "The current version is kept so you can roll back after updating."
                : $"Update from {preview.InstalledVersion}{(string.IsNullOrWhiteSpace(_options.Version) ? "" : $" to {_options.Version!.Trim()}")}. " +
                  "The current version is kept so you can roll back.");
        if (preview.KeptFiles.Count > 0)
            Notice("Your edited config files are kept, not replaced: " + string.Join(", ", preview.KeptFiles) + ".");
        if (!_options.ViseInstalled && selections.Any(s => s.Location != ModLocation.Mods))
            Notice("Plugins and scripts are loaded by VISE core, which isn't installed for this runner.");
        foreach (var conflict in preview.Conflicts)
            Notice($"Conflict: {conflict.Path} belongs to {conflict.Owner}. Rename the file or remove that mod first.", blocking: true);
        if (preview.Conflicts.Count > 0 && !_expandedForProblem)
        {
            _expandedForProblem = true;
            ReviewExpander.IsExpanded = true;
        }

        _canInstall = error is null && selections.Count > 0 && preview.Conflicts.Count == 0 && !preview.AlreadyInstalled;
        ConfirmButton.IsEnabled = _canInstall;
        if (error is not null) ShowError(error);
        else ErrorText.IsVisible = false;
    }

    private void OnSelectAllClick(object? sender, RoutedEventArgs e) => SetAll(SelectAllBox.IsChecked == true);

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

        UpdateSelectAllBox();
    }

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

        UpdateSelectAllBox();
    }

    // Space toggles every selected row.
    private void OnTreeKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Space || e.Source is TextBox)
            return;

        var selected = SelectedRows;
        if (selected.Count == 0)
            return;

        var value = selected.Any(r => r.IsChecked != true);
        foreach (var row in selected)
            row.SetChecked(value);

        UpdateSelectAllBox();
        e.Handled = true;
    }

    private void UpdateSelectAllBox()
    {
        var files = AllFiles.ToList();
        var scope = string.IsNullOrWhiteSpace(SearchBox?.Text) ? files : files.Where(f => f.IsVisible).ToList();
        var ticked = scope.Count(f => f.IsChecked == true);
        SelectAllBox.IsChecked = scope.Count > 0 && ticked == scope.Count ? true : ticked == 0 ? false : null;
        ToolTip.SetTip(SelectAllBox, ticked == 0 ? "Select all" : "Deselect all");
    }

    // Moves every ticked file to the chosen folder in one go.
    private void OnBulkDestinationChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (BulkDestination.SelectedItem is not ModLocation location)
            return;

        foreach (var file in AllFiles.Where(f => f.IsChecked == true))
            file.Location = location;
        BulkDestination.SelectedItem = null;
    }

    private void OnRepoLinkClick(object? sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(_options.RepoUrl))
            ShellOpen.WebUrl(_options.RepoUrl + "#readme");
    }

    private void OnRunInstallerClick(object? sender, RoutedEventArgs e)
    {
        InstallerToRun = _options.InstallerPath;
        Close(true);
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close(false);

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

        var selections = BuildSelections(out var error);
        if (error is not null)
        {
            ShowError(error);
            return;
        }

        if (selections.Count == 0 || !_canInstall)
        {
            ShowError("Select at least one file to install.");
            return;
        }

        Result = new InstallRequest(name ?? string.Empty, selections[0].Location, selections);
        Close(true);
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.IsVisible = true;
    }
}
