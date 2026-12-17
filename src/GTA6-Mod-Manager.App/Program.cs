using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Gta6ModManager.App.Services;

namespace Gta6ModManager.App;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) => LogCrash(e.ExceptionObject);
        TaskScheduler.UnobservedTaskException += (_, e) => LogCrash(e.Exception);

        App.LaunchMode = AppInstaller.IsUninstallLaunch(args) ? AppLaunchMode.Uninstall
            : AppInstaller.IsSetupLaunch(args) ? AppLaunchMode.Setup
            : AppLaunchMode.Normal;

        // Scripted install/uninstall with no window: --setup --silent / --uninstall --silent.
        if (App.LaunchMode != AppLaunchMode.Normal && args.Contains("--silent", StringComparer.OrdinalIgnoreCase))
        {
            // Off the main thread: Avalonia's setup puts a UI synchronization context there, and blocking on
            // awaits under it (with no message loop running) would deadlock.
            var uninstall = App.LaunchMode == AppLaunchMode.Uninstall;
            BuildAvaloniaApp().SetupWithoutStarting();
            Environment.ExitCode = Task.Run(() => RunSilent(uninstall, args)).GetAwaiter().GetResult();
            return;
        }

        // Already running (possibly hidden in the tray): bring that window forward instead.
        // The installer/uninstaller runs alongside it (and asks it to quit when needed).
        if (App.LaunchMode == AppLaunchMode.Normal && SingleInstance.TrySignalExisting())
            return;

        try
        {
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(
                args,
                App.LaunchMode == AppLaunchMode.Normal ? ShutdownMode.OnExplicitShutdown : ShutdownMode.OnMainWindowClose);
            App.RunAfterExit?.Invoke();
        }
        catch (Exception ex)
        {
            LogCrash(ex);
        }
    }

    private static int RunSilent(bool uninstall, string[] args)
    {
        try
        {
            if (uninstall)
            {
                AppInstaller.UninstallAsync(Console.WriteLine).GetAwaiter().GetResult();
                if (args.Contains("--delete-data", StringComparer.OrdinalIgnoreCase))
                    Console.WriteLine(DataReset.DeleteAllAsync(removeModsFromRunners: false).GetAwaiter().GetResult());
            }
            else
            {
                // Updates keep the choices made when it was first installed.
                var options = AppInstaller.ExistingOptions() ?? new InstallOptions(
                    DesktopShortcut: args.Contains("--desktop-shortcut", StringComparer.OrdinalIgnoreCase),
                    CommandLineLink: !OperatingSystem.IsWindows());
                var manifest = AppInstaller.InstallAsync(options, Console.WriteLine).GetAwaiter().GetResult();
                foreach (var file in manifest.Files)
                    Console.WriteLine($"  {file}");

                if (args.Contains("--launch", StringComparer.OrdinalIgnoreCase))
                    AppInstaller.LaunchInstalled();
            }

            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
    }

    private static void LogCrash(object? error)
    {
        var message = $"[{DateTimeOffset.Now:O}] {error}";
        Console.Error.WriteLine(message);
        Trace.WriteLine(message);

        try
        {
            var path = Path.Combine(Gta6ModManager.Core.Infrastructure.ConfigStore.GetDefaultAppDataDir(), "crash.log");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.AppendAllText(path, message + Environment.NewLine);
        }
        catch
        {
            // Logging must never make a crash worse.
        }
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
