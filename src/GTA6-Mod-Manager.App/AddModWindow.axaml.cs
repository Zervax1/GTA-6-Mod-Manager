using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Gta6ModManager.App.ViewModels;
using Gta6ModManager.Core.Services;

namespace Gta6ModManager.App;

public enum AddModDialogMode
{
    Add,
    Link
}

public sealed record AddModDialogResult(
    AddModDialogMode Mode,
    string? RepoUrl,
    string? DisplayName,
    string? DownloadedTag,
    IReadOnlyList<string> LocalPaths);

public partial class AddModWindow : Window
{
    private readonly AddModDialogMode _mode;
    private List<string> _selectedFiles = new();

    // Last display name filled from the URL; replaced as the URL changes until the user edits it.
    private string? _autoName;

    public AddModWindow() : this(AddModDialogMode.Add)
    {
    }

    public AddModWindow(AddModDialogMode mode, bool startOnManual = false)
    {
        InitializeComponent();
        _mode = mode;

        if (startOnManual)
        {
            GitHubTab.IsSelected = false;
            ManualTab.IsSelected = true;
        }

        if (_mode == AddModDialogMode.Link)
        {
            Title = "Link GitHub Release";
            ManualTab.IsVisible = false;
            GitHubTab.Header = "GitHub Release";
            NamePanel.IsVisible = false;
            GitHubIntroText.Text = "Paste a GitHub repository or release link to associate it with this mod. Your existing mod file stays in place; use Update later to pull a newer release.";
        }

        UpdateConfirmText();

        BrowseFilesButton.Click += OnBrowseFilesClick;
        BrowseFolderButton.Click += OnBrowseFolderClick;
        UrlBox.TextChanged += (_, _) => OnUrlChanged();
        GitHubTab.PropertyChanged += (_, e) =>
        {
            if (e.Property == TabItem.IsSelectedProperty)
                UpdateConfirmText();
        };
    }

    private bool IsVise => _mode == AddModDialogMode.Add && MainWindowViewModel.IsViseUrl(UrlBox.Text);

    private void OnUrlChanged()
    {
        GitHubErrorText.IsVisible = false;

        if (GitHubReleaseParser.TryParseRepository(UrlBox.Text ?? string.Empty, out _, out _, out var repo, out var tag))
        {
            if (repo.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
                repo = repo[..^4];

            var currentName = NameBox.Text?.Trim();
            if (string.IsNullOrWhiteSpace(currentName) || string.Equals(currentName, _autoName, StringComparison.Ordinal))
            {
                _autoName = repo;
                NameBox.Text = repo;
            }

            if (!string.IsNullOrWhiteSpace(tag) && string.IsNullOrWhiteSpace(TagBox.Text))
                TagBox.Text = tag;
        }

        var isVise = IsVise;
        ViseNotice.IsVisible = isVise;
        NamePanel.IsVisible = !isVise;
        TagPanel.IsVisible = !isVise;
        UpdateConfirmText();
    }

    private void UpdateConfirmText()
    {
        ConfirmButton.Content = _mode == AddModDialogMode.Link
            ? "Link Release"
            : !GitHubTab.IsSelected
                ? "Choose Files…"
                : IsVise ? "Install VISE" : "Download & Install";
    }

    public AddModDialogResult? Result { get; private set; }

    private async void OnBrowseFilesClick(object? sender, RoutedEventArgs e)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Select mod files",
            AllowMultiple = true,
            FileTypeFilter = new[]
            {
                new FilePickerFileType("All files") { Patterns = new[] { "*" } },
                new FilePickerFileType("DLL mods (recommended)") { Patterns = new[] { "*.dll" } },
                new FilePickerFileType("Archives") { Patterns = new[] { "*.zip", "*.7z", "*.rar", "*.tar", "*.tar.gz", "*.tgz" } },
                new FilePickerFileType("ASI plugins") { Patterns = new[] { "*.asi" } },
                new FilePickerFileType("Script/config files") { Patterns = new[] { "*.lua", "*.cs", "*.js", "*.ts", "*.xml", "*.ini" } }
            }
        });

        AddSelected(files.Select(f => f.TryGetLocalPath()));
    }

    private async void OnBrowseFolderClick(object? sender, RoutedEventArgs e)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Select a mod folder",
            AllowMultiple = true
        });

        AddSelected(folders.Select(f => f.TryGetLocalPath()));
    }

    private void AddSelected(IEnumerable<string?> paths)
    {
        foreach (var path in paths)
        {
            if (!string.IsNullOrWhiteSpace(path) && !_selectedFiles.Contains(path, StringComparer.Ordinal))
                _selectedFiles.Add(path);
        }

        SelectedFilesText.Text = _selectedFiles.Count == 0
            ? "Nothing selected."
            : string.Join(Environment.NewLine, _selectedFiles.Select(p =>
                Directory.Exists(p) ? $"{Path.GetFileName(p.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))}/ (folder)" : Path.GetFileName(p)));

        ManualErrorText.IsVisible = false;
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e)
    {
        Close(false);
    }

    private void OnConfirmClick(object? sender, RoutedEventArgs e)
    {
        GitHubErrorText.IsVisible = false;
        ManualErrorText.IsVisible = false;

        if (GitHubTab.IsSelected)
        {
            var url = UrlBox.Text?.Trim() ?? string.Empty;
            if (!GitHubReleaseParser.TryParseRepository(url, out _, out _, out _, out var parsedTag))
            {
                GitHubErrorText.Text = MainWindowViewModel.InvalidRepoMessage +
                                       " For example https://codeberg.org/owner/repo or a release tag link.";
                GitHubErrorText.IsVisible = true;
                return;
            }

            var tag = TagBox.Text?.Trim();
            if (string.IsNullOrWhiteSpace(tag))
                tag = parsedTag;

            Result = new AddModDialogResult(
                _mode,
                url,
                string.IsNullOrWhiteSpace(NameBox.Text) ? null : NameBox.Text.Trim(),
                string.IsNullOrWhiteSpace(tag) ? null : tag,
                Array.Empty<string>());

            Close(true);
            return;
        }

        if (_selectedFiles.Count == 0)
        {
            ManualErrorText.Text = "Select at least one file or folder first.";
            ManualErrorText.IsVisible = true;
            return;
        }

        Result = new AddModDialogResult(_mode, null, null, null, _selectedFiles);
        Close(true);
    }
}
