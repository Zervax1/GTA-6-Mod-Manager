using System.Text.Json;
using System.Text.Json.Serialization;
using Gta6ModManager.Core.Models;

namespace Gta6ModManager.Core.Infrastructure;

public sealed class ConfigStore
{
    public string ConfigPath { get; }

    public const string AppFolderName = "GTA6-Mod-Manager";
    public const string ManagedFolderName = "_GTA6-Mod-Manager";

    // Names used before the rename to GTA6-Mod-Manager; existing data is moved over on first load.
    private const string LegacyAppFolderName = "Gta6ModManager";
    private const string LegacyManagedFolderName = "_gta6_mod_manager";

    // The user's preferences, in settings.json. A config path given for tests keeps its settings.json next to it.
    public UserSettingsStore Settings { get; }

    public ConfigStore(string? configPath = null)
    {
        if (configPath is null)
        {
            MoveLegacyAppData();
            MakePrivate(GetDefaultAppDataDir());
        }
        ConfigPath = configPath ?? Path.Combine(GetDefaultAppDataDir(), "config.json");
        Settings = new UserSettingsStore(configPath is null
            ? null
            : Path.Combine(Path.GetDirectoryName(Path.GetFullPath(configPath))!, UserSettingsStore.FileName));
    }

    // Other accounts on the machine have no business reading the config, logs or temp files (Linux/macOS;
    // on Windows the runner folder is already private).
    private static void MakePrivate(string dir)
    {
        if (OperatingSystem.IsWindows())
            return;

        try
        {
            Directory.CreateDirectory(dir);
            File.SetUnixFileMode(dir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
        catch
        {
            // e.g. a filesystem without Unix permissions
        }
    }

    private static string AppDataBase
    {
        get
        {
            var baseDir = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.DoNotVerify);
            return string.IsNullOrWhiteSpace(baseDir) ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) : baseDir;
        }
    }

    public static string GetDefaultAppDataDir() => Path.Combine(AppDataBase, AppFolderName);

    private static void MoveLegacyAppData()
    {
        var legacy = Path.Combine(AppDataBase, LegacyAppFolderName);
        var current = GetDefaultAppDataDir();
        try
        {
            if (Directory.Exists(legacy) && !Directory.Exists(current))
                Directory.Move(legacy, current);
        }
        catch
        {
            // Left where it is; the app starts fresh rather than failing.
        }
    }

