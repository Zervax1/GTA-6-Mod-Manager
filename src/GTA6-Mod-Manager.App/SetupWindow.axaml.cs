using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Gta6ModManager.App.Services;

namespace Gta6ModManager.App;

// The installer and uninstaller. Runs on its own (a "...Setup" build, --setup, --uninstall from
// Windows' Apps & features) or as a dialog from Settings.
public partial class SetupWindow : Window
{
    private readonly bool _uninstall;
    private readonly InstallOptions? _installOptions;
    private bool _finished;

    public SetupWindow() : this(uninstall: false)
    {
    }

    public SetupWindow(bool uninstall, InstallOptions? installOptions = null)
    {
        InitializeComponent();
        _uninstall = uninstall;
        _installOptions = installOptions;
        VersionText.Text = $"Version {AppInstaller.Version}";

        if (uninstall)
            SetUpUninstall();
        else
            SetUpInstall();

        // After the content is set up, so its height is known.
        WindowPlacement.CenterOnPrimary(this);
    }

    // Set when the user should end up in the installed copy (the caller starts it after this app exits).
    public bool LaunchInstalledAfterClose { get; private set; }

    // True once something was actually installed/uninstalled.
    public bool Completed { get; private set; }

    private void SetUpInstall()
    {
        Title = "Install GTA 6 Mod Manager";
        LocationBox.Text = _installOptions?.Directory ?? AppInstaller.InstallDirectory;
        UpdateLocationHint();
        ExtrasText.Text = OperatingSystem.IsWindows()
            ? "Adds a Start menu shortcut and an entry in Settings → Apps, where it can be uninstalled."
            : "Adds GTA 6 Mod Manager to your app launcher.";

        CommandBox.IsVisible = !OperatingSystem.IsWindows();
        var existingOptions = _installOptions ?? AppInstaller.ExistingOptions();
        DesktopBox.IsChecked = existingOptions?.DesktopShortcut ?? OperatingSystem.IsWindows();
        CommandBox.IsChecked = existingOptions?.CommandLineLink ?? !OperatingSystem.IsWindows();

        if (AppInstaller.IsInstalled)
        {
            var existing = AppInstaller.ReadManifest();
            ExistingBanner.IsVisible = true;
            ExistingText.Text = $"Version {existing?.Version ?? "?"} is already installed. Installing replaces it with version {AppInstaller.Version}.";
            ActionButton.Content = "Update";
        }

        if (!AppInstaller.CanInstall)
        {
            ShowError("This is a development build, which can't install itself. Build the installer with build.sh or build.ps1 and run it from dist/.");
            ActionButton.IsEnabled = false;
        }
    }

