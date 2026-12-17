using Avalonia.Controls;
using Avalonia.Interactivity;
using Gta6ModManager.App.Services;

namespace Gta6ModManager.App;

// The installer and uninstaller. Runs on its own (a "...Setup" build, --setup, --uninstall from
// Windows' Apps & features) or as a dialog from Settings.
public partial class SetupWindow : Window
{
    private readonly bool _uninstall;
    private bool _finished;

    public SetupWindow() : this(uninstall: false)
    {
    }

    public SetupWindow(bool uninstall)
    {
        InitializeComponent();
        _uninstall = uninstall;
        VersionText.Text = $"Version {AppInstaller.Version}";

        if (uninstall)
            SetUpUninstall();
        else
            SetUpInstall();
    }

    // Set when the user should end up in the installed copy (the caller starts it after this app exits).
    public bool LaunchInstalledAfterClose { get; private set; }

    // True once something was actually installed/uninstalled.
    public bool Completed { get; private set; }

    private void SetUpInstall()
    {
        Title = "Install GTA 6 Mod Manager";
        LocationText.Text = AppInstaller.InstallDirectory;
        ExtrasText.Text = OperatingSystem.IsWindows()
            ? "Adds a Start menu shortcut and an entry in Settings → Apps, where it can be uninstalled."
            : "Adds GTA 6 Mod Manager to your app launcher.";

        CommandBox.IsVisible = !OperatingSystem.IsWindows();
        DesktopBox.IsChecked = OperatingSystem.IsWindows();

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

    private void SetUpUninstall()
    {
        Title = "Uninstall GTA 6 Mod Manager";
        HeaderText.Text = "Uninstall GTA 6 Mod Manager";
        InstallPanel.IsVisible = false;
        UninstallPanel.IsVisible = true;
        ActionButton.Content = "Uninstall";
        ActionButton.Classes.Remove("primary");
        ActionButton.Classes.Add("danger");

        if (!AppInstaller.IsInstalled)
        {
            UninstallIntro.Text = $"GTA 6 Mod Manager isn't installed in {AppInstaller.InstallDirectory}, so uninstalling removes its data: profiles, settings, stored mods and the cache.";
            DeleteDataBox.IsChecked = true;
            DeleteDataBox.IsEnabled = false;
        }
    }

    private void OnDeleteDataChanged(object? sender, RoutedEventArgs e)
    {
        RemoveModsBox.IsEnabled = DeleteDataBox.IsChecked == true;
        if (!RemoveModsBox.IsEnabled)
            RemoveModsBox.IsChecked = false;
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
        }
        finally
        {
            ActionButton.IsEnabled = true;
        }
    }

    private async Task InstallAsync()
    {
        await AppInstaller.InstallAsync(
            new InstallOptions(DesktopBox.IsChecked == true, CommandBox.IsVisible && CommandBox.IsChecked == true),
            Progress);

        ProgressText.Text = $"Installed to {AppInstaller.InstallDirectory}. " +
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

        if (DeleteDataBox.IsChecked == true)
        {
            Progress("Deleting app data…");
            messages.Add(await DataReset.DeleteAllAsync(RemoveModsBox.IsChecked == true));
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
