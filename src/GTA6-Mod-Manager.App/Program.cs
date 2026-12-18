using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Gta6ModManager.App.Services;
using Gta6ModManager.Core.Infrastructure;

namespace Gta6ModManager.App;

internal static class Program
{
    // When this run of the app began (shown on the Logs tab).
    public static readonly DateTime StartedAt = DateTime.Now;

    [STAThread]
    public static void Main(string[] args)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) => LogCrash(e.ExceptionObject);
        TaskScheduler.UnobservedTaskException += (_, e) => LogCrash(e.Exception);

        if (args.Contains("--debug", StringComparer.OrdinalIgnoreCase))
            Log.DebugEnabled = true;

        // Headless commands (list, enable, check ...): no window, no single-instance check.
        if (CommandLine.IsCommand(args))
        {
            Environment.ExitCode = CommandLine.Run(args);
            return;
        }

        App.LaunchMode = AppInstaller.IsUninstallLaunch(args) ? AppLaunchMode.Uninstall
            : AppInstaller.IsSetupLaunch(args) ? AppLaunchMode.Setup
            : AppLaunchMode.Normal;

        Log.Info($"Starting GTA 6 Mod Manager {AppInstaller.Version} ({App.LaunchMode}) on {System.Runtime.InteropServices.RuntimeInformation.OSDescription}, " +
                 $"{System.Runtime.InteropServices.RuntimeInformation.RuntimeIdentifier}, .NET {Environment.Version}" +
                 (args.Length > 0 ? $", args: {string.Join(' ', args)}" : string.Empty));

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
        {
            Log.Info("Another copy is already running; asked it to show its window and exiting.");
            return;
        }

        try
        {
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(
                args,
                App.LaunchMode == AppLaunchMode.Normal ? ShutdownMode.OnExplicitShutdown : ShutdownMode.OnMainWindowClose);
            Log.Info("Exited normally.");
            App.RunAfterExit?.Invoke();
        }
        catch (Exception ex)
        {
            LogCrash(ex);
        }
    }

    private static int RunSilent(bool uninstall, string[] args)
    {
        static void Print(string line) => Console.WriteLine(line); // the installer logs its own steps

        try
        {
            if (uninstall)
            {
                AppInstaller.UninstallAsync(Print).GetAwaiter().GetResult();
                if (args.Contains("--delete-data", StringComparer.OrdinalIgnoreCase))
                    Console.WriteLine(DataReset.DeleteAsync(DataDeletion.Everything).GetAwaiter().GetResult());
            }
            else
            {
                // Updates keep the choices made when it was first installed.
                // --install-dir <folder> installs (or moves the installation) there.
                var dirIndex = Array.FindIndex(args, a => string.Equals(a, "--install-dir", StringComparison.OrdinalIgnoreCase));
                var installDir = dirIndex >= 0 && dirIndex + 1 < args.Length ? args[dirIndex + 1] : null;
                var options = AppInstaller.ExistingOptions() ?? new InstallOptions(
                    DesktopShortcut: args.Contains("--desktop-shortcut", StringComparer.OrdinalIgnoreCase),
                    CommandLineLink: !OperatingSystem.IsWindows());
                if (installDir is not null)
                    options = options with { Directory = installDir };
                var manifest = AppInstaller.InstallAsync(options, Print).GetAwaiter().GetResult();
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
            Log.Error(uninstall ? "Silent uninstall failed." : "Silent install failed.", ex);
            return 1;
        }
    }

    // Crashes go to the day's log like everything else (Settings → Storage → Open logs folder).
    private static void LogCrash(object? error)
    {
        var message = $"[{DateTimeOffset.Now:O}] {error}";
        Console.Error.WriteLine(message);
        Trace.WriteLine(message);
        Log.Error("Unhandled error; the app may close.", error as Exception ?? new Exception(error?.ToString()));
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
