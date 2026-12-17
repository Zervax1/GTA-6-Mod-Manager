using System.Text.Json;
using System.Text.Json.Serialization;
using Gta6ModManager.Core.Models;

namespace Gta6ModManager.Core.Infrastructure;

public sealed class ConfigStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() }
    };

    public string ConfigPath { get; }

    public ConfigStore(string? configPath = null)
    {
        ConfigPath = configPath ?? Path.Combine(GetDefaultAppDataDir(), "config.json");
    }

    public static string GetDefaultAppDataDir()
    {
        var baseDir = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        if (string.IsNullOrWhiteSpace(baseDir))
            baseDir = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Path.Combine(baseDir, "Gta6ModManager");
    }

    public ManagerConfig Load()
    {
        if (!File.Exists(ConfigPath))
            return CreateEmptyConfig();

        var json = File.ReadAllText(ConfigPath);
        var config = JsonSerializer.Deserialize<ManagerConfig>(json, JsonOptions) ?? CreateEmptyConfig();
        MigrateLegacyConfig(config);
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
            Directory.CreateDirectory(dir);

        config.LegacyGameDirectory = null;
        config.LegacyMods = null;
        config.LegacyGitHubReleases = null;

        await using var stream = File.Create(ConfigPath);
        await JsonSerializer.SerializeAsync(stream, config, JsonOptions, cancellationToken);
    }

    private static ManagerConfig CreateEmptyConfig()
    {
        var config = new ManagerConfig();
        EnsureProfiles(config);
        return config;
    }

    private static void MigrateLegacyConfig(ManagerConfig config)
    {
        var hadLegacyFields = !string.IsNullOrWhiteSpace(config.LegacyGameDirectory) ||
                              config.LegacyMods is { Count: > 0 } ||
                              config.LegacyGitHubReleases is { Count: > 0 };

        if (config.Profiles.Count == 0)
        {
            var profile = new ModProfile
            {
                Id = Guid.NewGuid().ToString("N")[..8],
                Name = "Default",
                RunnerDirectory = string.IsNullOrWhiteSpace(config.LegacyGameDirectory) ? null : Path.GetFullPath(config.LegacyGameDirectory),
                Mods = config.LegacyMods ?? new List<ModEntry>()
            };
            config.Profiles.Add(profile);
            config.ActiveProfileId = profile.Id;
        }

        var targetMods = config.Profiles.FirstOrDefault(p => string.Equals(p.Id, config.ActiveProfileId, StringComparison.OrdinalIgnoreCase))?.Mods
                         ?? config.Profiles[0].Mods;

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
        EnsureProfiles(config);

        foreach (var mod in config.Profiles.SelectMany(p => p.Mods))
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

    private static void EnsureProfiles(ManagerConfig config)
    {
        if (config.Profiles.Count == 0)
        {
            var profile = new ModProfile
            {
                Id = Guid.NewGuid().ToString("N")[..8],
                Name = "Default"
            };
            config.Profiles.Add(profile);
        }

        if (string.IsNullOrWhiteSpace(config.ActiveProfileId) ||
            config.Profiles.All(p => !string.Equals(p.Id, config.ActiveProfileId, StringComparison.OrdinalIgnoreCase)))
        {
            config.ActiveProfileId = config.Profiles[0].Id;
        }
    }
}
