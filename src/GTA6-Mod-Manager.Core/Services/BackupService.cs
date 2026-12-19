using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;
using Gta6ModManager.Core.Infrastructure;
using Gta6ModManager.Core.Models;

namespace Gta6ModManager.Core.Services;

// A backup is one .zip: backup.json (runners, settings, each mod's details and repository link)
// plus a copy of every stored mod file under files/. Restoring needs no internet connection, and
// covers mods added from local files as well as from repositories.
public sealed class BackupService
{
    private const string ManifestName = "backup.json";
    private const int FormatVersion = 1;
    private const long MaxManifestBytes = 16L * 1024 * 1024;
    private const long MaxTotalBytes = 8L * 1024 * 1024 * 1024;

    private readonly ModManager _manager;

    public BackupService(ModManager manager) => _manager = manager;

    public sealed record ExportResult(int Runners, int Mods, int Files, int SkippedInstallerMods, long Bytes);

    public sealed record ImportResult(
        IReadOnlyList<string> Runners,  // names of the runners created
        int Mods,
        int Enabled,
        IReadOnlyList<string> Problems); // one line per mod or runner that couldn't be fully restored

    // What the backup holds, read without restoring anything (for the confirmation prompt).
    public sealed record BackupSummary(DateTimeOffset ExportedAt, int Runners, int Mods);

    public ExportResult Export(string zipPath)
    {
        var config = _manager.Config;
        var manifest = new BackupManifest
        {
            Format = FormatVersion,
            ExportedAt = DateTimeOffset.Now,
            Theme = config.Theme,
            CustomTheme = config.CustomTheme,
            CloseToTray = config.CloseToTray
        };

        var temp = zipPath + ".partial";
        int mods = 0, files = 0, skipped = 0;
        try
        {
            using (var zip = ZipFile.Open(temp, ZipArchiveMode.Create))
            {
                for (var p = 0; p < config.Runners.Count; p++)
                {
                    var runnerEntry = config.Runners[p];
                    var backupRunner = new BackupRunner
                    {
                        Name = runnerEntry.Name,
                        RunnerDirectory = runnerEntry.RunnerDirectory,
                        Platform = runnerEntry.Platform,
                        FileKind = runnerEntry.FileKind
                    };

                    for (var m = 0; m < runnerEntry.Mods.Count; m++)
                    {
                        var mod = runnerEntry.Mods[m];
                        // Installer-run mods have no files of ours: their installer has to be run again.
                        if (mod.ManagedByInstaller || mod.Files.Count == 0)
                        {
                            skipped++;
                            backupRunner.InstallerMods.Add(mod.Name);
                            continue;
                        }

                        var backupMod = new BackupMod
                        {
                            Name = mod.Name,
                            Location = mod.Location,
                            Enabled = mod.Enabled,
                            Notes = mod.Notes,
                            RepoHost = mod.RepoHost,
                            Owner = mod.GitHubOwner,
                            Repo = mod.GitHubRepo,
                            RepoUrl = mod.GitHubRepoUrl,
                            Tag = mod.DownloadedTag,
                            AssetName = mod.DownloadedAssetName,
                            HasAssets = mod.GithubHasAssets,
                            Pinned = mod.VersionPinned,
                            NoRepository = mod.NoRepository
                        };

                        for (var f = 0; f < mod.Files.Count; f++)
                        {
                            var file = mod.Files[f];
                            if (!File.Exists(file.StoredPath))
                                throw new FileNotFoundException($"'{mod.Name}' is missing its stored file '{file.InstalledName}'. Remove or reinstall the mod, then back up again.", file.StoredPath);

                            // Entry names are numbers only, never names from the mod.
                            var entryName = $"files/{p}/{m}/{f}";
                            zip.CreateEntryFromFile(file.StoredPath, entryName, CompressionLevel.Optimal);
                            backupMod.Files.Add(new BackupFile { Entry = entryName, InstalledName = file.InstalledName, Location = file.Location });
                            files++;
                        }

                        backupRunner.Mods.Add(backupMod);
                        mods++;
                    }

                    manifest.Runners.Add(backupRunner);
                }

                var entry = zip.CreateEntry(ManifestName, CompressionLevel.Optimal);
                using var stream = entry.Open();
                JsonSerializer.Serialize(stream, manifest, CoreJsonContext.Default.BackupManifest);
            }

            File.Move(temp, zipPath, overwrite: true);
        }
        catch
        {
            try { File.Delete(temp); } catch { /* best effort */ }
            throw;
        }

        var bytes = new FileInfo(zipPath).Length;
        Log.Info($"Backup exported to {zipPath}: {manifest.Runners.Count} runner(s), {mods} mod(s), {files} file(s), {AppCache.FormatSize(bytes)}.");
        return new ExportResult(manifest.Runners.Count, mods, files, skipped, bytes);
    }

