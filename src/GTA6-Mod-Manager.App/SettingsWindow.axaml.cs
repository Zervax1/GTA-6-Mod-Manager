using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Gta6ModManager.Core.Models;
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
        AutoUpdateBox.IsChecked = vm.AutoUpdate;
        BuildCustomThemeEditor();
        DataPathText.Text = AppData.Root;
        RefreshInstallation();
        _ = RefreshCacheSizeAsync();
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
            var picker = new ColorPicker { IsAlphaEnabled = false, IsAlphaVisible = false, VerticalAlignment = VerticalAlignment.Center };
            var hex = new TextBox { Width = 110, VerticalAlignment = VerticalAlignment.Center, Watermark = "#RRGGBB" };
            var label = new TextBlock { Text = row.Label, FontSize = 13, VerticalAlignment = VerticalAlignment.Center };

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

            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("160,Auto,Auto"), ColumnSpacing = 12 };
            grid.Children.Add(label);
            Grid.SetColumn(picker, 1);
            grid.Children.Add(picker);
            Grid.SetColumn(hex, 2);
            grid.Children.Add(hex);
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

    private async void OnAppUpdateClick(object? sender, RoutedEventArgs e) => await MainWindow.ConfirmAndUpdateAppAsync(this, _vm);

    private async void OnAutoUpdateChanged(object? sender, RoutedEventArgs e)
    {
        var enabled = AutoUpdateBox.IsChecked == true;
        if (enabled != _vm.AutoUpdate)
            await _vm.SetAutoUpdateAsync(enabled);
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

    private void OnOpenLogsClick(object? sender, RoutedEventArgs e)
    {
        Log.Info("Opened the logs folder from Settings.");
        ShellOpen.Folder(Log.Directory);
    }

    private void OnOpenDataFolderClick(object? sender, RoutedEventArgs e)
    {
        try { Directory.CreateDirectory(AppData.Root); } catch { /* shown as text above the button */ }
        ShellOpen.Folder(AppData.Root);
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
                                     (OperatingSystem.IsWindows() ? "Start menu shortcut and an Apps & features entry." : "launcher entry and icon.") +
                                     " Uninstall removes the app data.";
            InstallButton.IsVisible = true;
            UninstallButton.IsVisible = true;
        }
        else
        {
            InstallStatusText.Text = "This is a development build (dotnet run). Installing is available in the standalone build from build.sh / build.ps1. Uninstall can still remove the app data.";
            InstallButton.IsVisible = false;
            UninstallButton.IsVisible = true;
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