    private async void OnBrowseLocationClick(object? sender, RoutedEventArgs e)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Choose where to install GTA 6 Mod Manager",
            AllowMultiple = false
        });

        var path = folders.FirstOrDefault()?.TryGetLocalPath();
        if (string.IsNullOrWhiteSpace(path))
            return;

        try
        {
            LocationBox.Text = AppInstaller.ResolveInstallDirectory(path);
        }
        catch (ArgumentException ex)
        {
            ShowError(ex.Message);
        }
    }

    private void OnDefaultLocationClick(object? sender, RoutedEventArgs e) =>
        LocationBox.Text = AppInstaller.DefaultInstallDirectory;

    private void OnLocationChanged(object? sender, TextChangedEventArgs e) => UpdateLocationHint();

    // Says what will actually happen with the typed folder: a GTA6-Mod-Manager folder added inside it,
    // or the current installation moved there.
    private void UpdateLocationHint()
    {
        if (LocationHintText is null || _uninstall)
            return;

        string? hint = null;
        try
        {
            var typed = LocationBox.Text?.Trim();
            var resolved = AppInstaller.ResolveInstallDirectory(typed);
            if (!string.IsNullOrEmpty(typed) && !PathsEqual(resolved, typed))
                hint = $"Installs to {resolved}";
            if (AppInstaller.IsInstalled && !PathsEqual(resolved, AppInstaller.InstallDirectory))
                hint = (hint is null ? string.Empty : hint + ". ") + $"The installed copy moves here from {AppInstaller.InstallDirectory}.";
            DefaultLocationButton.IsVisible = !PathsEqual(resolved, AppInstaller.DefaultInstallDirectory);
        }
        catch (ArgumentException ex)
        {
            hint = ex.Message;
        }

        LocationHintText.Text = hint ?? string.Empty;
        LocationHintText.IsVisible = hint is not null;
    }

    private static bool PathsEqual(string a, string b)
    {
        try
        {
            return string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)),
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
        }
        catch
        {
            return false;
        }
    }

    private void SetUpUninstall()
    {
        Title = "Uninstall GTA 6 Mod Manager";
        HeaderText.Text = "Uninstall GTA 6 Mod Manager";
        InstallPanel.IsVisible = false;
        UninstallPanel.IsVisible = true;
        ActionButton.Content = "Uninstall";
        ActionButton.Classes.Remove("primary");
        ActionButton.Classes.Add("danger");

        foreach (var box in DeleteBoxes)
            box.IsCheckedChanged += (_, _) => UpdateSelectAllBox();
        UpdateSelectAllBox();

        if (!AppInstaller.IsInstalled)
        {
            NotInstalledText.Text = $"GTA 6 Mod Manager isn't installed in {AppInstaller.InstallDirectory}. Choose what to delete.";
            NotInstalledText.IsVisible = true;
        }

        _ = ShowSizesAsync();
    }

    private CheckBox[] DeleteBoxes => new[] { SettingsBox, StoredModsBox, CacheBox, ModsBox };

    private void UpdateSelectAllBox()
    {
        var ticked = DeleteBoxes.Count(b => b.IsChecked == true);
        SelectAllBox.IsChecked = ticked == DeleteBoxes.Length ? true : ticked == 0 ? false : null;
        ToolTip.SetTip(SelectAllBox, ticked == 0 ? "Select all" : "Deselect all");
    }

    // The checkbox has already toggled: ticked selects every box, anything else clears them.
    private void OnSelectAllClick(object? sender, RoutedEventArgs e)
    {
        var select = SelectAllBox.IsChecked == true;
        foreach (var box in DeleteBoxes)
            box.IsChecked = select;
        UpdateSelectAllBox();
    }

    private async Task ShowSizesAsync()
    {
        try
        {
            var cache = await Task.Run(Gta6ModManager.Core.Infrastructure.AppCache.SizeBytes);
            CacheText.Text = $"Downloaded releases, images and temporary files ({Gta6ModManager.Core.Infrastructure.AppCache.FormatSize(cache)}).";
        }
        catch
        {
            // The plain description is fine.
        }
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close(Completed);

    private async void OnActionClick(object? sender, RoutedEventArgs e)
    {
        if (_finished)
        {
            Close(Completed);
            return;
        }

        ActionButton.IsEnabled = false;
        CancelButton.IsEnabled = false;
        SelectAllBox.IsEnabled = false;
        LocationBox.IsEnabled = BrowseLocationButton.IsEnabled = DefaultLocationButton.IsEnabled = false;
        ErrorText.IsVisible = false;
        ProgressText.IsVisible = true;

        try
        {
            if (_uninstall)
                await UninstallAsync();
            else
                await InstallAsync();

            Completed = true;
            _finished = true;
            ActionButton.Content = "Close";
            CancelButton.IsVisible = false;
        }
        catch (Exception ex)
        {
            ShowError(ex.Message);
            CancelButton.IsEnabled = true;
            SelectAllBox.IsEnabled = true;
            LocationBox.IsEnabled = BrowseLocationButton.IsEnabled = DefaultLocationButton.IsEnabled = true;
        }
        finally
        {
            ActionButton.IsEnabled = true;
        }
    }

    private async Task InstallAsync()
    {
        var manifest = await AppInstaller.InstallAsync(
            new InstallOptions(DesktopBox.IsChecked == true, CommandBox.IsVisible && CommandBox.IsChecked == true, LocationBox.Text),
            Progress);

        ProgressText.Text = $"Installed to {manifest.InstallDirectory}. " +
                            (OperatingSystem.IsWindows() ? "Find it in the Start menu." : "Find it in your app launcher.");
        LaunchInstalledAfterClose = LaunchBox.IsChecked == true;

        // Started from the Setup file: open the installed app and get out of the way.
        if (App.LaunchMode == AppLaunchMode.Setup && LaunchInstalledAfterClose)
        {
            AppInstaller.LaunchInstalled();
            Close(true);
        }
    }

    private async Task UninstallAsync()
    {
        var messages = new List<string>();
        if (AppInstaller.IsInstalled)
        {
            await AppInstaller.UninstallAsync(Progress);
            messages.Add("GTA 6 Mod Manager was uninstalled.");
        }

        var deletion = new DataDeletion(
            SettingsAndProfiles: SettingsBox.IsChecked == true,
            StoredModCopies: StoredModsBox.IsChecked == true,
            Cache: CacheBox.IsChecked == true,
            ModsInRunners: ModsBox.IsChecked == true);
        if (deletion.Any)
        {
            Progress("Deleting…");
            messages.Add(await DataReset.DeleteAsync(deletion));
        }
        else if (AppInstaller.IsInstalled is false && messages.Count == 0)
        {
            messages.Add("Nothing to do.");
        }

        ProgressText.Text = string.Join(" ", messages);
    }

    private void Progress(string message) => ProgressText.Text = message;

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.IsVisible = true;
    }
}
