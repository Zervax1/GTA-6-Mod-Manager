using Gta6ModManager.Core.Infrastructure;
using System.Diagnostics;
using System.Text.Json;
using Avalonia.Platform;

namespace Gta6ModManager.App.Services;

// Directory: where to install; null keeps the current installation's folder (or the default).
public sealed record InstallOptions(bool DesktopShortcut, bool CommandLineLink, string? Directory = null);

public sealed class InstallManifest
{
    public string Version { get; set; } = "";
    public DateTimeOffset InstalledAt { get; set; }
    public string InstallDirectory { get; set; } = "";
    public List<string> Files { get; set; } = new();
    public string? RegistryKey { get; set; }
}

// Installs the running single-file build for the current user (no admin rights needed), and removes it again.
//   Windows: %LOCALAPPDATA%\Programs\GTA6-Mod-Manager by default, Start menu (+ optional desktop) shortcut,
//            Apps & features entry.
//   Linux:   ~/.local/share/GTA6-Mod-Manager by default (app + icon), app-launcher entry, optional desktop
//            shortcut and ~/.local/bin/gta6-mod-manager command.
// The install folder can be changed. Where it is gets recorded in the Apps & features entry (Windows) or
// the app-launcher entry (Linux), so updates and uninstalling find it; both go away on uninstall.
// Everything created is listed in install.json in the install folder, which is what uninstalling removes.
public static class AppInstaller
{
    public const string AppName = "GTA 6 Mod Manager";
    private const string FolderName = "GTA6-Mod-Manager";
    private const string CommandName = "gta6-mod-manager"; // shell commands are conventionally lower-case
    private const string WindowsUninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\GTA6-Mod-Manager";
    private const string ManifestName = "install.json";

    public static string Version =>
        typeof(AppInstaller).Assembly.GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "0.3.1";

    public static string DefaultInstallDirectory => OperatingSystem.IsWindows()
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", FolderName)
        : Path.Combine(Home, ".local", "share", FolderName);

    // The current installation's folder: the folder this copy runs from when it is the installed copy,
    // else the recorded one, else the default.
    public static string InstallDirectory => RunningInstallDirectory ?? RecordedInstallDirectory() ?? DefaultInstallDirectory;

    public static string ExecutableName => OperatingSystem.IsWindows() ? "GTA6-Mod-Manager.exe" : "GTA6-Mod-Manager";
    public static string InstalledExecutable => ExecutableIn(InstallDirectory);

    private static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    private static string ManifestPath => ManifestIn(InstallDirectory);

    private static string ExecutableIn(string dir) => Path.Combine(dir, ExecutableName);
    private static string ManifestIn(string dir) => Path.Combine(dir, ManifestName);
    private static string IconIn(string dir) => Path.Combine(dir, "icon.png");

    private const string LinuxInstallDirKey = "X-GTA6-Mod-Manager-InstallDir";

    private static string? RunningInstallDirectory =>
        Environment.ProcessPath is { } exe &&
        string.Equals(Path.GetFileName(exe), ExecutableName, StringComparison.Ordinal) &&
        Path.GetDirectoryName(Path.GetFullPath(exe)) is { } dir &&
        File.Exists(ManifestIn(dir))
            ? dir
            : null;

    private static string? RecordedInstallDirectory()
    {
        try
        {
            string? dir = null;
            if (OperatingSystem.IsWindows())
            {
                using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(WindowsUninstallKey);
                dir = key?.GetValue("InstallLocation") as string;
            }
            else
            {
                foreach (var launcher in new[] { LinuxLauncherPath, LinuxDefaultLauncherPath })
                {
                    if (!File.Exists(launcher))
                        continue;
                    var line = File.ReadLines(launcher).FirstOrDefault(l => l.StartsWith(LinuxInstallDirKey + "=", StringComparison.Ordinal));
                    if (line is not null)
                    {
                        dir = line[(LinuxInstallDirKey.Length + 1)..].Replace("\\\\", "\\");
                        break;
                    }
                }
            }

            // Only trusted when there really is an installation there.
            return dir is { Length: > 0 } && Path.IsPathFullyQualified(dir) && File.Exists(ManifestIn(dir)) ? Path.GetFullPath(dir) : null;
        }
        catch
        {
            return null;
        }
    }

    // Checks a folder chosen in the installer. A folder not already named GTA6-Mod-Manager gets one
    // inside it, so the app never shares a folder with other files. Returns the folder to use, or
    // throws with a message for the user.
    public static string ResolveInstallDirectory(string? chosen)
    {
        if (string.IsNullOrWhiteSpace(chosen))
            return InstallDirectory;

        var path = chosen.Trim();
        if (path == "~" || path.StartsWith("~/", StringComparison.Ordinal))
            path = Path.Combine(Home, path.Length > 2 ? path[2..] : string.Empty);

        if (!Path.IsPathFullyQualified(path))
            throw new ArgumentException($"'{chosen}' isn't a full folder path.");

        path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        if (!string.Equals(Path.GetFileName(path), FolderName, StringComparison.OrdinalIgnoreCase))
            path = Path.Combine(path, FolderName);

        if (File.Exists(path))
            throw new ArgumentException($"{path} is a file, not a folder.");

        // Deleting settings empties the data folder, so the app can't live inside it.
        if (IsSameOrInside(path, Gta6ModManager.Core.Infrastructure.AppData.Root))
            throw new ArgumentException("Choose a folder outside the app's data folder.");

        return path;
    }