    // After the folder rename: point stored mod paths at the new folders, and rename the manager's
    // folder in the app data and in each runner directory.
    private static void MigrateRenamedFolders(ManagerConfig config)
    {
        var root = GetDefaultAppDataDir();
        var legacyRoot = Path.Combine(AppDataBase, LegacyAppFolderName);
        var legacyStore = Path.Combine(root, LegacyManagedFolderName);
        var store = Path.Combine(root, ManagedFolderName);

        foreach (var file in config.Runners.SelectMany(p => p.Mods).SelectMany(m => m.Files))
        {
            var path = file.StoredPath;
            if (path.StartsWith(legacyRoot + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                path = root + path[legacyRoot.Length..];
            if (path.StartsWith(legacyStore + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                path = store + path[legacyStore.Length..];
            file.StoredPath = path;
        }

        if (!string.Equals(config.ManagedFolderName, LegacyManagedFolderName, StringComparison.Ordinal))
            return;

        config.ManagedFolderName = ManagedFolderName;
        MoveDirectory(legacyStore, store);
        foreach (var runner in config.Runners.Select(p => p.RunnerDirectory).Where(d => !string.IsNullOrWhiteSpace(d)))
            MoveDirectory(Path.Combine(runner!, LegacyManagedFolderName), Path.Combine(runner!, ManagedFolderName));
    }

    private static void MoveDirectory(string from, string to)
    {
        try
        {
            if (Directory.Exists(from) && !Directory.Exists(to))
                Directory.Move(from, to);
        }
        catch
        {
        }
    }

    public ManagerConfig Load()
    {
        var config = LoadRunners();
        if (Settings.Load() is { } settings)
        {
            config.Settings = settings;
        }
        else if (File.Exists(ConfigPath))
        {
            // First start with settings.json: the preferences read from config.json move over.
            try { Settings.Save(config.Settings); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Warn($"Could not write {Settings.SettingsPath}: {ex.Message}");
            }
        }
        return config;
    }

    private ManagerConfig LoadRunners()
    {
        if (!File.Exists(ConfigPath))
            return CreateEmptyConfig();

        var json = File.ReadAllText(ConfigPath);
        var config = JsonSerializer.Deserialize(json, CoreJsonContext.Default.ManagerConfig) ?? CreateEmptyConfig();
        MigrateLegacyConfig(config);
        MigrateRenamedFolders(config);

        // The platform isn't a choice: it follows the computer, also for a config copied from another system.
        foreach (var runner in config.Runners)
            runner.Platform = RunnerPlatforms.ForThisComputer;

        // The folder is deleted recursively on reset/uninstall, so it must be a plain name inside the runner.
        if (!PathGuard.IsPlainName(config.ManagedFolderName))
            config.ManagedFolderName = ManagedFolderName;
        return config;
    }

    public Task<ManagerConfig> LoadAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(Load());
    }

    public async Task SaveAsync(ManagerConfig config, CancellationToken cancellationToken = default)
    {
        var dir = Path.GetDirectoryName(ConfigPath);
        if (!string.IsNullOrWhiteSpace(dir))
            Directory.CreateDirectory(dir); // permissions are set once, in the constructor

        config.LegacyGameDirectory = null;
        config.LegacyMods = null;
        config.LegacyGitHubReleases = null;

        var temp = ConfigPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await using (var stream = File.Create(temp))
                await JsonSerializer.SerializeAsync(stream, config, CoreJsonContext.Default.ManagerConfig, cancellationToken);
            File.Move(temp, ConfigPath, overwrite: true);
        }
        finally { File.Delete(temp); }

        await Settings.SaveAsync(config.Settings, cancellationToken);
    }

    private static ManagerConfig CreateEmptyConfig()
    {
        var config = new ManagerConfig();
        EnsureRunners(config);
        return config;
    }

    private static void MigrateLegacyConfig(ManagerConfig config)
    {
        var hadLegacyFields = !string.IsNullOrWhiteSpace(config.LegacyGameDirectory) ||
                              config.LegacyMods is { Count: > 0 } ||
                              config.LegacyGitHubReleases is { Count: > 0 };

        if (config.Runners.Count == 0 && hadLegacyFields)
        {
            var runnerEntry = new ModRunner
            {
                Id = Guid.NewGuid().ToString("N")[..8],
                Name = "Default",
                RunnerDirectory = string.IsNullOrWhiteSpace(config.LegacyGameDirectory) ? null : Path.GetFullPath(config.LegacyGameDirectory),
                Mods = config.LegacyMods ?? new List<ModEntry>()
            };
            config.Runners.Add(runnerEntry);
            config.ActiveRunnerId = runnerEntry.Id;
        }

        var targetMods = config.Runners.FirstOrDefault(p => string.Equals(p.Id, config.ActiveRunnerId, StringComparison.OrdinalIgnoreCase))?.Mods
                         ?? config.Runners.FirstOrDefault()?.Mods ?? new List<ModEntry>();

        if (hadLegacyFields && config.LegacyGitHubReleases is { Count: > 0 })
        {
            foreach (var release in config.LegacyGitHubReleases)
            {
                var mod = !string.IsNullOrWhiteSpace(release.LinkedModId)
                    ? targetMods.FirstOrDefault(m => string.Equals(m.Id, release.LinkedModId, StringComparison.OrdinalIgnoreCase))
                    : null;

                mod ??= targetMods.FirstOrDefault(m => string.Equals(m.Name, release.Name, StringComparison.OrdinalIgnoreCase));
                if (mod is null)
                    continue;

                mod.GitHubOwner = release.Owner;
                mod.GitHubRepo = release.Repo;
                mod.GitHubRepoUrl = release.RepoUrl;
                mod.DownloadedTag = release.DownloadedTag;
                mod.DownloadedAssetName = release.DownloadedAssetName;
                mod.GithubHasAssets = release.HasAssets;
                mod.LatestTag = release.LatestTag;
                mod.LatestReleaseUrl = release.LatestReleaseUrl;
                mod.UpdateStatus = release.Status;
                mod.LastCheckedAt = release.LastCheckedAt;
                mod.LastError = release.LastError;
            }
        }

        config.LegacyGameDirectory = null;
        config.LegacyMods = null;
        config.LegacyGitHubReleases = null;
        EnsureRunners(config);

        foreach (var mod in config.Runners.SelectMany(p => p.Mods))
            MigrateSingleFileMod(mod);
    }

    // Older configs stored one file per mod in sourcePath/installedFileName.
    private static void MigrateSingleFileMod(ModEntry mod)
    {
        if (mod.Files.Count == 0 && !string.IsNullOrWhiteSpace(mod.LegacySourcePath))
        {
            var storedName = Path.GetFileName(mod.LegacySourcePath);
            var idx = storedName.IndexOf("__", StringComparison.Ordinal);
            var fallbackName = idx >= 0 && idx + 2 < storedName.Length ? storedName[(idx + 2)..] : storedName;

            mod.Files.Add(new ModFile
            {
                StoredPath = mod.LegacySourcePath,
                InstalledName = string.IsNullOrWhiteSpace(mod.LegacyInstalledFileName) ? fallbackName : mod.LegacyInstalledFileName
            });
        }

        mod.LegacySourcePath = null;
        mod.LegacyInstalledFileName = null;
    }

    private static void EnsureRunners(ManagerConfig config)
    {
        if (string.IsNullOrWhiteSpace(config.ActiveRunnerId) ||
            config.Runners.All(p => !string.Equals(p.Id, config.ActiveRunnerId, StringComparison.OrdinalIgnoreCase)))
        {
            config.ActiveRunnerId = config.Runners.FirstOrDefault()?.Id;
        }
    }
}
