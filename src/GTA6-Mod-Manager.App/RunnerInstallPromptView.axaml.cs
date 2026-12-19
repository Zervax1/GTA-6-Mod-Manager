using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Gta6ModManager.App.ViewModels;
using Gta6ModManager.Core.Models;
using Gta6ModManager.Core.Services;

namespace Gta6ModManager.App;

// Side-panel content shown when the user clicks a known runner that isn't installed yet.
public partial class RunnerInstallPromptView : UserControl
{
    private readonly MainWindowViewModel _vm;
    private readonly RunnerDefinition _definition;

    private bool _isCustom;
    public event Action? ManualRequested;

    public event Action<bool>? Completed; // true = installed/saved

    public RunnerInstallPromptView() : this(null!, null!) { }

    public RunnerInstallPromptView(MainWindowViewModel vm, RunnerDefinition definition)
    {
        _vm = vm;
        _definition = definition;
        InitializeComponent();
        if (vm is null || definition is null) return;

        HeadingText.Text = $"Install {definition.Name}";
        BodyText.Text = $"{definition.Name} isn't installed yet. You can download and install it automatically, or locate an existing install on your computer.";
        RepoText.Text = definition.HasRepo
            ? $"Source: {RepoHosts.Label(definition.RepoHost, definition.RepoOwner!, definition.RepoName!)}"
            : "No download source is configured for this runner. Use \"Browse for it manually\" to locate it.";
        InstallButton.IsEnabled = definition.HasRepo;
    }

    public RunnerInstallPromptView(MainWindowViewModel vm) : this(vm, new RunnerDefinition
    {
        Id = "custom-" + Guid.NewGuid().ToString("N"), Name = "Custom runner", GameExe = string.Empty
    })
    {
        _isCustom = true;
        HeadingText.Text = "Add custom runner";
        BodyText.Text = "Install a runner from a release repository, or browse for an existing install on your computer.";
        RepoText.IsVisible = false;
        InstallButton.Content = "Install from a repo";
        InstallButton.IsEnabled = true;
    }