    public static BackupSummary ReadSummary(string zipPath)
    {
        using var zip = ZipFile.OpenRead(zipPath);
        var manifest = ReadManifest(zip);
        return new BackupSummary(manifest.ExportedAt, manifest.Runners.Count, manifest.Runners.Sum(p => p.Mods.Count));
    }

    // Each runner in the backup becomes a new runner (renamed if the name is taken), so nothing
    // already here is changed or overwritten. Mods are enabled again when their runner folder exists
    // on this computer and no other runner already uses it.
    public ImportResult Import(string zipPath, bool restoreTheme)
    {
        using var zip = ZipFile.OpenRead(zipPath);
        var manifest = ReadManifest(zip);

        long total = 0;
        var problems = new List<string>();
        var created = new List<string>();
        int mods = 0, enabled = 0;
        var config = _manager.Config;
        var previousActive = _manager.ActiveRunner.Id;
        var staging = Path.Combine(AppCache.TempRoot, "restore", Guid.NewGuid().ToString("N"));

        try
        {
            foreach (var backupRunner in manifest.Runners)
            {
                var existingRunners = config.Runners
                    .Where(p => !string.IsNullOrWhiteSpace(p.RunnerDirectory))
                    .Select(p => Path.GetFullPath(p.RunnerDirectory!))
                    .ToHashSet(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

                var runnerEntry = _manager.CreateRunner(UniqueRunnerName(backupRunner.Name), backupRunner.Platform, backupRunner.FileKind);
                created.Add(runnerEntry.Name);
                var runnerMods = new List<(ModEntry Mod, bool WasEnabled)>();

                foreach (var backupMod in backupRunner.Mods)
                {
                    try
                    {
                        var sources = new List<ModFileSource>();
                        foreach (var file in backupMod.Files)
                        {
                            var entry = zip.GetEntry(file.Entry)
                                        ?? throw new InvalidDataException($"the backup is missing '{file.Entry}'");
                            total += entry.Length;
                            if (total > MaxTotalBytes)
                                throw new BackupTooLargeException();

                            // Staged under a numbered path; the installed name is checked by AddMod.
                            var staged = Path.Combine(staging, sources.Count.ToString(), Guid.NewGuid().ToString("N"));
                            Directory.CreateDirectory(Path.GetDirectoryName(staged)!);
                            entry.ExtractToFile(staged);
                            sources.Add(new ModFileSource(staged, file.InstalledName, file.Location ?? backupMod.Location));
                        }

                        var mod = _manager.AddMod(sources, backupMod.Name, backupMod.Location, skipDuplicateCheck: true);
                        mod.Notes = backupMod.Notes;
                        mod.VersionPinned = backupMod.Pinned;
                        mod.NoRepository = backupMod.NoRepository;
                        if (!string.IsNullOrWhiteSpace(backupMod.Owner) && !string.IsNullOrWhiteSpace(backupMod.Repo) &&
                            RepoHosts.IsSupported(backupMod.RepoHost))
                        {
                            mod.RepoHost = RepoHosts.IsGitHub(backupMod.RepoHost) ? null : RepoHosts.Normalize(backupMod.RepoHost);
                            mod.GitHubOwner = backupMod.Owner;
                            mod.GitHubRepo = backupMod.Repo;
                            mod.GitHubRepoUrl = GitHubReleaseParser.NormalizeRepositoryUrl(backupMod.RepoHost, backupMod.Owner, backupMod.Repo);
                            mod.DownloadedTag = backupMod.Tag;
                            mod.DownloadedAssetName = backupMod.AssetName;
                            mod.GithubHasAssets = backupMod.HasAssets;
                        }

                        runnerMods.Add((mod, backupMod.Enabled));
                        mods++;
                    }
                    catch (Exception ex) when (ex is not BackupTooLargeException)
                    {
                        problems.Add($"{backupMod.Name}: {ex.Message}");
                    }
                }

                foreach (var name in backupRunner.InstallerMods)
                    problems.Add($"{name}: installed by its own installer, so run that installer again.");

                // The runner folder is set directly (not through SetRunnerDirectory), so the folder scan
                // doesn't list the restored mods' own files as extra mods.
                var runner = backupRunner.RunnerDirectory;
                if (string.IsNullOrWhiteSpace(runner) || !Directory.Exists(runner))
                {
                    if (runnerMods.Count > 0)
                        problems.Add($"Runner '{runnerEntry.Name}': its runner folder isn't on this computer, so its mods are disabled. Choose the folder in the runner's settings, then enable them.");
                    continue;
                }

                runnerEntry.RunnerDirectory = Path.GetFullPath(runner);
                if (existingRunners.Contains(runnerEntry.RunnerDirectory))
                {
                    if (runnerMods.Any(m => m.WasEnabled))
                        problems.Add($"Runner '{runnerEntry.Name}': another runner already uses {runnerEntry.RunnerDirectory}, so its mods were left disabled.");
                    continue;
                }

                foreach (var (mod, wasEnabled) in runnerMods.Where(m => m.WasEnabled))
                {
                    try
                    {
                        _manager.EnableMod(mod.Id);
                        enabled++;
                    }
                    catch (Exception ex)
                    {
                        problems.Add($"{mod.Name}: restored but not enabled ({ex.Message})");
                    }
                }
            }

            if (restoreTheme && !string.IsNullOrWhiteSpace(manifest.Theme))
            {
                config.Theme = manifest.Theme;
                if (manifest.CustomTheme is not null)
                    config.CustomTheme = manifest.CustomTheme;
                config.CloseToTray = manifest.CloseToTray;
            }
        }
        finally
        {
            AppCache.DeleteTemp(staging);
            if (config.Runners.Any(p => p.Id == previousActive))
                _manager.SwitchRunner(previousActive);
        }

        Log.Info($"Backup restored from {zipPath}: {created.Count} runner(s), {mods} mod(s), {enabled} enabled, {problems.Count} problem(s).");
        foreach (var problem in problems)
            Log.Warn("Restore: " + problem);
        return new ImportResult(created, mods, enabled, problems);
    }

    private string UniqueRunnerName(string? name)
    {
        var baseName = string.IsNullOrWhiteSpace(name) ? "Restored runner" : name.Trim();
        var taken = _manager.Config.Runners.Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!taken.Contains(baseName))
            return baseName;
        for (var i = 1; ; i++)
        {
            var candidate = i == 1 ? $"{baseName} (restored)" : $"{baseName} (restored {i})";
            if (!taken.Contains(candidate))
                return candidate;
        }
    }

