using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform;
using Avalonia.Threading;
using Gta6ModManager.App.Services;
using Gta6ModManager.Core.Infrastructure;

namespace Gta6ModManager.App;

public enum AppLaunchMode
{
    Normal,
    Setup,
    Uninstall
}

public partial class App : Application
{
    private IClassicDesktopStyleApplicationLifetime? _desktop;
    private MainWindow? _mainWindow;

    // Set while the app is really exiting, so the main window doesn't just hide itself.
    public static bool IsQuitting { get; private set; }

    // How this process was started: the normal app, the installer (a "...Setup" build or --setup),
    // or the uninstaller (--uninstall, which Windows' Apps & features runs).
    public static AppLaunchMode LaunchMode { get; set; } = AppLaunchMode.Normal;

    // Run by Program after the app has fully exited (e.g. start the newly installed copy).
    public static Action? RunAfterExit { get; set; }

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        Avalonia.Threading.Dispatcher.UIThread.UnhandledException += (_, e) =>
            Gta6ModManager.Core.Infrastructure.Log.Error("Unhandled error on the UI thread.", e.Exception);

        var theme = ThemeCatalog.DefaultId;
        try
        {
            var config = new ConfigStore().Load();
            ThemeCatalog.SetCustom(config.CustomTheme);
            theme = ThemeCatalog.Normalize(config.Theme);
        }
        catch
        {
            // Fall back to the GTA VI theme if the config is unreadable.
        }

        ThemeService.Apply(theme);

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            _desktop = desktop;

            if (LaunchMode != AppLaunchMode.Normal)
            {
                desktop.ShutdownMode = ShutdownMode.OnMainWindowClose;
                desktop.MainWindow = new SetupWindow(LaunchMode == AppLaunchMode.Uninstall);
                base.OnFrameworkInitializationCompleted();
                return;
            }

            // The app keeps running in the tray after its window closes, so exiting is always explicit.
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            // Logging out or shutting down the computer asks the app to exit: really exit, rather than hiding in the
            // tray, or the desktop reports the app as blocking the logout.
            desktop.ShutdownRequested += (_, e) =>
            {
                if (!e.Cancel)
                    IsQuitting = true;
            };
            _mainWindow = new MainWindow();
            desktop.MainWindow = _mainWindow;

            SetUpTrayIcon();
            SingleInstance.Listen(
                () => Dispatcher.UIThread.Post(ShowMainWindow),
                () => Dispatcher.UIThread.Post(Quit));
        }

        base.OnFrameworkInitializationCompleted();
    }

    private void SetUpTrayIcon()
    {
        var open = new NativeMenuItem("Open GTA 6 Mod Manager");
        open.Click += (_, _) => ShowMainWindow();

        var browse = new NativeMenuItem("Browse Mods");
        browse.Click += (_, _) =>
        {
            ShowMainWindow();
            _mainWindow?.ShowBrowse();
        };

        var settings = new NativeMenuItem("Settings");
        settings.Click += (_, _) =>
        {
            ShowMainWindow();
            _mainWindow?.ShowSettings();
        };

        var quit = new NativeMenuItem("Quit");
        quit.Click += (_, _) => Quit();

        var tray = new TrayIcon
        {
            Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://GTA6-Mod-Manager/Assets/icon-tray.png"))),
            ToolTipText = "GTA 6 Mod Manager",
            Menu = new NativeMenu { open, browse, settings, new NativeMenuItemSeparator(), quit }
        };
        tray.Clicked += (_, _) => ShowMainWindow();

        // The hourly background check reports here, so updates show even while the window is hidden.
        if (_mainWindow is not null)
            _mainWindow.ViewModel.BackgroundUpdatesFound += count =>
                tray.ToolTipText = count > 0 ? $"GTA 6 Mod Manager: {count} mod update(s) available" : "GTA 6 Mod Manager";

        TrayIcon.SetIcons(this, new TrayIcons { tray });
    }

    public void ShowMainWindow()
    {
        if (_mainWindow is null)
            return;

        _mainWindow.Show();
        if (_mainWindow.WindowState == WindowState.Minimized)
            _mainWindow.WindowState = WindowState.Normal;
        WindowFocus.BringToFront(_mainWindow);
    }

    public void Quit()
    {
        IsQuitting = true;
        _desktop?.Shutdown();
    }
}