    private async void OnInstallClick(object? sender, RoutedEventArgs e)
    {
        if (_isCustom)
        {
            if (!CustomRepoFields.IsVisible)
            {
                CustomRepoFields.IsVisible = true;
                CustomRepoUrl.Focus();
                return;
            }
            if (!GitHubReleaseParser.TryParseRepository(CustomRepoUrl.Text ?? string.Empty,
                out var host, out var owner, out var repo, out _))
            {
                ShowError("Enter a valid release repository URL.");
                return;
            }
            var exe = CustomExeName.Text?.Trim();
            if (string.IsNullOrWhiteSpace(exe) || exe.IndexOfAny(['/', '\\']) >= 0 || exe is "." or "..")
            {
                ShowError("Enter the runner executable's filename, such as runner.exe.");
                return;
            }
            _definition.Name = repo;
            _definition.GameExe = exe;
            _definition.RepoHost = host;
            _definition.RepoOwner = owner;
            _definition.RepoName = repo;
        }
        if (!_definition.HasRepo)
            return;

        // Let the user pick: latest stable or a specific version.
        var menu = new ContextMenu();
        var latest = new MenuItem { Header = "Latest stable release" };
        var specific = new MenuItem { Header = "Specific version..." };
        menu.ItemsSource = new[] { latest, specific };

        var choice = await ShowMenuAsync(menu, InstallButton);
        if (choice is null)
            return;

        string? tag = null;
        if (choice == "specific")
        {
            var releases = await _vm.ListReleasesForRepoAsync(_definition.RepoHost, _definition.RepoOwner!, _definition.RepoName!);
            if (releases is null)
            {
                ShowError(_vm.StatusMessage);
                return;
            }
            var picker = new SelectVersionWindow(_definition.Name, releases, installedTag: null);
            var top = TopLevel.GetTopLevel(this) as Window;
            if (top is null || !await picker.ShowDialog<bool>(top) || picker.Result is null)
                return;
            tag = picker.Result.Tag;
        }

        var defaultDir = DefaultInstallDir(_definition);
        if (TopLevel.GetTopLevel(this) is not Window topLevel)
            return;

        var confirm = new ConfirmWindow(
            "Use default install folder?",
            $"Install {_definition.Name} to:\n{defaultDir}",
            "Use default", "Choose...");
        var useDefault = await confirm.ShowDialog<bool?>(topLevel);
        if (useDefault is null)
            return;

        string? dest = defaultDir;
        if (useDefault == false)
        {
            var picked = await topLevel.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = $"Choose where to install {_definition.Name}",
                AllowMultiple = false,
                SuggestedStartLocation = await TryGetFolderAsync(topLevel.StorageProvider, defaultDir)
            });
            dest = picked.Count > 0 ? picked[0].TryGetLocalPath() : null;
            if (string.IsNullOrWhiteSpace(dest))
                return;
        }

        SetBusy(true, "Downloading and installing...");
        try
        {
            if (_isCustom) RunnerCatalog.AddCustom(_definition);
            var ok = await _vm.InstallRunnerFromRepoAsync(_definition, dest!, tag);
            if (ok)
            {
                SetBusy(false, "Installed.");
                Completed?.Invoke(true);
            }
            else
            {
                SetBusy(false, null);
                ShowError(string.IsNullOrWhiteSpace(_vm.StatusMessage) ? "Install failed." : _vm.StatusMessage);
            }
        }
        catch (Exception ex)
        {
            SetBusy(false, null);
            ShowError(ex.Message);
        }
    }

    private async void OnBrowseClick(object? sender, RoutedEventArgs e)
    {
        if (_isCustom)
        {
            ManualRequested?.Invoke();
            return;
        }
        // Manual locate: pick the folder containing the runner, then register it as a runner.
        var topLevel = TopLevel.GetTopLevel(this)!;
        var picked = await topLevel.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = $"Locate {_definition.Name} folder",
            AllowMultiple = false
        });
        if (picked.Count == 0 || picked[0].TryGetLocalPath() is not { } folder)
            return;

        SetBusy(true, "Checking folder...");
        try
        {
            var ok = await _vm.RegisterInstalledRunnerAsync(_definition, folder);
            if (ok)
            {
                SetBusy(false, "Runner added.");
                Completed?.Invoke(true);
            }
            else
            {
                SetBusy(false, null);
                ShowError(string.IsNullOrWhiteSpace(_vm.StatusMessage) ? "Could not use that folder." : _vm.StatusMessage);
            }
        }
        catch (Exception ex)
        {
            SetBusy(false, null);
            ShowError(ex.Message);
        }
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Completed?.Invoke(false);

    private void SetBusy(bool busy, string? status)
    {
        InstallButton.IsEnabled = !busy && (_isCustom || _definition.HasRepo);
        BrowseButton.IsEnabled = !busy;
        StatusText.IsVisible = !string.IsNullOrWhiteSpace(status);
        StatusText.Text = status ?? string.Empty;
        if (busy) ErrorText.IsVisible = false;
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.IsVisible = true;
    }

    private static string DefaultInstallDir(RunnerDefinition def)
    {
        var repoName = def.RepoName ?? def.Id;
        // Sanitize folder name
        foreach (var c in Path.GetInvalidFileNameChars())
            repoName = repoName.Replace(c, '_');
        if (OperatingSystem.IsWindows())
        {
            // Match requested default: %APPDATA%\local\GTA6MM\<repo> (and fall back to LocalApplicationData).
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (!string.IsNullOrWhiteSpace(appData))
                return Path.Combine(appData, "local", "GTA6MM", repoName);
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(string.IsNullOrWhiteSpace(local) ? AppContext.BaseDirectory : local, "GTA6MM", repoName);
        }
        else
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (string.IsNullOrWhiteSpace(home))
                home = Environment.GetEnvironmentVariable("HOME") ?? "/tmp";
            return Path.Combine(home, ".local", "share", "GTA6MM", repoName);
        }
    }

    private static async Task<IStorageFolder?> TryGetFolderAsync(IStorageProvider provider, string path)
    {
        try
        {
            // Suggest the parent if target doesn't exist yet.
            var dir = Directory.Exists(path) ? path : Path.GetDirectoryName(path);
            if (dir is not null && Directory.Exists(dir))
                return await provider.TryGetFolderFromPathAsync(dir);
        }
        catch { }
        return null;
    }

    // Shows a simple context menu anchored to a control and returns "latest" / "specific" / null.
    private static Task<string?> ShowMenuAsync(ContextMenu menu, Control anchor)
    {
        var tcs = new TaskCompletionSource<string?>();
        var items = (menu.ItemsSource as MenuItem[])!;
        items[0].Click += (_, _) => tcs.TrySetResult("latest");
        items[1].Click += (_, _) => tcs.TrySetResult("specific");
        menu.Closed += (_, _) => tcs.TrySetResult(null);
        menu.PlacementTarget = anchor;
        menu.Open(anchor);
        return tcs.Task;
    }
}
