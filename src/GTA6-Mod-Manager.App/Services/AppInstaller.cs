using Gta6ModManager.Core.Infrastructure;
using System.Diagnostics;
using System.Text.Json;
using Avalonia.Platform;

namespace Gta6ModManager.App.Services;

public sealed record InstallOptions(bool DesktopShortcut, bool CommandLineLink);

public sealed class InstallManifest
{
    public string Version { get; set; } = "";
    public DateTimeOffset InstalledAt { get; set; }
    public string InstallDirectory { get; set; } = "";
    public List<string> Files { get; set; } = new();
    public string? RegistryKey { get; set; }
}

// Installs the running single-file build for the current user (no admin rights needed), and removes it again.
//   Windows: %LOCALAPPDATA%\Programs\GTA6-Mod-Manager, Start menu (+ optional desktop) shortcut, Apps & features entry.
//   Linux:   ~/.local/share/GTA6-Mod-Manager (app + icon), app-launcher entry, optional desktop shortcut and
//            ~/.local/bin/gta6-mod-manager command.
// Everything created is listed in install.json in the install folder, which is what uninstalling removes.
public static class AppInstaller
{
    public const string AppName = "GTA 6 Mod Manager";
    private const string FolderName = "GTA6-Mod-Manager";
    private const string CommandName = "gta6-mod-manager"; // shell commands are conventionally lower-case
    private const string WindowsUninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\GTA6-Mod-Manager";
    private const string ManifestName = "install.json";

    public static string Version =>
        typeof(AppInstaller).Assembly.GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "0.2.0";

    public static string InstallDirectory => OperatingSystem.IsWindows()
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", FolderName)
        : Path.Combine(Home, ".local", "share", FolderName);

    public static string ExecutableName => OperatingSystem.IsWindows() ? "GTA6-Mod-Manager.exe" : "GTA6-Mod-Manager";
    public static string InstalledExecutable => Path.Combine(InstallDirectory, ExecutableName);

    private static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    private static string ManifestPath => Path.Combine(InstallDirectory, ManifestName);

    public static bool IsInstalled => File.Exists(ManifestPath) && File.Exists(InstalledExecutable);

    public static InstallManifest? ReadManifest()
    {
        try
        {
            return File.Exists(ManifestPath) ? JsonSerializer.Deserialize<InstallManifest>(File.ReadAllText(ManifestPath)) : null;
        }
        catch
        {
            return null;
        }
    }

