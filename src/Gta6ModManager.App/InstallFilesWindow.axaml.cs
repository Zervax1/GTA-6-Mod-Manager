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
    bool IsUpdate);                  // updates keep the mod's name and destination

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

        DestinationPanel.IsVisible = !options.IsUpdate;

        if (!string.IsNullOrWhiteSpace(options.RepoUrl))
        {
            RepoPanel.IsVisible = true;
            RepoLinkText.Text = options.RepoUrl.Replace("https://", string.Empty);
            ToolTip.SetTip(RepoLinkButton, "Opens the repository in your browser");
        }

        FilesTree.ItemsSource = _roots;
        BuildTree();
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

    // Rebuilt when the destination changes, since the recommended and pre-ticked files differ per folder.
    private void BuildTree()
    {
        _roots.Clear();
        foreach (var entry in TopLevelEntries(_options.Entries))
            _roots.Add(InstallFileItemViewModel.Create(entry, _location, _options.FileKind));

        MarkSelected(ModsDestButton, _location == ModLocation.Mods);
        MarkSelected(PluginsDestButton, _location == ModLocation.Plugins);
        MarkSelected(ScriptsDestButton, _location == ModLocation.Scripts);

        var recommended = ModClassifier.RecommendedExtension(_location, _options.FileKind);
        var folder = ModManager.LocationFolderName(_location);
        RecommendText.Text =
            $"{recommended} files are recommended for {folder}/. Everything in the download is listed; other files are copied " +
            "as they are, without their folders. Tip: Ctrl/Shift-click to select several rows, then tick one (or press Space) to tick them all." +
            (_location != ModLocation.Mods && !_options.ViseInstalled
                ? $" Note: VISE isn't installed in this runner, so files in {folder}/ won't load until it is."
                : string.Empty);

        UpdateCount();
    }

    private static void MarkSelected(Button button, bool selected)
    {
        if (selected && !button.Classes.Contains("selected"))
            button.Classes.Add("selected");
        else if (!selected)
            button.Classes.Remove("selected");
    }

    private void OnDestinationClick(object? sender, RoutedEventArgs e)
    {
        _location = ReferenceEquals(sender, PluginsDestButton)
            ? ModLocation.Plugins
            : ReferenceEquals(sender, ScriptsDestButton) ? ModLocation.Scripts : ModLocation.Mods;
        BuildTree();
    }

    private IEnumerable<InstallFileItemViewModel> AllFiles => _roots.SelectMany(r => r.Files);

    private void OnSelectAllClick(object? sender, RoutedEventArgs e) => SetAll(true);

    private void OnDeselectAllClick(object? sender, RoutedEventArgs e) => SetAll(false);

    private void SetAll(bool value)
    {
        foreach (var root in _roots)
            root.SetChecked(value);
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
        if (e.Key != Key.Space)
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
        CountText.Text = $"{selected} of {files.Count} file(s) selected";
        ErrorText.IsVisible = false;
    }

    private void OnRepoLinkClick(object? sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_options.RepoUrl))
            return;

        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = _options.RepoUrl + "#readme",
                UseShellExecute = true
            });
        }
        catch
        {
            // The URL is visible in the dialog.
        }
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

        var selections = new List<InstallSelection>();

        foreach (var item in AllFiles.Where(i => i.IsChecked == true))
        {
            var fileName = item.CanRename ? (item.RenameText ?? string.Empty).Trim() : item.OriginalName;
            if (string.IsNullOrWhiteSpace(fileName))
            {
                ShowError($"Enter a file name for '{item.OriginalName}'.");
                return;
            }

            fileName = Path.GetFileName(fileName.Replace('\\', '/'));
            if (string.IsNullOrWhiteSpace(fileName) || fileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            {
                ShowError($"'{fileName}' is not a valid file name.");
                return;
            }

            if (item.IsDll && !fileName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                fileName += ".dll";

            // Files are installed flat, so two files with the same name from different folders collide.
            if (selections.Any(s => string.Equals(s.InstalledFileName, fileName, StringComparison.OrdinalIgnoreCase)))
            {
                ShowError($"Two selected files would be installed as '{fileName}'. Deselect one or rename it.");
                return;
            }

            selections.Add(new InstallSelection(item.Path, fileName));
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