    private static BackupManifest ReadManifest(ZipArchive zip)
    {
        var entry = zip.GetEntry(ManifestName)
                    ?? throw new InvalidDataException("This isn't a GTA 6 Mod Manager backup (no backup.json inside).");
        if (entry.Length > MaxManifestBytes)
            throw new InvalidDataException("The backup's backup.json is too large.");

        BackupManifest? manifest;
        using (var stream = entry.Open())
            manifest = JsonSerializer.Deserialize(stream, CoreJsonContext.Default.BackupManifest);

        if (manifest is null || manifest.Format < 1)
            throw new InvalidDataException("The backup's backup.json couldn't be read.");
        if (manifest.Format > FormatVersion)
            throw new InvalidDataException("This backup was made by a newer version of GTA 6 Mod Manager. Update the app, then try again.");
        return manifest;
    }

    private sealed class BackupTooLargeException()
        : IOException("The backup would unpack to more than 8 GB, so it wasn't restored.");

    internal sealed class BackupManifest
    {
        public int Format { get; set; }
        public DateTimeOffset ExportedAt { get; set; }
        public string? Theme { get; set; }
        public CustomThemeColors? CustomTheme { get; set; }
        public bool CloseToTray { get; set; } = true;
        [System.Text.Json.Serialization.JsonPropertyName("profiles")]
        public List<BackupRunner> Runners { get; set; } = new();
    }

    internal sealed class BackupRunner
    {
        public string Name { get; set; } = "";
        public string? RunnerDirectory { get; set; }
        public RunnerPlatform Platform { get; set; }
        public ModFileKind FileKind { get; set; }
        public List<BackupMod> Mods { get; set; } = new();
        public List<string> InstallerMods { get; set; } = new();
    }

    internal sealed class BackupMod
    {
        public string Name { get; set; } = "";
        public ModLocation Location { get; set; }
        public bool Enabled { get; set; }
        public string? Notes { get; set; }
        public string? RepoHost { get; set; }
        public string? Owner { get; set; }
        public string? Repo { get; set; }
        public string? RepoUrl { get; set; }
        public string? Tag { get; set; }
        public string? AssetName { get; set; }
        public bool HasAssets { get; set; }
        public bool Pinned { get; set; }
        public bool NoRepository { get; set; }
        public List<BackupFile> Files { get; set; } = new();
    }

    internal sealed class BackupFile
    {
        public string Entry { get; set; } = "";
        public string InstalledName { get; set; } = "";
        public ModLocation? Location { get; set; }
    }
}
