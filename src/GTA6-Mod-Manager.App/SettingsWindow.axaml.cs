using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Gta6ModManager.Core.Services;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Gta6ModManager.Core.Models;
using Avalonia.Interactivity;
using Gta6ModManager.App.Services;
using Gta6ModManager.App.ViewModels;
using Gta6ModManager.Core.Infrastructure;

namespace Gta6ModManager.App;

// Global, non-runner settings. Runner runner folders and VISE live in RunnerSetupView.
public partial class SettingsWindow : UserControl
{
    private MainWindowViewModel _vm = null!;
    private bool _initialized;

    public SettingsWindow()
    {
        InitializeComponent();
        AppVersionText.Text = $"Version {AppInstaller.Version}";
    }

    public void Initialize(MainWindowViewModel vm)
    {
        if (_initialized)
            return;

        _initialized = true;
        _vm = vm;
        DataContext = vm;
        RefreshCloseBehavior();
        AutoUpdateBox.IsChecked = vm.AutoUpdate;
        AnimationsBox.IsChecked = vm.AnimationsEnabled;
        ParticlesBox.IsChecked = vm.ParticlesEnabled;
        KeepDownloadsBox.IsChecked = vm.KeepDownloads;
        SelectCacheClearDays(vm.CacheClearDays);
        SelectCatalogRefresh(vm.CatalogRefreshMinutes);
        BuildCustomThemeEditor();
        DataPathText.Text = AppData.Root;
        RefreshGameLocation();
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainWindowViewModel.ActiveRunnerId))
                RefreshGameLocation();
        };
        vm.Runners.CollectionChanged += (_, _) => RefreshGameLocation();
        RefreshInstallation();
        _ = RefreshCacheSizeAsync();
    }

    // ---- Game installation location (the selected runner's folder) ----

    private void RefreshGameLocation()
    {
        var dir = _vm.ActiveRunner?.RunnerDirectory;
        GameLocationBox.Text = dir ?? string.Empty;
        var exists = !string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir);
        ToolTip.SetTip(GameLocationButton, exists ? "Open the game folder" : "Choose the game folder");
    }

    private async Task SetGameLocationAsync(string path)
    {
        var runner = _vm.ActiveRunner;
        path = path.Trim();
        if (runner is null || path.Length == 0 || string.Equals(path, runner.RunnerDirectory, StringComparison.Ordinal))
        {
            RefreshGameLocation();
            return;
        }

        var ok = await _vm.UpdateRunnerAsync(runner.Id, runner.Name, runner.Platform, runner.FileKind, path);
        RefreshGameLocation();
        GameLocationStatus.Classes.Set("success", ok);
        GameLocationStatus.Classes.Set("error", !ok);
        GameLocationStatus.Text = ok ? "Game location saved." : "Could not change the game location.";
        GameLocationStatus.IsVisible = true;
    }

    private async void OnGameLocationCommit(object? sender, RoutedEventArgs e) =>
        await SetGameLocationAsync(GameLocationBox.Text ?? string.Empty);

    private async void OnGameLocationKeyDown(object? sender, Avalonia.Input.KeyEventArgs e)
    {
        if (e.Key == Avalonia.Input.Key.Enter)
            await SetGameLocationAsync(GameLocationBox.Text ?? string.Empty);
    }

    private async void OnGameLocationFolderClick(object? sender, RoutedEventArgs e)
    {
        var dir = _vm.ActiveRunner?.RunnerDirectory;
        if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir))
        {
            ShellOpen.Folder(dir);
            return;
        }

        var storage = OwnerWindow.StorageProvider;
        var folders = await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Choose the game folder",
            AllowMultiple = false
        });
        if (folders.Count > 0 && folders[0].TryGetLocalPath() is { } path)
            await SetGameLocationAsync(path);
    }

    // ---- Custom theme editor ----

    private sealed record ColorRow(string Label, Func<CustomThemeColors, string> Get, Action<CustomThemeColors, string> Set);

    private static readonly ColorRow[] ColorRows =
    {
        new("Accent", c => c.Accent, (c, v) => c.Accent = v),
        new("Second accent", c => c.AccentAlt, (c, v) => c.AccentAlt = v),
        new("Background", c => c.Background, (c, v) => c.Background = v),
        new("Cards and panels", c => c.Surface, (c, v) => c.Surface = v),
        new("Text", c => c.Text, (c, v) => c.Text = v),
        new("Secondary text", c => c.TextSecondary, (c, v) => c.TextSecondary = v),
        new("Muted text", c => c.TextMuted, (c, v) => c.TextMuted = v),
    };

    private CustomThemeColors _custom = new();
    private readonly List<(ColorRow Row, ColorPicker Picker, TextBox Hex)> _colorEditors = new();
    private DispatcherTimer? _saveCustomTimer;
    private bool _syncing;

    private void BuildCustomThemeEditor()
    {
        _custom = _vm.CustomThemeColors;
        foreach (var row in ColorRows)
        {
            var picker = new ColorPicker { Width = 76, Height = 32, IsAlphaEnabled = false, IsAlphaVisible = false, VerticalAlignment = VerticalAlignment.Center };
            var hex = new TextBox { Classes = { "input" }, Width = 64, VerticalAlignment = VerticalAlignment.Center, Watermark = "#RRGGBB" };
            var label = new TextBlock { Text = row.Label, FontSize = 11, Width = 92, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };

            picker.ColorChanged += (_, e) =>
            {
                if (_syncing) return;
                var value = $"#{e.NewColor.R:X2}{e.NewColor.G:X2}{e.NewColor.B:X2}";
                _syncing = true;
                hex.Text = value;
                _syncing = false;
                hex.Classes.Remove("invalid");
                row.Set(_custom, value);
                ScheduleCustomSave();
            };

            hex.TextChanged += (_, _) =>
            {
                if (_syncing) return;
                var value = ThemeCatalog.NormalizeHex(hex.Text);
                if (value is null)
                {
                    hex.BorderBrush = this.FindResource("ErrorText") as IBrush;
                    return;
                }

                hex.ClearValue(TextBox.BorderBrushProperty);
                _syncing = true;
                picker.Color = Color.Parse(value);
                _syncing = false;
                row.Set(_custom, value);
                ScheduleCustomSave();
            };

            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("92,Auto,Auto"), ColumnSpacing = 5, Width = 250 };
            grid.Children.Add(label);
            Grid.SetColumn(picker, 1);
            grid.Children.Add(picker);
            Grid.SetColumn(hex, 2);
            grid.Children.Add(hex);
            var rowIndex = _colorEditors.Count / 2;
            var columnIndex = _colorEditors.Count % 2;
            if (CustomColorRows.RowDefinitions.Count <= rowIndex)
                CustomColorRows.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            Grid.SetRow(grid, rowIndex);
            Grid.SetColumn(grid, columnIndex);
            CustomColorRows.Children.Add(grid);
            _colorEditors.Add((row, picker, hex));
        }

        StartFromBox.ItemsSource = ThemeCatalog.Themes.Select(t => t.Name).ToList();
        LoadCustomIntoEditors();
    }

    private void LoadCustomIntoEditors()
    {
        _syncing = true;
        foreach (var (row, picker, hex) in _colorEditors)
        {
            var value = row.Get(_custom);
            hex.Text = value;
            hex.ClearValue(TextBox.BorderBrushProperty);
            if (Color.TryParse(value, out var color))
                picker.Color = color;
        }
        _syncing = false;
        SetSelected(CustomDarkButton, !_custom.IsLight);
        SetSelected(CustomLightButton, _custom.IsLight);
    }

    // Saves (and applies, if the custom theme is in use) shortly after the last change, not on every drag step.
    private void ScheduleCustomSave()
    {
        _saveCustomTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(250), DispatcherPriority.Background, async (_, _) =>
        {
            _saveCustomTimer!.Stop();
            await _vm.SetCustomThemeAsync(Clone(_custom), makeActive: false);
        });
        _saveCustomTimer.Stop();
        _saveCustomTimer.Start();
    }

    private void OnCustomBrightnessClick(object? sender, RoutedEventArgs e)
    {
        _custom.IsLight = ReferenceEquals(sender, CustomLightButton);
        SetSelected(CustomDarkButton, !_custom.IsLight);
        SetSelected(CustomLightButton, _custom.IsLight);
        ScheduleCustomSave();
    }

    // Copies a built-in theme's colours into the editor (and into the custom theme, live if it's in use).
    private async void OnStartFromChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (StartFromBox.SelectedIndex < 0 || StartFromBox.SelectedIndex >= ThemeCatalog.Themes.Count)
            return;

        _saveCustomTimer?.Stop();
        _custom = ThemeCatalog.ToColors(ThemeCatalog.Themes[StartFromBox.SelectedIndex]);
        LoadCustomIntoEditors();
        await _vm.SetCustomThemeAsync(Clone(_custom), makeActive: false);
    }

    private async void OnUseCustomClick(object? sender, RoutedEventArgs e)
    {
        _saveCustomTimer?.Stop();
        await _vm.SetCustomThemeAsync(Clone(_custom), makeActive: true);
    }

    private static CustomThemeColors Clone(CustomThemeColors c) => new()
    {
        Accent = c.Accent, AccentAlt = c.AccentAlt, Background = c.Background, Surface = c.Surface,
        Text = c.Text, TextSecondary = c.TextSecondary, TextMuted = c.TextMuted, IsLight = c.IsLight
    };

    private async void OnCheckAppUpdatesClick(object? sender, RoutedEventArgs e)
    {
        CheckUpdatesButton.IsEnabled = false;
        try { await _vm.CheckForAppUpdateAsync(manual: true); }
        finally { CheckUpdatesButton.IsEnabled = true; }
    }

    private static int DaysOf(object? item) =>
        item is ComboBoxItem { Tag: string tag } && int.TryParse(tag, out var days) ? days : 0;

    // Picks the entry for the saved number of days; a value that isn't in the list (edited by hand) selects the nearest one.
    private void SelectCacheClearDays(int days)
    {
        var items = CacheClearBox.Items.OfType<ComboBoxItem>().ToList();
        CacheClearBox.SelectedItem = days <= 0
            ? items.First()
            : items.Where(i => DaysOf(i) > 0).OrderBy(i => Math.Abs(DaysOf(i) - days)).First();
    }

    private void SelectCatalogRefresh(int minutes)
    {
        var items = CatalogRefreshBox.Items.OfType<ComboBoxItem>().ToList();
        CatalogRefreshBox.SelectedItem = items.OrderBy(i => Math.Abs(DaysOf(i) - minutes)).First();
    }

    private async void OnCatalogRefreshChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_vm is null || CatalogRefreshBox.SelectedItem is not ComboBoxItem item)
            return;

        var minutes = DaysOf(item);
        if (minutes != _vm.CatalogRefreshMinutes)
            await _vm.SetCatalogRefreshMinutesAsync(minutes);
    }

    private async void OnCacheClearChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_vm is null || CacheClearBox.SelectedItem is not ComboBoxItem item)
            return;

        var days = DaysOf(item);
        if (days == _vm.CacheClearDays)
            return;

        await _vm.SetCacheClearDaysAsync(days);
        await RefreshCacheSizeAsync();
    }

    private async void OnKeepDownloadsChanged(object? sender, RoutedEventArgs e)
    {
        var keep = KeepDownloadsBox.IsChecked == true;
        if (keep == _vm.KeepDownloads)
            return;

        await _vm.SetKeepDownloadsAsync(keep);
        // Turning it off doesn't delete what's already stored: Clear cache does that. Say so once, in the storage status line.
        StorageStatusText.Text = keep
            ? "Downloaded mods will be kept after they're extracted."
            : "Downloaded mods will be deleted after they're extracted. Ones already stored stay until you clear the cache.";
        StorageStatusText.IsVisible = true;
    }

    private async void OnParticlesChanged(object? sender, RoutedEventArgs e)
    {
        var enabled = ParticlesBox.IsChecked == true;
        if (enabled != _vm.ParticlesEnabled)
            await _vm.SetParticlesEnabledAsync(enabled);
    }

    private async void OnAnimationsChanged(object? sender, RoutedEventArgs e)
    {
        var enabled = AnimationsBox.IsChecked == true;
        if (enabled != _vm.AnimationsEnabled)
            await _vm.SetAnimationsEnabledAsync(enabled);
    }

    private async void OnAutoUpdateChanged(object? sender, RoutedEventArgs e)
    {
        var enabled = AutoUpdateBox.IsChecked == true;
        if (enabled != _vm.AutoUpdate)
            await _vm.SetAutoUpdateAsync(enabled);
    }

    // Measured again each time the Settings tab is opened; only the latest measurement is shown.
    public void RefreshCacheSize() => _ = RefreshCacheSizeAsync();

    private int _cacheMeasure;

    private async Task RefreshCacheSizeAsync()
    {
        var run = ++_cacheMeasure;
        CacheSizeText.Text = "Cache: measuring…";
        var size = await Task.Run(AppCache.SizeBytes);
        if (run == _cacheMeasure)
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

    private static readonly FilePickerFileType BackupFileType = new("GTA 6 Mod Manager backup") { Patterns = new[] { "*.zip" } };

    private async void OnExportBackupClick(object? sender, RoutedEventArgs e)
    {
        var file = await OwnerWindow.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save backup",
            SuggestedFileName = $"GTA6-Mod-Manager-backup-{DateTime.Now:yyyy-MM-dd}.zip",
            DefaultExtension = "zip",
            FileTypeChoices = new[] { BackupFileType },
            ShowOverwritePrompt = true
        });
        var path = file?.TryGetLocalPath();
        if (path is null)
            return;

        SetBackupButtonsEnabled(false);
        var result = await _vm.ExportBackupAsync(path);
        SetBackupButtonsEnabled(true);
        if (result is null)
        {
            ShowBackupStatus(_vm.StatusMessage, "error");
            return;
        }

        var note = result.SkippedInstallerMods > 0
            ? $" {result.SkippedInstallerMods} mod(s) installed by their own installer aren't included; run those installers again after restoring."
            : string.Empty;
        ShowBackupStatus($"Saved {result.Runners} runner(s) and {result.Mods} mod(s) to {Path.GetFileName(path)} ({AppCache.FormatSize(result.Bytes)}).{note}",
            result.SkippedInstallerMods > 0 ? "warning" : "success");
    }

    private async void OnImportBackupClick(object? sender, RoutedEventArgs e)
    {
        var files = await OwnerWindow.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Restore backup",
            AllowMultiple = false,
            FileTypeFilter = new[] { BackupFileType }
        });
        var path = files.Count == 1 ? files[0].TryGetLocalPath() : null;
        if (path is null)
            return;

        BackupService.BackupSummary summary;
        try
        {
            summary = await Task.Run(() => BackupService.ReadSummary(path));
        }
        catch (Exception ex)
        {
            ShowBackupStatus($"Couldn't read {Path.GetFileName(path)}: {ex.Message}", "error");
            return;
        }

        var confirm = new ConfirmWindow(
            "Restore this backup?",
            $"Made {summary.ExportedAt.LocalDateTime:g}: {summary.Runners} runner(s) and {summary.Mods} mod(s). " +
            "They're added as new runners, so nothing you have now is changed or replaced. The backup's theme is applied too.",
            "Restore",
            "Cancel");
        if (await confirm.ShowDialog<bool?>(OwnerWindow) != true)
            return;

        SetBackupButtonsEnabled(false);
        var result = await _vm.ImportBackupAsync(path);
        SetBackupButtonsEnabled(true);
        if (result is null)
        {
            ShowBackupStatus(_vm.StatusMessage, "error");
            return;
        }

        var text = $"Restored {string.Join(", ", result.Runners)}: {result.Mods} mod(s), {result.Enabled} enabled.";
        if (result.Problems.Count > 0)
            text += "\n" + string.Join("\n", result.Problems.Take(8)) +
                    (result.Problems.Count > 8 ? $"\n…and {result.Problems.Count - 8} more (see the log)." : string.Empty);
        ShowBackupStatus(text, result.Problems.Count > 0 ? "warning" : "success");
        RefreshCloseBehavior();
    }

    private void SetBackupButtonsEnabled(bool enabled)
    {
        ExportBackupButton.IsEnabled = enabled;
        ImportBackupButton.IsEnabled = enabled;
    }

    private void ShowBackupStatus(string text, string kind)
    {
        BackupStatusText.Text = text;
        BackupStatusText.Classes.Set("success", kind == "success");
        BackupStatusText.Classes.Set("warning", kind == "warning");
        BackupStatusText.Classes.Set("error", kind == "error");
        BackupStatusText.IsVisible = true;
    }

    private void OnOpenLogsClick(object? sender, RoutedEventArgs e)
    {
        Log.Info("Opened the logs folder from Settings.");
        ShellOpen.Folder(Log.Directory);
    }

    private void OnOpenCacheFolderClick(object? sender, RoutedEventArgs e)
    {
        try { Directory.CreateDirectory(AppCache.Root); } catch { /* opening the parent still helps */ }
        ShellOpen.Folder(AppCache.Root);
    }

    private async void OnClearLogsClick(object? sender, RoutedEventArgs e)
    {
        var failed = await Task.Run(Log.Clear);
        StorageStatusText.Text = failed > 0 ? $"Logs deleted. {failed} file(s) are in use and were kept." : "Logs deleted.";
        StorageStatusText.IsVisible = true;
    }

    // Everything the app keeps in its data folder, then the app closes: what it has loaded is gone from disk.
    // Mods already placed in runner folders are left alone.
    private async void OnDeleteDataClick(object? sender, RoutedEventArgs e)
    {
        var confirm = new ConfirmWindow(
            "Delete all app data?",
            "This deletes your settings, runners, the manager's stored copies of your mods, the cache and the logs, then closes the app. " +
            "Mods already in your runner folders stay where they are, but the manager will no longer know about them.\n\n" +
            "This can't be undone. Export a backup first if you want to keep your runners.",
            "Delete everything", "Cancel");
        if (await confirm.ShowDialog<bool?>(OwnerWindow) != true)
            return;

        Log.Info("Deleting all app data from Settings."); // before: logging afterwards would recreate the folder
        var summary = await DataReset.DeleteAsync(DataDeletion.Everything);
        StorageStatusText.Text = summary;
        StorageStatusText.IsVisible = true;
        (Avalonia.Application.Current as App)?.Quit();
    }

    private void OnOpenDataFolderClick(object? sender, RoutedEventArgs e)
    {
        try { Directory.CreateDirectory(AppData.Root); } catch { /* shown as text above the button */ }
        ShellOpen.Folder(AppData.Root);
    }

    private void RefreshInstallation()
    {
        if (OperatingSystem.IsMacOS())
        {
            InstallStatusText.Text = "macOS application bundle";
            InstallButton.IsVisible = false;
            UninstallButton.IsVisible = false;
            return;
        }
        var manifest = AppInstaller.ReadManifest();
        if (AppInstaller.IsInstalled)
        {
            // Where the app is installed; another copy's version is added when it differs from this one.
            var dir = AppInstaller.InstallDirectory;
            var otherVersion = !AppInstaller.IsRunningInstalledCopy && manifest?.Version is { } v && v != AppInstaller.Version
                ? $" · v{v}"
                : string.Empty;
            InstallStatusText.Text = ShortPath(dir) + otherVersion;
            ToolTip.SetTip(InstallStatusText, dir);
            InstallButton.IsVisible = AppInstaller.CanInstall && !AppInstaller.IsRunningInstalledCopy;
            InstallButton.Content = "Update";
            UninstallButton.Content = "Uninstall";
            UninstallButton.IsVisible = true;
        }
        else if (AppInstaller.CanInstall)
        {
            InstallStatusText.Text = "Not installed";
            ToolTip.SetTip(InstallStatusText, null);
            InstallButton.IsVisible = true;
            InstallButton.Content = "Install";
            UninstallButton.Content = "Uninstall";
            UninstallButton.IsVisible = true;
        }
        else
        {
            InstallStatusText.Text = "Development build";
            ToolTip.SetTip(InstallStatusText, null);
            InstallButton.IsVisible = false;
            UninstallButton.Content = "Uninstall";
            UninstallButton.IsVisible = true;
        }
    }

    // ~/... on Linux, the full path on Windows.
    private static string ShortPath(string path)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return !OperatingSystem.IsWindows() && home.Length > 1 && path.StartsWith(home + "/", StringComparison.Ordinal)
            ? "~" + path[home.Length..]
            : path;
    }

    private async void OnInstallClick(object? sender, RoutedEventArgs e)
    {
        // Shortcut choices live in the setup window; reinstalling keeps whatever was chosen last time.
        var options = AppInstaller.ExistingOptions()
                      ?? new InstallOptions(DesktopShortcut: OperatingSystem.IsWindows(), CommandLineLink: !OperatingSystem.IsWindows());
        var setup = new SetupWindow(uninstall: false, options);
        await setup.ShowDialog<bool>(OwnerWindow);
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
        await setup.ShowDialog<bool>(OwnerWindow);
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

        ++_hoverVersion;
        if (_preview != themeId) Host?.Wave();
        _preview = null;
        await _vm.SetThemeAsync(themeId);
    }

    private Window OwnerWindow => TopLevel.GetTopLevel(this) as Window
                                  ?? throw new InvalidOperationException("Settings must be hosted inside a window.");
}