    private static bool IsSameOrInside(string path, string folder)
    {
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var p = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        var f = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        return string.Equals(p, f, comparison) || p.StartsWith(f + Path.DirectorySeparatorChar, comparison);
    }

    private static bool SamePath(string a, string b) =>
        string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)),
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    public static bool IsInstalled => File.Exists(ManifestPath) && File.Exists(InstalledExecutable);

    public static InstallManifest? ReadManifest()
    {
        try
        {
            return File.Exists(ManifestPath) ? JsonSerializer.Deserialize(File.ReadAllText(ManifestPath), AppJsonContext.Default.InstallManifest) : null;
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
        return new InstallOptions(hasDesktop, hasCommand, InstallDirectory);
    }

    public static bool IsRunningInstalledCopy => RunningInstallDirectory is not null;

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
        var dir = ResolveInstallDirectory(options.Directory);
        var previous = IsInstalled ? InstallDirectory : null;
        Log.Info($"Installing {Version} to {dir} (desktop shortcut: {options.DesktopShortcut}, command: {options.CommandLineLink}).");
        if (!CanInstall)
            throw new InvalidOperationException("Only the standalone build can install itself. Build it with build.sh or build.ps1.");

        // A copy running from the tray would lock the file (Windows) or keep using the old one.
        if (await SingleInstance.AskExistingToQuitAsync())
            progress("Closed the running copy of the app.");

        var source = Environment.ProcessPath!;
        var exe = ExecutableIn(dir);
        try
        {
            Directory.CreateDirectory(dir);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            throw new IOException($"Can't create {dir}: {ex.Message} Choose a folder your account can write to.", ex);
        }

        var manifest = new InstallManifest
        {
            Version = Version,
            InstalledAt = DateTimeOffset.Now,
            InstallDirectory = dir
        };

        progress("Copying the app…");
        if (!SamePath(source, exe))
        {
            // When updating, the old app may still be closing and holding its file (Windows): retry for a while.
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    CopyReplacing(source, exe);
                    break;
                }
                catch (IOException) when (attempt < 20)
                {
                    await Task.Delay(500);
                }
                catch (IOException ex)
                {
                    throw new IOException($"Could not replace {exe}. Quit GTA 6 Mod Manager (tray icon, then Quit) and try again. ({ex.Message})", ex);
                }
            }
        }

        manifest.Files.Add(exe);
        var iconPath = IconIn(dir);
        WriteAsset("icon-1024.png", iconPath);
        manifest.Files.Add(iconPath);

        // install.json first: the launcher entry / registry record only count once it exists.
        manifest.Files.Add(ManifestIn(dir));
        WriteManifest(manifest, dir);

        if (OperatingSystem.IsWindows())
            InstallWindows(options, manifest, dir, progress);
        else
            InstallLinux(options, manifest, dir, iconPath, progress);

        WriteManifest(manifest, dir);

        if (previous is not null && !SamePath(previous, dir))
            RemoveOldInstallation(previous, progress);

        progress("Done.");
        return manifest;
    }

    private static void WriteManifest(InstallManifest manifest, string dir) =>
        File.WriteAllText(ManifestIn(dir), JsonSerializer.Serialize(manifest, AppJsonContext.Default.InstallManifest));

    // After moving to a new folder: the old copy's own files, and the old folder if that leaves it empty.
    private static void RemoveOldInstallation(string dir, Action<string> progress)
    {
        progress($"Removing the old copy in {dir}…");
        foreach (var file in new[] { ExecutableIn(dir), IconIn(dir), ManifestIn(dir) })
        {
            try
            {
                if (File.Exists(file))
                    File.Delete(file);
            }
            catch (Exception ex)
            {
                Log.Warn($"Couldn't remove {file} from the old install folder.", ex);
            }
        }

        try
        {
            if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any())
                Directory.Delete(dir);
        }
        catch
        {
        }
    }

    private static void InstallWindows(InstallOptions options, InstallManifest manifest, string dir, Action<string> progress)
    {
        progress("Adding the Start menu shortcut…");
        var startMenu = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), $"{AppName}.lnk");
        CreateWindowsShortcut(startMenu, dir);
        manifest.Files.Add(startMenu);

        if (options.DesktopShortcut)
        {
            var desktop = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), $"{AppName}.lnk");
            CreateWindowsShortcut(desktop, dir);
            manifest.Files.Add(desktop);
        }

        if (!OperatingSystem.IsWindows())
            return;

        progress("Registering in Apps & features…");
        using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(WindowsUninstallKey);
        key.SetValue("DisplayName", AppName);
        key.SetValue("DisplayVersion", Version);
        key.SetValue("Publisher", AppName);
        key.SetValue("DisplayIcon", ExecutableIn(dir));
        key.SetValue("InstallLocation", dir);
        key.SetValue("UninstallString", $"\"{ExecutableIn(dir)}\" --uninstall");
        key.SetValue("NoModify", 1, Microsoft.Win32.RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, Microsoft.Win32.RegistryValueKind.DWord);
        key.SetValue("EstimatedSize", (int)(new FileInfo(ExecutableIn(dir)).Length / 1024), Microsoft.Win32.RegistryValueKind.DWord);
        manifest.RegistryKey = WindowsUninstallKey;
    }

    // .lnk files are COM objects; PowerShell's WScript.Shell is the dependency-free way to write one.
    private static void CreateWindowsShortcut(string path, string dir)
    {
        var exe = ExecutableIn(dir);
        static string Ps(string value) => "'" + value.Replace("'", "''") + "'";
        var script =
            "$s = (New-Object -ComObject WScript.Shell).CreateShortcut(" + Ps(path) + "); " +
            "$s.TargetPath = " + Ps(exe) + "; " +
            "$s.WorkingDirectory = " + Ps(dir) + "; " +
            "$s.IconLocation = " + Ps(exe + ",0") + "; " +
            "$s.Description = " + Ps(AppName) + "; $s.Save()";

        var psi = new ProcessStartInfo("powershell.exe") { UseShellExecute = false, CreateNoWindow = true };
        foreach (var arg in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", script })
            psi.ArgumentList.Add(arg);

        using var process = Process.Start(psi) ?? throw new InvalidOperationException("Could not start PowerShell to create a shortcut.");
        process.WaitForExit(20000);
        if (!File.Exists(path))
            throw new InvalidOperationException($"Could not create the shortcut {path}.");
    }

    private static void InstallLinux(InstallOptions options, InstallManifest manifest, string dir, string iconPath, Action<string> progress)
    {
        if (OperatingSystem.IsWindows())
            return;

        var exe = ExecutableIn(dir);
        {
            File.SetUnixFileMode(exe,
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
            $"Exec={DesktopExecQuote(exe)}\n" +
            $"Icon={DesktopValue(iconPath)}\n" +
            "Terminal=false\n" +
            "Categories=Game;Utility;\n" +
            "Keywords=GTA;mods;VISE;\n" +
            "StartupWMClass=GTA6-Mod-Manager\n";

        // Only the app-launcher entry records the install folder; a desktop shortcut is just a copy to click.
        var launcher = LinuxLauncherPath;
        Directory.CreateDirectory(Path.GetDirectoryName(launcher)!);
        File.WriteAllText(launcher, desktopEntry + $"{LinuxInstallDirKey}={DesktopValue(dir)}\n");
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
                File.CreateSymbolicLink(link, exe);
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
    private static HashSet<string> KnownInstallPaths(string dir)
    {
        var paths = new HashSet<string>(PathComparer)
        {
            ExecutableIn(dir),
            IconIn(dir),
            ManifestIn(dir)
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

        // Looked up once: the records that say where the app is installed are deleted along the way.
        var dir = InstallDirectory;
        var exe = ExecutableIn(dir);
        var runningInstalledCopy = IsRunningInstalledCopy;
        var manifest = ReadManifest() ?? new InstallManifest { InstallDirectory = dir, Files = { exe, ManifestIn(dir) } };

        if (await SingleInstance.AskExistingToQuitAsync())
            progress("Closed the running copy of the app.");

        // install.json only says which of the installer's own files were created: anything else listed
        // there (a damaged or edited manifest) is ignored, so uninstalling can never delete other files.
        var known = KnownInstallPaths(dir);
        progress("Removing shortcuts and files…");
        var filesToRemove = manifest.Files.Append(ManifestIn(dir));
        if (!OperatingSystem.IsWindows())
            filesToRemove = filesToRemove.Append(LinuxLauncherPath).Append(LinuxDefaultLauncherPath);

        foreach (var file in filesToRemove.Distinct(PathComparer))
        {
            if (!known.Contains(file))
                continue;

            if (OperatingSystem.IsWindows() && runningInstalledCopy &&
                string.Equals(file, exe, StringComparison.OrdinalIgnoreCase))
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

        if (OperatingSystem.IsWindows() && runningInstalledCopy)
        {
            // Wait for this process to exit, then remove its .exe and the folder if that leaves it empty.
            // Never a recursive delete: the folder may have been chosen by the user.
            var psi = new ProcessStartInfo("cmd.exe")
            {
                Arguments = $"/c ping -n 4 127.0.0.1 >nul & del /f /q \"{exe}\" & rmdir \"{dir}\"",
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