    // The options the current installation was made with (for updates), or null if not installed.
    public static InstallOptions? ExistingOptions()
    {
        if (!IsInstalled || ReadManifest() is not { } manifest)
            return null;

        var desktop = OperatingSystem.IsWindows()
            ? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)
            : LinuxDesktopDirectory();
        var hasDesktop = desktop is not null && manifest.Files.Any(f => f.StartsWith(desktop, StringComparison.OrdinalIgnoreCase));
        var hasCommand = manifest.Files.Any(f => f.Contains(Path.Combine(".local", "bin"), StringComparison.Ordinal));
        return new InstallOptions(hasDesktop, hasCommand);
    }

    public static bool IsRunningInstalledCopy =>
        Environment.ProcessPath is { } exe &&
        string.Equals(Path.GetFullPath(exe), Path.GetFullPath(InstalledExecutable),
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    // Only the published single-file build can copy itself; a `dotnet run` build needs the DLLs beside it.
    public static bool CanInstall =>
        !File.Exists(Path.Combine(AppContext.BaseDirectory, "GTA6-Mod-Manager.dll")) &&
        Environment.ProcessPath is not null &&
        (OperatingSystem.IsWindows() || OperatingSystem.IsLinux());

    // Setup builds are named "...Setup..." by build.sh / build.ps1; --setup forces it.
    public static bool IsSetupLaunch(string[] args) =>
        args.Contains("--setup", StringComparer.OrdinalIgnoreCase) ||
        Path.GetFileNameWithoutExtension(Environment.ProcessPath ?? "").Contains("setup", StringComparison.OrdinalIgnoreCase);

    public static bool IsUninstallLaunch(string[] args) => args.Contains("--uninstall", StringComparer.OrdinalIgnoreCase);

    public static async Task<InstallManifest> InstallAsync(InstallOptions options, Action<string> progress)
    {
        progress = Logged("Install", progress);
        Log.Info($"Installing {Version} to {InstallDirectory} (desktop shortcut: {options.DesktopShortcut}, command: {options.CommandLineLink}).");
        if (!CanInstall)
            throw new InvalidOperationException("Only the standalone build can install itself. Build it with build.sh or build.ps1.");

        // A copy running from the tray would lock the file (Windows) or keep using the old one.
        if (await SingleInstance.AskExistingToQuitAsync())
            progress("Closed the running copy of the app.");

        var source = Environment.ProcessPath!;
        Directory.CreateDirectory(InstallDirectory);
        var manifest = new InstallManifest
        {
            Version = Version,
            InstalledAt = DateTimeOffset.Now,
            InstallDirectory = InstallDirectory
        };

        progress("Copying the app…");
        if (!IsRunningInstalledCopy)
        {
            // When updating, the old app may still be closing and holding its file (Windows): retry for a while.
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    CopyReplacing(source, InstalledExecutable);
                    break;
                }
                catch (IOException) when (attempt < 20)
                {
                    await Task.Delay(500);
                }
                catch (IOException ex)
                {
                    throw new IOException($"Could not replace {InstalledExecutable}. Quit GTA 6 Mod Manager (tray icon, then Quit) and try again. ({ex.Message})", ex);
                }
            }
        }

        manifest.Files.Add(InstalledExecutable);
        var iconPath = Path.Combine(InstallDirectory, "icon.png");
        WriteAsset("icon-1024.png", iconPath);
        manifest.Files.Add(iconPath);

        if (OperatingSystem.IsWindows())
            InstallWindows(options, manifest, progress);
        else
            InstallLinux(options, manifest, iconPath, progress);

        manifest.Files.Add(ManifestPath);
        File.WriteAllText(ManifestPath, JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }));
        progress("Done.");
        return manifest;
    }

    private static void InstallWindows(InstallOptions options, InstallManifest manifest, Action<string> progress)
    {
        progress("Adding the Start menu shortcut…");
        var startMenu = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), $"{AppName}.lnk");
        CreateWindowsShortcut(startMenu);
        manifest.Files.Add(startMenu);

        if (options.DesktopShortcut)
        {
            var desktop = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), $"{AppName}.lnk");
            CreateWindowsShortcut(desktop);
            manifest.Files.Add(desktop);
        }

        if (!OperatingSystem.IsWindows())
            return;

        progress("Registering in Apps & features…");
        using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(WindowsUninstallKey);
        key.SetValue("DisplayName", AppName);
        key.SetValue("DisplayVersion", Version);
        key.SetValue("Publisher", AppName);
        key.SetValue("DisplayIcon", InstalledExecutable);
        key.SetValue("InstallLocation", InstallDirectory);
        key.SetValue("UninstallString", $"\"{InstalledExecutable}\" --uninstall");
        key.SetValue("NoModify", 1, Microsoft.Win32.RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, Microsoft.Win32.RegistryValueKind.DWord);
        key.SetValue("EstimatedSize", (int)(new FileInfo(InstalledExecutable).Length / 1024), Microsoft.Win32.RegistryValueKind.DWord);
        manifest.RegistryKey = WindowsUninstallKey;
    }

    // .lnk files are COM objects; PowerShell's WScript.Shell is the dependency-free way to write one.
    private static void CreateWindowsShortcut(string path)
    {
        static string Ps(string value) => "'" + value.Replace("'", "''") + "'";
        var script =
            "$s = (New-Object -ComObject WScript.Shell).CreateShortcut(" + Ps(path) + "); " +
            "$s.TargetPath = " + Ps(InstalledExecutable) + "; " +
            "$s.WorkingDirectory = " + Ps(InstallDirectory) + "; " +
            "$s.IconLocation = " + Ps(InstalledExecutable + ",0") + "; " +
            "$s.Description = " + Ps(AppName) + "; $s.Save()";

        var psi = new ProcessStartInfo("powershell.exe") { UseShellExecute = false, CreateNoWindow = true };
        foreach (var arg in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", script })
            psi.ArgumentList.Add(arg);

        using var process = Process.Start(psi) ?? throw new InvalidOperationException("Could not start PowerShell to create a shortcut.");
        process.WaitForExit(20000);
        if (!File.Exists(path))
            throw new InvalidOperationException($"Could not create the shortcut {path}.");
    }

    private static void InstallLinux(InstallOptions options, InstallManifest manifest, string iconPath, Action<string> progress)
    {
        if (OperatingSystem.IsWindows())
            return;

        {
            File.SetUnixFileMode(InstalledExecutable,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        }

        progress("Adding the app-launcher entry…");
        var dataHome = LinuxDataHome;

        var desktopEntry =
            "[Desktop Entry]\n" +
            "Type=Application\n" +
            $"Name={AppName}\n" +
            "Comment=Manage mods, VISE plugins and scripts for GTA VI runners\n" +
            $"Exec={DesktopExecQuote(InstalledExecutable)}\n" +
            $"Icon={DesktopValue(iconPath)}\n" +
            "Terminal=false\n" +
            "Categories=Game;Utility;\n" +
            "Keywords=GTA;mods;VISE;\n" +
            "StartupWMClass=GTA6-Mod-Manager\n";

        var launcher = LinuxLauncherPath;
        Directory.CreateDirectory(Path.GetDirectoryName(launcher)!);
        File.WriteAllText(launcher, desktopEntry);
        manifest.Files.Add(launcher);

        if (options.DesktopShortcut && LinuxDesktopDirectory() is { } desktopDir)
        {
            var shortcut = Path.Combine(desktopDir, LinuxDesktopFileName);
            File.WriteAllText(shortcut, desktopEntry);
            File.SetUnixFileMode(shortcut, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
            RunQuietly("gio", "set", shortcut, "metadata::trusted", "true"); // GNOME: allow launching
            manifest.Files.Add(shortcut);
        }

        if (options.CommandLineLink)
        {
            var bin = Path.Combine(Home, ".local", "bin");
            Directory.CreateDirectory(bin);
            var link = LinuxCommandLink;
            var existing = new FileInfo(link);
            if (existing.LinkTarget is null && (existing.Exists || Directory.Exists(link)))
            {
                // A real file or folder of the user's own with that name: leave it alone.
                progress($"Skipped the {CommandName} command: {link} already exists.");
            }
            else
            {
                if (existing.LinkTarget is not null)
                    File.Delete(link);
                File.CreateSymbolicLink(link, InstalledExecutable);
                manifest.Files.Add(link);
            }
        }

        RunQuietly("update-desktop-database", Path.Combine(dataHome, "applications"));
    }

    private static string? LinuxDesktopDirectory()
    {
        try
        {
            var psi = new ProcessStartInfo("xdg-user-dir", "DESKTOP") { RedirectStandardOutput = true, UseShellExecute = false };
            using var process = Process.Start(psi);
            var dir = process?.StandardOutput.ReadToEnd().Trim();
            process?.WaitForExit(3000);
            if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir) && dir != Home)
                return dir;
        }
        catch
        {
        }

        var fallback = Path.Combine(Home, "Desktop");
        return Directory.Exists(fallback) ? fallback : null;
    }

    private static StringComparer PathComparer => OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private static string LinuxDataHome =>
        Environment.GetEnvironmentVariable("XDG_DATA_HOME") is { Length: > 0 } xdg && Path.IsPathRooted(xdg) ? xdg : Path.Combine(Home, ".local", "share");

    private static string LinuxDesktopFileName => $"{FolderName}.desktop";
    private static string LinuxLauncherPath => Path.Combine(LinuxDataHome, "applications", LinuxDesktopFileName);
    private static string LinuxDefaultLauncherPath => Path.Combine(Home, ".local", "share", "applications", LinuxDesktopFileName);
    private static string LinuxCommandLink => Path.Combine(Home, ".local", "bin", CommandName);

    // Every path the installer can create; uninstalling deletes nothing outside this list.
    private static HashSet<string> KnownInstallPaths()
    {
        var paths = new HashSet<string>(PathComparer)
        {
            InstalledExecutable,
            Path.Combine(InstallDirectory, "icon.png"),
            ManifestPath
        };

        if (OperatingSystem.IsWindows())
        {
            paths.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), $"{AppName}.lnk"));
            paths.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), $"{AppName}.lnk"));
        }
        else
        {
            paths.Add(LinuxLauncherPath);
            paths.Add(LinuxDefaultLauncherPath);
            if (LinuxDesktopDirectory() is { } desktop)
                paths.Add(Path.Combine(desktop, LinuxDesktopFileName));
            // The command is only removed while it is still a link (see InstallLinux).
            if (new FileInfo(LinuxCommandLink).LinkTarget is not null)
                paths.Add(LinuxCommandLink);
        }

        return paths;
    }

    // Desktop Entry spec: string values escape backslashes; a quoted Exec argument first escapes
    // the characters " ` $ and backslash, and a literal % is written %%.
    private static string DesktopValue(string value) =>
        value.Replace("\\", "\\\\").Replace("\n", " ").Replace("\r", " ");

    private static string DesktopExecQuote(string path)
    {
        var inner = path.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("`", "\\`").Replace("$", "\\$");
        return DesktopValue("\"" + inner + "\"").Replace("%", "%%");
    }

    // Removes everything install.json lists. When this is the installed copy, the folder itself is
    // removed after the app exits (Windows can't delete a running .exe).
    // Every step the installer reports also goes to the log.
    private static Action<string> Logged(string what, Action<string> progress) => message =>
    {
        Log.Info($"{what}: {message}");
        progress(message);
    };

    public static async Task UninstallAsync(Action<string> progress)
    {
        progress = Logged("Uninstall", progress);
        var manifest = ReadManifest() ?? new InstallManifest { InstallDirectory = InstallDirectory, Files = { InstalledExecutable, ManifestPath } };

        if (await SingleInstance.AskExistingToQuitAsync())
            progress("Closed the running copy of the app.");

        // install.json only says which of the installer's own files were created: anything else listed
        // there (a damaged or edited manifest) is ignored, so uninstalling can never delete other files.
        var known = KnownInstallPaths();
        progress("Removing shortcuts and files…");
        var filesToRemove = manifest.Files.Append(ManifestPath);
        if (!OperatingSystem.IsWindows())
            filesToRemove = filesToRemove.Append(LinuxLauncherPath).Append(LinuxDefaultLauncherPath);

        foreach (var file in filesToRemove.Distinct(PathComparer))
        {
            if (!known.Contains(file))
                continue;

            if (OperatingSystem.IsWindows() && IsRunningInstalledCopy &&
                string.Equals(file, InstalledExecutable, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            try
            {
                if (File.Exists(file) || new FileInfo(file).LinkTarget is not null)
                    File.Delete(file);
            }
            catch
            {
                // Best effort: a shortcut the user already deleted or moved.
            }
        }

        if (OperatingSystem.IsWindows())
        {
            // Always this app's own key, never one named in install.json.
            try { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(WindowsUninstallKey, throwOnMissingSubKey: false); }
            catch { /* already gone */ }
        }

        if (!OperatingSystem.IsWindows())
        {
            var applicationsDirectories = new[]
            {
                Path.Combine(LinuxDataHome, "applications"),
                Path.Combine(Home, ".local", "share", "applications")
            }.Distinct(PathComparer);
            foreach (var applicationsDirectory in applicationsDirectories)
                RunQuietly("update-desktop-database", applicationsDirectory);
        }

        var dir = InstallDirectory; // the fixed location, not install.json's copy of it
        if (OperatingSystem.IsWindows() && IsRunningInstalledCopy)
        {
            // Wait for this process to exit, then remove the folder.
            var psi = new ProcessStartInfo("cmd.exe")
            {
                Arguments = $"/c ping -n 4 127.0.0.1 >nul & rmdir /s /q \"{dir}\"",
                UseShellExecute = false,
                CreateNoWindow = true
            };
            Process.Start(psi);
        }
        else
        {
            try
            {
                if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any())
                    Directory.Delete(dir);
            }
            catch
            {
            }
        }

        RemoveBundleExtractions();
        progress("Uninstalled.");
    }

    // Single-file builds unpack their native libraries (Skia, HarfBuzz) to ~/.net/<app> on Linux and
    // %TEMP%\.net\<app> on Windows. Remove those for this app and its Setup copies; skip any in use.
    private static void RemoveBundleExtractions()
    {
        var baseDir = Environment.GetEnvironmentVariable("DOTNET_BUNDLE_EXTRACT_BASE_DIR") is { Length: > 0 } custom
            ? custom
            : OperatingSystem.IsWindows() ? Path.Combine(Path.GetTempPath(), ".net") : Path.Combine(Home, ".net");
        if (!Directory.Exists(baseDir))
            return;

        foreach (var dir in Directory.EnumerateDirectories(baseDir))
        {
            var name = Path.GetFileName(dir);
            if (!name.StartsWith("GTA6-Mod-Manager", StringComparison.OrdinalIgnoreCase) &&
                !name.StartsWith("Gta6ModManager", StringComparison.OrdinalIgnoreCase) &&
                !name.StartsWith("GTA6ModManager-Setup", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            try { Directory.Delete(dir, recursive: true); }
            catch { /* the running app's own copy on Windows */ }
        }
    }

    // On Linux a running executable can't be overwritten in place ("text file busy"), but it can be
    // replaced: write a new file next to it and rename it over the old one.
    private static void CopyReplacing(string source, string target)
    {
        if (OperatingSystem.IsWindows())
        {
            File.Copy(source, target, overwrite: true);
            return;
        }

        var temp = target + ".new";
        File.Copy(source, temp, overwrite: true);
        File.Move(temp, target, overwrite: true);
    }

    public static void LaunchInstalled()
    {
        Process.Start(new ProcessStartInfo(InstalledExecutable) { UseShellExecute = false, WorkingDirectory = InstallDirectory });
    }

    private static void WriteAsset(string assetName, string path)
    {
        using var stream = AssetLoader.Open(new Uri($"avares://GTA6-Mod-Manager/Assets/{assetName}"));
        using var file = File.Create(path);
        stream.CopyTo(file);
    }

    private static void RunQuietly(string fileName, params string[] args)
    {
        try
        {
            var psi = new ProcessStartInfo(fileName) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true };
            foreach (var arg in args)
                psi.ArgumentList.Add(arg);
            using var process = Process.Start(psi);
            process?.WaitForExit(5000);
        }
        catch
        {
            // Optional desktop helpers that may not exist on this distro.
        }
    }
}
