using Avalonia.Controls;
using Avalonia.Interactivity;
using Gta6ModManager.App.Services;
using Gta6ModManager.App.ViewModels;
using Gta6ModManager.Core.Infrastructure;

namespace Gta6ModManager.App;

// Global, non-profile settings. Profile runner folders and VISE live in ProfileSetupWindow.
public partial class SettingsWindow : Window
{
    private readonly MainWindowViewModel _vm;

    public SettingsWindow() : this(new MainWindowViewModel())
    {
    }

    public SettingsWindow(MainWindowViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        DataContext = vm;
        RefreshCloseBehavior();
        DataPathText.Text = AppData.Root;
        RefreshInstallation();
        _ = RefreshCacheSizeAsync();
    }

    private async Task RefreshCacheSizeAsync()
    {
        CacheSizeText.Text = "Cache: measuring…";
        var size = await Task.Run(AppCache.SizeBytes);
        CacheSizeText.Text = $"Cache: {AppCache.FormatSize(size)}";
    }

    private async void OnClearCacheClick(object? sender, RoutedEventArgs e)
    {
        var failed = await Task.Run(AppCache.Clear);
        StorageStatusText.Text = failed > 0
            ? $"Cache cleared. {failed} file(s) are in use (for example by a running mod installer) and were kept."
            : "Cache cleared.";
        StorageStatusText.IsVisible = true;
        await RefreshCacheSizeAsync();
    }

    private void OnOpenDataFolderClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(AppData.Root);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(AppData.Root) { UseShellExecute = true });
        }
        catch
        {
            // The path is shown above the button.
        }
    }

    private async void OnDeleteAllDataClick(object? sender, RoutedEventArgs e)
    {
        var confirm = new ConfirmWindow(
            "Delete all data?",
            "This deletes every profile, your settings and theme, the stored copies of your mods, update info, logs and the cache. " +
            "The app closes afterwards and starts fresh next time, as if newly installed.\n\nThis can't be undone.",
            "Delete everything",
            "Cancel");
        if (await confirm.ShowDialog<bool?>(this) != true)
            return;

        var mods = new ConfirmWindow(
            "Remove installed mods too?",
            "Should the mods this app installed also be removed from your runner folders (mods/, plugins/, scripts/)?\n\n" +
            "If you keep them, they stay in the game folders and are picked up again the next time you set up a profile there.",
            "Remove them",
            "Keep them");
        var removeMods = await mods.ShowDialog<bool?>(this);
        if (removeMods is null)
            return;

        var summary = await DataReset.DeleteAllAsync(removeMods == true);
        await new ConfirmWindow("All data deleted", summary + "\n\nGTA 6 Mod Manager will now close.", "OK", "Close").ShowDialog<bool?>(this);
        (Avalonia.Application.Current as App)?.Quit();
    }

    private void RefreshInstallation()
    {
        var manifest = AppInstaller.ReadManifest();
        if (AppInstaller.IsInstalled)
        {
            InstallStatusText.Text = AppInstaller.IsRunningInstalledCopy
                ? $"Installed in {AppInstaller.InstallDirectory} (version {manifest?.Version ?? AppInstaller.Version})."
                : $"Version {manifest?.Version ?? "?"} is installed in {AppInstaller.InstallDirectory}. You're running a separate copy ({Environment.ProcessPath}).";
            InstallButton.IsVisible = AppInstaller.CanInstall && !AppInstaller.IsRunningInstalledCopy;
            InstallButton.Content = "Update installed copy…";
            UninstallButton.IsVisible = true;
        }
        else if (AppInstaller.CanInstall)
        {
            InstallStatusText.Text = "This copy isn't installed. Install it to get a " +
                                     (OperatingSystem.IsWindows() ? "Start menu shortcut and an Apps & features entry." : "launcher entry and icon.");
            InstallButton.IsVisible = true;
            UninstallButton.IsVisible = false;
        }
        else
        {
            InstallStatusText.Text = "This is a development build (dotnet run). Install and uninstall are available in the standalone build from build.sh / build.ps1.";
            InstallButton.IsVisible = false;
            UninstallButton.IsVisible = false;
        }
    }

    private async void OnInstallClick(object? sender, RoutedEventArgs e)
    {
        var setup = new SetupWindow(uninstall: false);
        await setup.ShowDialog<bool>(this);
        RefreshInstallation();

        // Switch over to the installed copy: this one exits first so the two don't meet as "already running".
        if (setup.Completed && setup.LaunchInstalledAfterClose)
        {
            App.RunAfterExit = AppInstaller.LaunchInstalled;
            (Avalonia.Application.Current as App)?.Quit();
        }
    }

    private async void OnUninstallClick(object? sender, RoutedEventArgs e)
    {
        var setup = new SetupWindow(uninstall: true);
        await setup.ShowDialog<bool>(this);
        RefreshInstallation();

        // The installed app (and possibly all data) is gone: close.
        if (setup.Completed && (AppInstaller.IsRunningInstalledCopy || !Directory.Exists(AppData.Root)))
            (Avalonia.Application.Current as App)?.Quit();
    }

    private void RefreshCloseBehavior()
    {
        SetSelected(TrayButton, _vm.CloseToTray);
        SetSelected(QuitButton, !_vm.CloseToTray);
    }

    private static void SetSelected(Button button, bool selected)
    {
        if (selected && !button.Classes.Contains("selected"))
            button.Classes.Add("selected");
        else if (!selected)
            button.Classes.Remove("selected");
    }

    private async void OnCloseBehaviorClick(object? sender, RoutedEventArgs e)
    {
        await _vm.SetCloseToTrayAsync(ReferenceEquals(sender, TrayButton));
        RefreshCloseBehavior();
    }

    private async void OnThemeClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.Tag is not string themeId)
            return;

        await _vm.SetThemeAsync(themeId);
    }

    private void OnDoneClick(object? sender, RoutedEventArgs e) => Close(true);
}
