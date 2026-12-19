using System.Security.Cryptography;
using Gta6ModManager.Core.Infrastructure;
using Gta6ModManager.Core.Models;

namespace Gta6ModManager.Core.Services;

public sealed class DuplicateModException : InvalidOperationException
{
    public DuplicateModException(string message) : base(message) { }
}

// A file to add to a mod: where it is now, and the file name it gets in the target folder.
public sealed record ModFileSource(string SourcePath, string InstalledName, ModLocation? Location = null);

public sealed partial class ModManager
{
    private readonly ConfigStore _store;
    private ManagerConfig _config = new();

    public ModManager(ConfigStore? store = null)
    {
        _store = store ?? new ConfigStore();
    }

    public ManagerConfig Config => _config;
    public string ConfigPath => _store.ConfigPath;

    private readonly ModRunner _emptyRunner = new() { Id = string.Empty, Name = "No runner installed" };

    public ModRunner ActiveRunner =>
        _config.Runners.FirstOrDefault(p => string.Equals(p.Id, _config.ActiveRunnerId, StringComparison.OrdinalIgnoreCase))
        ?? _config.Runners.FirstOrDefault() ?? _emptyRunner;

    // Runner that runner-specific operations act on. Normally the active runner, but
    // InRunner() can point it at another one (e.g. editing a non-active runner's runner).
    private ModRunner? _scopedRunner;
    private ModRunner Current => _scopedRunner ?? ActiveRunner;

    private List<ModEntry> Mods => Current.Mods;

    private T InRunner<T>(string? runnerId, Func<T> action)
    {
        if (string.IsNullOrWhiteSpace(runnerId))
            return action();

        var runnerEntry = GetRunner(runnerId);
        var previous = _scopedRunner;
        _scopedRunner = runnerEntry;
        try { return action(); }
        finally { _scopedRunner = previous; }
    }

    public ModRunner GetRunner(string id) =>
        _config.Runners.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase))
        ?? throw new KeyNotFoundException($"Runner not found: {id}");

    public async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        _config = await _store.LoadAsync(cancellationToken);
        RecoverInstall();
        foreach (var runnerEntry in _config.Runners)
            CheckDetectedExe(runnerEntry);
    }

    private readonly List<(string Root, List<ModFile> Files)> _obsoleteRevisions = new();
    private readonly SemaphoreSlim _saveLock = new(1);

    public async Task SaveAsync(CancellationToken cancellationToken = default)
    {
        await _saveLock.WaitAsync(cancellationToken);
        try
        {
            var obsolete = _obsoleteRevisions.ToArray();
            await _store.SaveAsync(_config, cancellationToken);
            foreach (var revision in obsolete)
            {
                foreach (var file in revision.Files.Where(f => PathGuard.IsInside(revision.Root, f.StoredPath)))
                {
                    File.Delete(file.StoredPath);
                    PathGuard.RemoveEmptyParents(revision.Root, file.StoredPath);
                }
                _obsoleteRevisions.Remove(revision);
            }
        }
        finally { _saveLock.Release(); }
    }

    // Runners
    public IReadOnlyList<ModRunner> ListRunners() => _config.Runners.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList();

    public ModRunner CreateRunner(
        string name,
        RunnerPlatform platform = RunnerPlatform.Windows,
        ModFileKind fileKind = ModFileKind.Windows)
    {
        var trimmed = name?.Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
            throw new ArgumentException("Runner name cannot be empty.", nameof(name));
        if (_config.Runners.Any(p => string.Equals(p.Name, trimmed, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException($"A runner named '{trimmed}' already exists.");

        var runnerEntry = new ModRunner
        {
            Id = Guid.NewGuid().ToString("N")[..8],
            Name = trimmed,
            Platform = platform,
            FileKind = ResolveFileKind(platform, fileKind),
            IsCustom = true
        };
        _config.Runners.Add(runnerEntry);
        _config.ActiveRunnerId = runnerEntry.Id;
        Log.Info($"Created runner '{runnerEntry.Name}' ({runnerEntry.Id}, {platform}).");
        return runnerEntry;
    }

    public ModRunner UpdateRunner(
        string id,
        string name,
        RunnerPlatform platform,
        ModFileKind fileKind)
    {
        var runnerEntry = GetRunner(id);

        var trimmed = name?.Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
            throw new ArgumentException("Runner name cannot be empty.", nameof(name));
        if (_config.Runners.Any(p => !ReferenceEquals(p, runnerEntry) && string.Equals(p.Name, trimmed, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException($"A runner named '{trimmed}' already exists.");

        if (runnerEntry.Name != trimmed || runnerEntry.Platform != platform)
            Log.Info($"Updated runner '{runnerEntry.Name}' ({runnerEntry.Id}): name '{trimmed}', {platform}.");
        runnerEntry.Name = trimmed;
        runnerEntry.Platform = platform;
        runnerEntry.FileKind = ResolveFileKind(platform, fileKind);
        return runnerEntry;
    }

    // Windows and Proton runners both load Windows mod files.
    private static ModFileKind ResolveFileKind(RunnerPlatform platform, ModFileKind requested) => ModFileKind.Windows;

    public void SwitchRunner(string id)
    {
        if (_config.Runners.All(p => !string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase)))
            throw new KeyNotFoundException($"Runner not found: {id}");
        if (!string.Equals(_config.ActiveRunnerId, id, StringComparison.OrdinalIgnoreCase))
            Log.Info($"Selected runner '{GetRunner(id).Name}' ({id}).");
        _config.ActiveRunnerId = id;
    }

    public void DeleteRunner(string id)
    {

        var runnerEntry = GetRunner(id);

        _config.Runners.Remove(runnerEntry);
        Log.Info($"Deleted runner '{runnerEntry.Name}' ({id}) and its list of {runnerEntry.Mods.Count} mod(s).");
        if (string.Equals(_config.ActiveRunnerId, id, StringComparison.OrdinalIgnoreCase))
            _config.ActiveRunnerId = _config.Runners.FirstOrDefault()?.Id;
    }

    // Returns the number of existing mod files that were adopted from the runner's folders.
    public int SetRunnerDirectory(string runnerDirectory, string? runnerId = null)
    {
        if (string.IsNullOrWhiteSpace(runnerDirectory))
            throw new ArgumentException("Runner directory cannot be empty.", nameof(runnerDirectory));

        var full = Path.GetFullPath(runnerDirectory);
        if (!Directory.Exists(full))
            throw new DirectoryNotFoundException($"Runner directory does not exist: {full}");

        if (_config.Runners.Count == 0 && string.IsNullOrWhiteSpace(runnerId))
            CreateRunner(Path.GetFileName(full.TrimEnd(Path.DirectorySeparatorChar)));

        return InRunner(runnerId, () =>
        {
            Current.RunnerDirectory = full;
            Log.Info($"Game folder of '{Current.Name}' set to {full}.");
            ApplyDetectedExe(Current);

            // Find an existing mods folder inside the selected runner; create one if absent.
            // Scanning is idempotent (duplicates are filtered), so re-selecting the same runner
            // also adopts any files the user added manually.
            return ScanAll();
        });
    }

    // Scans every runner's folders, not only the selected one, so mods already in any runner's folder are listed.
    public int ScanAllRunners()
    {
        var added = 0;
        foreach (var runnerEntry in _config.Runners.ToList())
        {
            try { added += InRunner(runnerEntry.Id, ScanAll); }
            catch (Exception ex) { Log.Warn($"Could not scan the folders of '{runnerEntry.Name}': {ex.Message}"); }
        }
        return added;
    }

    // Adopts untracked files from the mods folder, and from VISE's plugins/scripts folders when VISE is installed.
    public int ScanAll()
    {
        if (!IsRunnerConfigured)
            return 0;

        var hashes = CreateScanHashes();
        var added = ScanExistingMods(ModLocation.Mods, hashes);
        if (HasViseCore)
        {
            added += ScanExistingMods(ModLocation.Plugins, hashes);
            added += ScanExistingMods(ModLocation.Scripts, hashes);
        }

        if (added > 0)
            Log.Info($"Found {added} untracked mod file(s) in the folders of '{Current.Name}' and added them to its list.");
        else
            Log.Debug($"Scanned the folders of '{Current.Name}': nothing new.");
        return added;
    }

    // Theme ids are validated by the UI's ThemeCatalog; Core only stores the value.
    public void SetTheme(string theme)
    {
        var value = theme?.Trim().ToLowerInvariant();
        _config.Theme = string.IsNullOrWhiteSpace(value) ? "gta6" : value;
    }

    public void SetCloseToTray(bool closeToTray) => _config.CloseToTray = closeToTray;

    public void SetKeepDownloads(bool keep) => _config.KeepDownloads = keep;

    public void SetLibrarySort(string column, bool descending)
    {
        _config.LibrarySort = column;
        _config.LibrarySortDescending = descending;
    }

    public void SetProton(string id, string? protonPath, string? command, string? environment)
    {
        var runnerEntry = GetRunner(id);
        runnerEntry.ProtonPath = string.IsNullOrWhiteSpace(protonPath) ? null : protonPath.Trim();
        runnerEntry.ProtonCommand = string.IsNullOrWhiteSpace(command) ? null : command.Trim();
        runnerEntry.ProtonEnvironment = string.IsNullOrWhiteSpace(environment) ? null : environment.Trim();
        Log.Debug($"Proton settings of '{runnerEntry.Name}': {runnerEntry.ProtonPath ?? "no Proton"}; command {runnerEntry.ProtonCommand ?? "(none)"}.");
    }

    public void SetProtonDebugLog(string id, bool on)
    {
        var runnerEntry = GetRunner(id);
        if (runnerEntry.ProtonDebugLog == on)
            return;
        runnerEntry.ProtonDebugLog = on;
        Log.Info($"Proton debug log for '{runnerEntry.Name}' turned {(on ? "on" : "off")}.");
    }

    // A path the user typed or chose. For a known runner, one other than the detected exe is kept as theirs (switching the
    // game folder or the launcher no longer changes it); an empty one goes back to the detected exe.
    public void SetRunnerExePath(string id, string? path)
    {
        var runnerEntry = GetRunner(id);
        var value = string.IsNullOrWhiteSpace(path) ? null : path.Trim();
        var detected = KnownRunners.Detect(runnerEntry)?.ExeFor(runnerEntry.UseLauncher);
        if (detected is not null && (value is null || SamePath(value, detected)))
        {
            runnerEntry.RunnerExeCustom = false;
            ApplyDetectedExe(runnerEntry);
            return;
        }

        runnerEntry.RunnerExeCustom = detected is not null;
        ChangeExe(runnerEntry, value);
    }

    // Known runners: Play starts the launcher, or the game exe.
    public void SetUseLauncher(string id, bool useLauncher)
    {
        var runnerEntry = GetRunner(id);
        if (runnerEntry.UseLauncher == useLauncher)
            return;
        runnerEntry.UseLauncher = useLauncher;
        Log.Info($"'{runnerEntry.Name}' now starts {(useLauncher ? "its launcher" : "the game exe directly")}.");
        ApplyDetectedExe(runnerEntry);
    }

    // Fills in a known runner's exe from its game folder (the launcher or the game exe), unless the user set their own.
    public void ApplyDetectedExe(ModRunner runnerEntry)
    {
        if (runnerEntry.RunnerExeCustom || KnownRunners.Detect(runnerEntry) is not { } known)
            return;
        var exe = known.ExeFor(runnerEntry.UseLauncher);
        if (runnerEntry.RunnerExePath is null || !SamePath(runnerEntry.RunnerExePath, exe))
        {
            ChangeExe(runnerEntry, exe);
            Log.Info($"Detected {known.Name}: '{runnerEntry.Name}' starts {exe}.");
        }
    }

    // On load: a known runner with no exe gets the detected one; one whose exe is neither of the detected ones was set by
    // hand (before detection existed) and is kept.
    private static void CheckDetectedExe(ModRunner runnerEntry)
    {
        if (runnerEntry.RunnerExeCustom || KnownRunners.Detect(runnerEntry) is not { } known)
            return;
        if (runnerEntry.RunnerExePath is null)
        {
            runnerEntry.RunnerExePath = known.ExeFor(runnerEntry.UseLauncher);
            return;
        }

        if (SamePath(runnerEntry.RunnerExePath, known.GameExe))
            runnerEntry.UseLauncher = false;
        else if (known.LauncherExe is not null && SamePath(runnerEntry.RunnerExePath, known.LauncherExe))
            runnerEntry.UseLauncher = true;
        else
            runnerEntry.RunnerExeCustom = true;
    }

    // Sets the exe, and moves the Proton command along with it while it is still the one the form wrote for the old exe.
    private static void ChangeExe(ModRunner runnerEntry, string? exe)
    {
        var old = runnerEntry.RunnerExePath;
        if (old == exe)
            return;
        Log.Info($"Runner exe of '{runnerEntry.Name}' set to {exe ?? "(none)"}.");
        runnerEntry.RunnerExePath = exe;
        if (old is not null && exe is not null && runnerEntry.ProtonCommand == RunnerLauncher.DefaultProtonCommand(old))
            runnerEntry.ProtonCommand = RunnerLauncher.DefaultProtonCommand(exe);
    }

    public void SetCatalogRefreshMinutes(int minutes) => _config.CatalogRefreshMinutes = Math.Clamp(minutes, 0, 24 * 60);

    public void SetCacheClearDays(int days) => _config.CacheClearDays = Math.Clamp(days, 0, 365);

    public string GetManagedModsDir()
    {
        var appDir = Path.GetDirectoryName(_store.ConfigPath) ?? ConfigStore.GetDefaultAppDataDir();
        var dir = Path.Combine(appDir, _config.ManagedFolderName, "runners", Current.Id, "mods");
        Directory.CreateDirectory(dir);
        return dir;
    }

    // mods/ (any casing) for Mods; VISE's plugins/ and scripts/ next to the runner executable otherwise.
    public string GetTargetDirectory(ModLocation location)
    {
        EnsureRunnerDirectory();
        return FindTargetDirectory(Current.RunnerDirectory!, location, create: true)!;
    }

    // When uninstalling with data deletion: takes every mod of every runner out of its runner folders (as Remove does),
    // then removes the manager's own folder from each runner. Returns how many mods were removed.
    public int RemoveAllModsFromRunners()
    {
        var removed = 0;
        foreach (var runnerEntry in _config.Runners.ToList())
        {
            InRunner(runnerEntry.Id, () =>
            {
                Log.Info($"Uninstall: removing {Mods.Count} mod(s) of '{runnerEntry.Name}' from {runnerEntry.RunnerDirectory ?? "(no folder)"}: {string.Join(", ", Mods.Select(m => m.Name))}.");
                foreach (var mod in Mods.ToList())
                {
                    try
                    {
                        RemoveMod(mod.Id, deleteInstalled: true);
                        removed++;
                    }
                    catch
                    {
                        // Keep going: one locked file shouldn't stop the rest.
                    }
                }

                if (IsRunnerConfigured && Directory.Exists(Current.RunnerDirectory))
                {
                    var managed = Path.Combine(Current.RunnerDirectory!, _config.ManagedFolderName);
                    try { if (Directory.Exists(managed)) Directory.Delete(managed, recursive: true); }
                    catch { /* best effort */ }
                }

                return 0;
            });
        }

        return removed;
    }

    public string GetRunManagedDir()
    {
        EnsureRunnerDirectory();
        var dir = Path.Combine(Current.RunnerDirectory!, _config.ManagedFolderName);
        Directory.CreateDirectory(dir);
        return dir;
    }

    public ModEntry AddMod(
        IReadOnlyList<ModFileSource> files,
        string? name,
        ModLocation location = ModLocation.Mods,
        bool markInstalled = false,
        bool skipDuplicateCheck = false)
    {
        if (string.IsNullOrEmpty(Current.Id))
            throw new InvalidOperationException("Add a runner before adding mods.");
        var sources = NormalizeSources(files, location);

        if (!skipDuplicateCheck && TryFindDuplicateMod(sources, location, out var duplicate, out var reason))
            throw new DuplicateModException(reason ?? $"Duplicate mod detected: {duplicate?.Name}");

        if (!markInstalled)
        {
            foreach (var source in sources)
                if (ConflictOwner(source.Location ?? location, source.InstalledName, null) is { } owner)
                    throw new DuplicateModException($"{source.InstalledName} belongs to {owner}.");
        }

        var id = _installId ?? Guid.NewGuid().ToString("N")[..8];
        var entry = new ModEntry
        {
            Id = id,
            Name = string.IsNullOrWhiteSpace(name) ? Path.GetFileNameWithoutExtension(sources[0].InstalledName) : name.Trim(),
            Type = ClassifyMod(sources.Select(f => f.InstalledName)),
            Location = sources[0].Location ?? location,
            Files = StoreFiles(id, sources),
            Enabled = markInstalled
        };

        if (markInstalled)
        {
            var index = ReadManagedIndex();
            foreach (var file in entry.Files)
                MarkManagedTarget(index, IndexKey(FileLocation(entry, file), file.InstalledName), id);
            WriteManagedIndex(index);
        }

        Mods.Add(entry);
        var targetFolders = string.Join(" and ", entry.Files.Select(f => LocationFolderName(FileLocation(entry, f))).Distinct());
        Log.Info($"Added mod '{entry.Name}' ({entry.Id}) to {targetFolders}/: {string.Join(", ", entry.Files.Select(f => f.InstalledName))}");
        return entry;
    }

    // A mod whose own installer put its files in place: listed and update-checked, with no files of its own.
    public ModEntry AddInstallerMod(string name, string installerName, ModLocation location = ModLocation.Mods)
    {
        var entry = new ModEntry
        {
            Id = Guid.NewGuid().ToString("N")[..8],
            Name = string.IsNullOrWhiteSpace(name) ? Path.GetFileNameWithoutExtension(installerName) : name.Trim(),
            Type = ModType.Other,
            Location = location,
            Files = new List<ModFile>(),
            Enabled = true,
            ManagedByInstaller = true,
            Notes = $"Installed by running {installerName}."
        };

        Mods.Add(entry);
        return entry;
    }

    // Index keys of every file currently in mods/, plugins/ and scripts/, taken before an installer runs.
    public HashSet<string> SnapshotTargetFiles()
    {
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!IsRunnerConfigured)
            return keys;

        foreach (var location in new[] { ModLocation.Mods, ModLocation.Plugins, ModLocation.Scripts })
        {
            var dir = FindTargetDirectory(Current.RunnerDirectory!, location, create: false);
            if (dir is null || !Directory.Exists(dir))
                continue;
            foreach (var file in Directory.EnumerateFiles(dir))
                keys.Add(IndexKey(location, Path.GetFileName(file)));
        }

        return keys;
    }

    // After the installer exits: whatever is new since the snapshot belongs to this mod.
    public int RecordInstallerFiles(string id, HashSet<string> before)
    {
        var mod = GetMod(id);
        var added = SnapshotTargetFiles().Where(k => !before.Contains(k)).ToList();
        foreach (var key in added)
        {
            if (!mod.InstallerFiles.Contains(key, StringComparer.OrdinalIgnoreCase))
                mod.InstallerFiles.Add(key);
        }

        return added.Count;
    }

    // Splits an index key back into its folder and file name.
    public static (ModLocation Location, string FileName) ParseIndexKey(string key)
    {
        foreach (var location in new[] { ModLocation.Plugins, ModLocation.Scripts })
        {
            var prefix = LocationFolderName(location) + "/";
            if (key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return (location, key[prefix.Length..]);
        }

        return (ModLocation.Mods, key);
    }

    public void MarkInstalledByInstaller(string id, string installerName)
    {
        var mod = GetMod(id);
        mod.Notes = $"Installed by running {installerName}.";
        if (mod.Files.Count == 0)
        {
            mod.ManagedByInstaller = true;
            mod.Enabled = true;
        }
    }

    private static List<ModFileSource> NormalizeSources(IReadOnlyList<ModFileSource> files, ModLocation defaultLocation)
    {
        if (files.Count == 0)
            throw new ArgumentException("A mod needs at least one file.", nameof(files));

        var result = new List<ModFileSource>();
        foreach (var file in files)
        {
            var full = Path.GetFullPath(file.SourcePath);
            if (!File.Exists(full))
                throw new FileNotFoundException("Mod file not found.", full);

            // Installed names are paths relative to the destination folder ("MyMod/config/x.ini"),
            // so files from an archive keep their folders.
            string installedName;
            if (string.IsNullOrWhiteSpace(file.InstalledName))
                installedName = Path.GetFileName(full);
            else
                installedName = PathGuard.NormalizeRelative(file.InstalledName)
                                ?? throw new InvalidOperationException($"'{file.InstalledName}' isn't a valid file name or path.");

            var location = file.Location ?? defaultLocation;
            if (result.Any(r => r.Location == location && string.Equals(r.InstalledName, installedName, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException($"Two files in this mod would be installed as '{installedName}'.");

            result.Add(new ModFileSource(full, installedName, location));
        }

        return result;
    }

    // Copies the files into the manager's store, one folder per mod.
    private List<ModFile> StoreFiles(string modId, IReadOnlyList<ModFileSource> sources)
    {
        var storeDir = Path.Combine(GetManagedModsDir(), modId);
        Directory.CreateDirectory(storeDir);

        var stored = new List<ModFile>();
        foreach (var source in sources)
        {
            var storedName = $"{LocationFolderName(source.Location ?? ModLocation.Mods)}/{source.InstalledName}";
            var storedPath = PathGuard.CombineRelative(storeDir, storedName);
            Directory.CreateDirectory(Path.GetDirectoryName(storedPath)!);
            CopyWithAvHint(source.SourcePath, storedPath, source.InstalledName);
            stored.Add(new ModFile { StoredPath = storedPath, InstalledName = source.InstalledName, Location = source.Location });
        }

        return stored;
    }

    private const string AntivirusHint =
        "Your antivirus may have quarantined it. Open Windows Security > Virus & threat protection > Protection history, " +
        "restore the file only if you trust where the mod came from, and consider excluding the mod folders, then re-add the mod.";

    private static bool IsNativeBinary(string name) =>
        Path.GetExtension(name).ToLowerInvariant() is ".dll" or ".asi" or ".exe";

    // ERROR_VIRUS_INFECTED (225) and ERROR_VIRUS_DELETED (226): Windows refused the file because a scanner flagged it.
    private static bool IsAntivirusBlock(IOException ex) => (ex.HResult & 0xFFFF) is 225 or 226;

    private static void CopyWithAvHint(string source, string dest, string name)
    {
        try
        {
            File.Copy(source, dest, overwrite: true);
        }
        catch (IOException ex) when (IsAntivirusBlock(ex))
        {
            throw new IOException($"Windows blocked '{name}' because it was flagged as a threat. {AntivirusHint}", ex);
        }
        catch (FileNotFoundException) when (IsNativeBinary(name))
        {
            throw new FileNotFoundException($"'{name}' disappeared while it was being copied. {AntivirusHint}", source);
        }
    }

    // The mod's type is that of its most "important" file: binaries first, then scripts.
    private static ModType ClassifyMod(IEnumerable<string> fileNames)
    {
        var types = fileNames.Select(ModClassifier.Classify).ToList();
        foreach (var preferred in new[] { ModType.AsiPlugin, ModType.NativeDll, ModType.NativeLibrary, ModType.Script })
        {
            if (types.Contains(preferred))
                return preferred;
        }

        return types.FirstOrDefault(ModType.Other);
    }

    public bool TryFindDuplicateMod(
        IReadOnlyList<ModFileSource> files,
        ModLocation location,
        out ModEntry? duplicate,
        out string? reason,
        ISet<string>? knownHashes = null)
    {
        duplicate = null;
        reason = null;

        foreach (var file in files)
        {
            var fileLocation = file.Location ?? location;
            foreach (var mod in Mods.Where(m => IncludesLocation(m, fileLocation)))
            {
                if (mod.Files.Any(f => FileLocation(mod, f) == fileLocation &&
                                       string.Equals(f.InstalledName, file.InstalledName, StringComparison.OrdinalIgnoreCase)))
                {
                    duplicate = mod;
                    reason = $"A file named '{file.InstalledName}' is already part of '{mod.Name}'.";
                    return true;
                }
            }
        }

        // Content check: only binaries and scripts. Small config files are often identical across mods.
        foreach (var file in files.Where(f => ModClassifier.Classify(f.SourcePath) is not (ModType.Other or ModType.Unknown)))
        {
            var hash = ComputeSha256(file.SourcePath);
            if (knownHashes is not null)
            {
                if (knownHashes.Contains(hash))
                {
                    reason = $"'{file.InstalledName}' has the same contents as a file already tracked.";
                    return true;
                }

                continue;
            }

            foreach (var mod in Mods)
            {
                if (mod.Files.Any(f => File.Exists(f.StoredPath) && string.Equals(ComputeSha256(f.StoredPath), hash, StringComparison.OrdinalIgnoreCase)))
                {
                    duplicate = mod;
                    reason = $"'{file.InstalledName}' has the same contents as a file in '{mod.Name}'.";
                    return true;
                }
            }
        }

        return false;
    }

    public bool TryFindDuplicateGitHub(string? host, string owner, string repo, out ModEntry? duplicate)
    {
        duplicate = Mods.FirstOrDefault(m =>
            string.Equals(RepoHosts.Normalize(m.RepoHost), RepoHosts.Normalize(host), StringComparison.Ordinal) &&
            string.Equals(m.GitHubOwner, owner, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(m.GitHubRepo, repo, StringComparison.OrdinalIgnoreCase));

        return duplicate is not null;
    }

    // Most startup scans find only tracked names and never need to read file contents.
    private Lazy<HashSet<string>> CreateScanHashes() => new(() =>
        Mods.SelectMany(m => m.Files)
            .Where(f => File.Exists(f.StoredPath))
            .Select(f => ComputeSha256(f.StoredPath))
            .ToHashSet(StringComparer.OrdinalIgnoreCase));

    public int ScanExistingMods(ModLocation location) => ScanExistingMods(location, CreateScanHashes());

    private int ScanExistingMods(ModLocation location, Lazy<HashSet<string>> hashes)
    {
        if (!IsRunnerConfigured)
            return 0;

        var dir = FindTargetDirectory(Current.RunnerDirectory!, location, create: location == ModLocation.Mods);
        if (dir is null || !Directory.Exists(dir))
            return 0;

        var installerKeys = new HashSet<string>(Mods.SelectMany(m => m.InstallerFiles), StringComparer.OrdinalIgnoreCase);
        var trackedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var mod in Mods)
            foreach (var file in mod.Files)
                if (FileLocation(mod, file) == location)
                    trackedNames.Add(file.InstalledName);

        var added = 0;
        foreach (var file in Directory.EnumerateFiles(dir).Where(f => ModClassifier.IsScannableFile(f, location, Current.FileKind)))
        {
            var fileName = Path.GetFileName(file);
            if (trackedNames.Contains(fileName) || installerKeys.Contains(IndexKey(location, fileName)))
                continue;
            if (ModClassifier.Classify(file) is not (ModType.Other or ModType.Unknown)
                && hashes.Value.Contains(ComputeSha256(file)))
                continue;

            var source = new[] { new ModFileSource(file, fileName) };
            var mod = AddMod(source, Path.GetFileNameWithoutExtension(fileName), location, markInstalled: true, skipDuplicateCheck: true);
            trackedNames.Add(fileName);
            if (hashes.IsValueCreated)
                hashes.Value.Add(ComputeSha256(mod.Files[0].StoredPath));
            added++;
        }

        return added;
    }

    // By name: the library applies whatever column the user sorts by.
    public IReadOnlyList<ModEntry> ListMods() => Mods
        .OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase)
        .ThenBy(m => m.Id)
        .ToList();

    public ModEntry GetMod(string id)
    {
        var match = Mods.FirstOrDefault(m => string.Equals(m.Id, id, StringComparison.OrdinalIgnoreCase));
        return match ?? throw new KeyNotFoundException($"Mod not found: {id}");
    }

    public void EnableMod(string id)
    {
        var mod = GetMod(id);
        if (mod.ManagedByInstaller)
            throw new InvalidOperationException($"'{mod.Name}' was installed by its own installer, so it can't be enabled or disabled here.");
        var missing = mod.Files.FirstOrDefault(f => !File.Exists(f.StoredPath));
        if (missing is not null)
            throw new FileNotFoundException(
                $"Stored file '{missing.InstalledName}' is missing. " +
                (IsNativeBinary(missing.InstalledName) ? AntivirusHint : "The mod may be corrupted."), missing.StoredPath);

        var index = ReadManagedIndex();
        var dirs = new Dictionary<ModLocation, string>();
        string TargetDir(ModLocation location) =>
            dirs.TryGetValue(location, out var dir) ? dir : dirs[location] = GetTargetDirectory(location);

        // Check every file first so a conflict doesn't leave the mod half-installed.
        var managedDir = GetManagedModsDir();
        foreach (var file in mod.Files)
        {
            var location = FileLocation(mod, file);
            if (!PathGuard.IsInside(managedDir, file.StoredPath))
                throw new InvalidOperationException($"'{file.InstalledName}' isn't stored in the manager's folder; remove and re-add the mod.");
            var targetPath = PathGuard.CombineRelative(TargetDir(location), file.InstalledName);
            if (File.Exists(targetPath) && !index.ContainsKey(IndexKey(location, file.InstalledName)))
                throw new InvalidOperationException($"A file named '{file.InstalledName}' already exists in {LocationFolderName(location)}/ and is not managed by this tool. Move/rename it first.");
        }

        var restored = 0;
        var touchedDisabled = new HashSet<string>(StringComparer.Ordinal);
        var done = new HashSet<ModFile>(ReferenceEqualityComparer.Instance);
        try
        {
            // A folder Disable put aside whole comes back in one rename. (Not during an install,
            // which writes a marker per file so an interrupted install can be undone.)
            if (_installId == null)
            {
                foreach (var (location, folder, files) in FolderGroups(mod))
                {
                    if (DisabledLocationRoot(location) is not { } disabledRoot)
                        continue;
                    var moved = TryMoveWholeFolder(disabledRoot, TargetDir(location), folder, files);
                    foreach (var file in moved)
                    {
                        MarkManagedTarget(index, IndexKey(location, file.InstalledName), mod.Id);
                        done.Add(file);
                        restored++;
                    }
                    if (moved.Count > 0)
                        touchedDisabled.Add(Path.Combine(disabledRoot, folder));
                }
            }

            foreach (var file in mod.Files)
            {
                if (done.Contains(file))
                    continue;
                var location = FileLocation(mod, file);
                var target = PathGuard.CombineRelative(TargetDir(location), file.InstalledName);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);

                // A copy put aside by Disable comes back as it was (keeping any edits made in the runner);
                // otherwise the stored original is copied in.
                var disabled = DisabledPath(location, file.InstalledName);
                if (disabled is not null && File.Exists(disabled))
                {
                    // Marker first, so an interrupted install can remove the file it moved into the runner.
                    if (_installId != null) File.WriteAllText(MarkerPath(target), ComputeSha256(disabled));
                    File.Move(disabled, target, overwrite: true);
                    touchedDisabled.Add(disabled);
                    restored++;
                }
                else
                {
                    if (_installId != null) PublishInstallFile(file.StoredPath, target);
                    else CopyWithAvHint(file.StoredPath, target, file.InstalledName);
                }
                MarkManagedTarget(index, IndexKey(location, file.InstalledName), mod.Id);
            }
        }
        finally
        {
            WriteManagedIndex(index);
            foreach (var disabled in touchedDisabled)
                RemoveEmptyDisabledFolders(disabled);
        }

        // Files the mod wrote into its own folder (settings, logs) were put aside with it: they come back too.
        var returned = 0;
        foreach (var (location, folder) in OwnedFolders(mod))
        {
            if (DisabledLocationRoot(location) is not { } disabledRoot)
                continue;
            returned += MoveExtraFiles(disabledRoot, TargetDir(location), ExtraFiles(disabledRoot, folder, mod, location), _ => true);
            RemoveEmptyDisabledFolders(Path.Combine(disabledRoot, folder));
        }
        if (returned > 0)
            Log.Info($"Put back {returned} file(s) '{mod.Name}' ({mod.Id}) had written into its folder.");

        mod.Enabled = true;
        var targetFolders = string.Join(" and ", mod.Files.Select(f => LocationFolderName(FileLocation(mod, f))).Distinct());
        Log.Info($"Enabled '{mod.Name}' ({mod.Id}): {mod.Files.Count} file(s) into {targetFolders} ({restored} from {DisabledFolderName}/)");
    }

    // Disabling moves the mod's files out of the folders the game loads, into <runner>/.disabled/,
    // so Enable can put them back exactly as they were.
    public void DisableMod(string id) => TakeOutOfRunner(id, keepDisabledCopy: true);

    // keepDisabledCopy false (remove, update): the files are deleted, along with any copy in .disabled/.
    private void TakeOutOfRunner(string id, bool keepDisabledCopy)
    {
        var mod = GetMod(id);
        if (mod.ManagedByInstaller)
            throw new InvalidOperationException($"'{mod.Name}' was installed by its own installer, so it can't be enabled or disabled here.");
        if (!IsRunnerConfigured)
        {
            mod.Enabled = false;
            return;
        }

        var index = ReadManagedIndex();
        var dirs = new Dictionary<ModLocation, string?>();
        string? InstallDir(ModLocation location) =>
            dirs.TryGetValue(location, out var dir) ? dir : dirs[location] = FindTargetDirectory(Current.RunnerDirectory!, location, create: false);
        var done = new HashSet<ModFile>(ReferenceEqualityComparer.Instance);
        var wasInRunner = mod.Enabled || mod.Files.Any(f => index.ContainsKey(IndexKey(FileLocation(mod, f), f.InstalledName)));
        try
        {
            // A folder of the mod's own goes to .disabled/ in one rename. Same rule as below: only files this tool put there.
            if (keepDisabledCopy)
            {
                foreach (var (location, folder, files) in FolderGroups(mod))
                {
                    if (InstallDir(location) is not { } installDir || DisabledLocationRoot(location) is not { } disabledRoot ||
                        !(mod.Enabled || files.All(f => index.ContainsKey(IndexKey(location, f.InstalledName)))))
                        continue;
                    foreach (var file in TryMoveWholeFolder(installDir, disabledRoot, folder, files))
                    {
                        index.Remove(IndexKey(location, file.InstalledName));
                        done.Add(file);
                    }
                }
            }

            foreach (var file in mod.Files)
            {
                if (done.Contains(file))
                    continue;
                var location = FileLocation(mod, file);
                var installDir = InstallDir(location);
                var key = IndexKey(location, file.InstalledName);
                var targetPath = installDir is null || PathGuard.NormalizeRelative(file.InstalledName) is null
                    ? null
                    : PathGuard.CombineRelative(installDir, file.InstalledName);

                var disabled = DisabledPath(location, file.InstalledName);
                if (targetPath is not null && File.Exists(targetPath) && (index.ContainsKey(key) || mod.Enabled))
                {
                    if (keepDisabledCopy && disabled is not null)
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(disabled)!);
                        File.Move(targetPath, disabled, overwrite: true);
                    }
                    else
                    {
                        File.Delete(targetPath);
                    }
                    PathGuard.RemoveEmptyParents(installDir!, targetPath); // folders the mod brought along
                }

                if (!keepDisabledCopy && disabled is not null && File.Exists(disabled))
                {
                    File.Delete(disabled);
                    RemoveEmptyDisabledFolders(disabled);
                }
                index.Remove(key);
            }
        }
        finally
        {
            WriteManagedIndex(index);
        }

        HandleExtraFiles(mod, keepDisabledCopy, wasInRunner, InstallDir);

        mod.Enabled = false;
        Log.Info(keepDisabledCopy
            ? $"Disabled '{mod.Name}' ({mod.Id}): files moved to {DisabledFolderName}/."
            : $"Took '{mod.Name}' ({mod.Id}) out of the runner.");
    }

    // ---- A mod's own folder ----
    // A mod that installs files into a folder of its own (plugins/gta6-custom-radio/...) owns that folder, as long as no
    // other mod has files in it. Files the mod writes there later (settings, logs, caches) are the mod's too:
    //  - Disable puts them aside in .disabled/ with the mod's files, and Enable brings them back.
    //  - Remove and update keep the settings-like ones (KeptExtensions) in .disabled/, so a reinstall gets them back,
    //    and delete the rest.

    private static readonly HashSet<string> KeptExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".ini", ".cfg", ".conf", ".json", ".toml", ".xml", ".yaml", ".yml", ".txt"
    };

    public static bool IsKeptExtraFile(string path) => KeptExtensions.Contains(Path.GetExtension(path));

    private IEnumerable<(ModLocation Location, string Folder)> OwnedFolders(ModEntry mod)
    {
        static string? TopFolder(string installedName) =>
            PathGuard.NormalizeRelative(installedName)?.Split('/') is { Length: > 1 } parts ? parts[0] : null;

        var folders = mod.Files
            .Select(f => (Location: FileLocation(mod, f), Folder: TopFolder(f.InstalledName)))
            .Where(x => x.Folder is not null && PathGuard.IsPlainName(x.Folder))
            .Select(x => (x.Location, Folder: x.Folder!))
            .DistinctBy(x => (x.Location, PathComparer.GetHashCode(x.Folder)))
            .ToList();

        foreach (var (location, folder) in folders)
        {
            var shared = Mods.Any(other => !ReferenceEquals(other, mod) && other.Files.Any(f =>
                FileLocation(other, f) == location && TopFolder(f.InstalledName) is { } top && PathComparer.Equals(top, folder)));
            if (!shared)
                yield return (location, folder);
        }
    }

    // Files under root/folder that aren't one of the mod's own files, as paths relative to root ("folder/sub/x.log").
    // Links are not followed.
    private static List<string> ExtraFiles(string root, string folder, ModEntry mod, ModLocation location)
    {
        var result = new List<string>();
        var start = Path.Combine(root, folder);
        if (!Directory.Exists(start) || new DirectoryInfo(start).Attributes.HasFlag(FileAttributes.ReparsePoint))
            return result;

        var own = new HashSet<string>(
            mod.Files.Where(f => FileLocation(mod, f) == location)
                .Select(f => PathGuard.NormalizeRelative(f.InstalledName))
                .Where(n => n is not null)!,
            PathComparer);

        var pending = new Stack<DirectoryInfo>();
        pending.Push(new DirectoryInfo(start));
        while (pending.Count > 0)
        {
            IEnumerable<FileSystemInfo> entries;
            try { entries = pending.Pop().EnumerateFileSystemInfos().ToList(); }
            catch { continue; }
            foreach (var entry in entries)
            {
                if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint))
                    continue;
                if (entry is DirectoryInfo sub)
                {
                    pending.Push(sub);
                    continue;
                }
                var relative = Path.GetRelativePath(root, entry.FullName).Replace('\\', '/');
                if (!own.Contains(relative))
                    result.Add(relative);
            }
        }
        return result;
    }

    // Moves each file from fromRoot to the same place under toRoot when keep says so, deletes it otherwise.
    // A file already at the destination is left where it is. Returns how many were moved.
    private static int MoveExtraFiles(string fromRoot, string toRoot, List<string> files, Func<string, bool> keep)
    {
        var moved = 0;
        foreach (var relative in files)
        {
            var from = PathGuard.CombineRelative(fromRoot, relative);
            try
            {
                if (keep(relative))
                {
                    var to = PathGuard.CombineRelative(toRoot, relative);
                    if (File.Exists(to))
                        continue;
                    Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                    File.Move(from, to);
                    moved++;
                }
                else
                {
                    File.Delete(from);
                }
                PathGuard.RemoveEmptyParents(fromRoot, from);
            }
            catch (Exception ex)
            {
                Log.Warn($"Could not move {from}: {ex.Message}");
            }
        }
        return moved;
    }

    private void HandleExtraFiles(ModEntry mod, bool keepDisabledCopy, bool wasInRunner, Func<ModLocation, string?> installDir)
    {
        var kept = 0;
        var deleted = 0;
        foreach (var (location, folder) in OwnedFolders(mod))
        {
            if (DisabledLocationRoot(location) is not { } disabledRoot)
                continue;

            if (wasInRunner && installDir(location) is { } dir)
            {
                var extras = ExtraFiles(dir, folder, mod, location);
                var keep = keepDisabledCopy ? (Func<string, bool>)(_ => true) : IsKeptExtraFile;
                var movedHere = MoveExtraFiles(dir, disabledRoot, extras, keep);
                kept += movedHere;
                deleted += extras.Count(e => !keep(e));
            }

            // Removing or updating a mod that was already disabled: its logs and caches in .disabled/ go now.
            if (!keepDisabledCopy)
            {
                var stale = ExtraFiles(disabledRoot, folder, mod, location).Where(e => !IsKeptExtraFile(e)).ToList();
                MoveExtraFiles(disabledRoot, disabledRoot, stale, _ => false);
                deleted += stale.Count;
            }
            RemoveEmptyDisabledFolders(Path.Combine(disabledRoot, folder));
        }

        if (kept > 0 || deleted > 0)
            Log.Info(keepDisabledCopy
                ? $"Put aside {kept} file(s) '{mod.Name}' ({mod.Id}) had written into its folder."
                : $"Kept {kept} settings file(s) '{mod.Name}' ({mod.Id}) had written into its folder in {DisabledFolderName}/, deleted {deleted} other file(s).");
    }

    public const string DisabledFolderName = ".disabled";

    // <runner>/.disabled, beside mods/ rather than inside it, so nothing in it is ever loaded.
    // (When the runner is the mods folder itself, it goes next to that folder instead.)
    private string? DisabledRoot()
    {
        if (!IsRunnerConfigured)
            return null;
        var runner = Current.RunnerDirectory!.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (string.Equals(Path.GetFileName(runner), "mods", StringComparison.OrdinalIgnoreCase))
            runner = Path.GetDirectoryName(runner) ?? runner;
        return Path.Combine(runner, DisabledFolderName);
    }

    // .disabled/mods/<installed path>, .disabled/plugins/..., .disabled/scripts/...
    private string? DisabledPath(ModLocation location, string installedName)
    {
        var root = DisabledRoot();
        if (root is null || PathGuard.NormalizeRelative(installedName) is null)
            return null;
        return PathGuard.CombineRelative(Path.Combine(root, LocationFolderName(location)), installedName);
    }

    private string? DisabledLocationRoot(ModLocation location) =>
        DisabledRoot() is { } root ? Path.Combine(root, LocationFolderName(location)) : null;

    private static readonly StringComparer PathComparer =
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    // A mod's files that sit in a folder of their own ("BigMod/..."), grouped by destination and top folder.
    // Loose files, and folders holding a single file, aren't worth a folder move.
    private static IEnumerable<(ModLocation Location, string Folder, List<ModFile> Files)> FolderGroups(ModEntry mod) =>
        mod.Files
            .Select(f => (File: f, Location: FileLocation(mod, f), Parts: PathGuard.NormalizeRelative(f.InstalledName)?.Split('/')))
            .Where(x => x.Parts is { Length: > 1 })
            .GroupBy(x => (x.Location, x.Parts![0]), x => x.File,
                EqualityComparer<(ModLocation, string)>.Create(
                    (a, b) => a.Item1 == b.Item1 && PathComparer.Equals(a.Item2, b.Item2),
                    k => HashCode.Combine(k.Item1, PathComparer.GetHashCode(k.Item2))))
            .Where(g => g.Count() > 1)
            .Select(g => (g.Key.Item1, g.Key.Item2, g.ToList()));

    // Moves fromRoot/folder to toRoot/folder in one rename, instead of one move per file, when the folder holds nothing
    // but these files (no other mod's or the user's files, no links) and nothing is in the way at the destination.
    // Returns the files that moved with it: none when the folder had to be left for the file-by-file path
    // (which also covers the two folders being on different drives).
    private static HashSet<ModFile> TryMoveWholeFolder(string fromRoot, string toRoot, string folder, List<ModFile> files)
    {
        var none = new HashSet<ModFile>();
        if (!PathGuard.IsPlainName(folder))
            return none;
        var from = Path.Combine(fromRoot, folder);
        var to = Path.Combine(toRoot, folder);
        if (!Directory.Exists(from) || Directory.Exists(to) || File.Exists(to))
            return none;

        var expected = new Dictionary<string, ModFile>(PathComparer);
        foreach (var file in files)
            expected[Path.GetFullPath(PathGuard.CombineRelative(fromRoot, file.InstalledName))] = file;

        var moved = new HashSet<ModFile>(ReferenceEqualityComparer.Instance);
        if (!HoldsOnly(new DirectoryInfo(from), expected, moved) || moved.Count == 0)
            return none;

        try
        {
            Directory.CreateDirectory(toRoot);
            Directory.Move(from, to);
        }
        catch (IOException)
        {
            return none;
        }
        return moved;
    }

    private static bool HoldsOnly(DirectoryInfo dir, Dictionary<string, ModFile> expected, HashSet<ModFile> found)
    {
        foreach (var entry in dir.EnumerateFileSystemInfos())
        {
            if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint))
                return false;
            if (entry is DirectoryInfo sub)
            {
                if (!HoldsOnly(sub, expected, found))
                    return false;
            }
            else if (expected.TryGetValue(entry.FullName, out var file))
                found.Add(file);
            else
                return false;
        }
        return true;
    }

    private void RemoveEmptyDisabledFolders(string filePath)
    {
        if (DisabledRoot() is not { } root)
            return;
        PathGuard.RemoveEmptyParents(root, filePath);
        try
        {
            if (Directory.Exists(root) && !Directory.EnumerateFileSystemEntries(root).Any())
                Directory.Delete(root);
        }
        catch
        {
            // Best effort: an empty .disabled folder is harmless.
        }
    }

    public void RemoveMod(string id, bool deleteInstalled = true)
    {
        var mod = GetMod(id);
        if (deleteInstalled)
            DeleteFromRunner(mod);

        DeleteStoredFiles(mod);
        if (mod.PreviousVersion is { } previous) DeleteRevisionFiles(previous.Files);
        Mods.Remove(mod);
        Log.Info($"Removed '{mod.Name}' ({mod.Id}){(deleteInstalled ? " and its installed files" : string.Empty)}.");
    }

    // Deletes a mod's files from the runner (and from .disabled/), keeping it in the list and its stored copy.
    private void DeleteFromRunner(ModEntry mod)
    {
        if (!mod.ManagedByInstaller)
        {
            try { TakeOutOfRunner(mod.Id, keepDisabledCopy: false); } catch { /* best effort */ }
        }

        // Installer-managed: delete only the files that appeared while its installer ran.
        if (IsRunnerConfigured)
        {
            foreach (var key in mod.InstallerFiles)
            {
                var (location, fileName) = ParseIndexKey(key);
                var dir = FindTargetDirectory(Current.RunnerDirectory!, location, create: false);
                var path = dir is null || !PathGuard.IsPlainName(fileName) ? null : Path.Combine(dir, fileName);
                try { if (path is not null && File.Exists(path)) File.Delete(path); }
                catch { /* best effort */ }
            }
        }
    }

    // Uninstalling with "mods" ticked but the mod list kept: every runner's mod files leave its runner
    // folder, and the mods stay listed (disabled) so they can be enabled again after a reinstall.
    public int DeleteAllModsFromRunners()
    {
        var removed = 0;
        foreach (var runnerEntry in _config.Runners.ToList())
        {
            InRunner(runnerEntry.Id, () =>
            {
                Log.Info($"Uninstall: taking {Mods.Count} mod(s) of '{runnerEntry.Name}' out of {runnerEntry.RunnerDirectory ?? "(no folder)"} (they stay listed): {string.Join(", ", Mods.Select(m => m.Name))}.");
                foreach (var mod in Mods.ToList())
                {
                    DeleteFromRunner(mod);
                    mod.Enabled = false;
                    removed++;
                }

                return 0;
            });
        }

        return removed;
    }

    // Uninstalling with "stored mod copies" ticked but settings kept: mods whose stored files are gone
    // can't be enabled again, so they leave the list. Installer-run mods have no stored files and stay.
    public int ForgetStoredMods()
    {
        var forgotten = 0;
        foreach (var runnerEntry in _config.Runners)
            forgotten += runnerEntry.Mods.RemoveAll(m => !m.ManagedByInstaller && m.Files.Count > 0);
        return forgotten;
    }

    private void DeleteStoredFiles(ModEntry mod)
    {
        foreach (var file in mod.Files)
        {
            // Only ever delete inside the store, whatever config.json says.
            if (PathGuard.IsInside(GetManagedModsDir(), file.StoredPath) && File.Exists(file.StoredPath))
            {
                File.Delete(file.StoredPath);
                PathGuard.RemoveEmptyParents(GetManagedModsDir(), file.StoredPath);
            }
        }

        // Newer mods have their own folder in the store; remove it once empty.
        var storeDir = Path.Combine(GetManagedModsDir(), mod.Id);
        if (Directory.Exists(storeDir) && !Directory.EnumerateFileSystemEntries(storeDir).Any())
            Directory.Delete(storeDir);
    }

    // Used by updates: swaps all of a mod's files for a new set, keeping it enabled if it was.
    public ModEntry ReplaceModFiles(
        string modId,
        IReadOnlyList<ModFileSource> files,
        string? name = null,
        bool keepEnabled = true)
    {
        var mod = GetMod(modId);
        var sources = NormalizeSources(files, mod.Location);

        foreach (var source in sources)
            if (ConflictOwner(source.Location ?? mod.Location, source.InstalledName, mod.Id) is { } owner)
                throw new InvalidOperationException($"{source.InstalledName} belongs to {owner}.");

        // Stage the complete new version before touching the installed one.
        var staged = StoreFiles(_installId ?? Guid.NewGuid().ToString("N"), sources);
        var previous = CaptureRevision(mod);
        var superseded = mod.PreviousVersion;
        var fromInstaller = mod.ManagedByInstaller;
        var next = new ModEntry.Revision(staged, keepEnabled && mod.Enabled, sources[0].Location ?? mod.Location,
            ClassifyMod(staged.Select(f => f.InstalledName)), mod.DownloadedTag, mod.DownloadedAssetName);
        try { SwitchRevision(mod, previous, next); }
        catch
        {
            if (ReferenceEquals(mod.Files, previous.Files))
                DeleteRevisionFiles(staged);
            throw;
        }
        mod.PreviousVersion = fromInstaller ? null : superseded ?? previous;
        if (superseded != null) DeleteRevisionFiles(previous.Files);
        if (!string.IsNullOrWhiteSpace(name))
            mod.Name = name.Trim();

        Log.Info($"Replaced the files of '{mod.Name}' ({mod.Id}): {string.Join(", ", mod.Files.Select(f => f.InstalledName))}");
        return mod;
    }

    private static ModEntry.Revision CaptureRevision(ModEntry mod) => new(mod.Files, mod.Enabled, mod.Location,
        mod.Type, mod.DownloadedTag, mod.DownloadedAssetName);

    private void DeleteRevisionFiles(List<ModFile> files)
    {
        _obsoleteRevisions.Add((GetManagedModsDir(), files));
    }

    public void Rollback(string id)
    {
        var mod = GetMod(id);
        var previous = mod.PreviousVersion ?? throw new InvalidOperationException("No previous version is stored.");
        var current = CaptureRevision(mod);
        SwitchRevision(mod, current, previous);
        mod.PreviousVersion = null;
        mod.UpdateStatus = GitHubUpdateStatus.Unknown;
        DeleteRevisionFiles(current.Files);
        Log.Info($"Rolled '{mod.Name}' ({mod.Id}) back to {previous.Tag ?? "its previous version"}.");
    }

    public void ConfirmVersion(string id)
    {
        var mod = GetMod(id);
        if (mod.PreviousVersion is not { } previous) return;
        mod.PreviousVersion = null;
        DeleteRevisionFiles(previous.Files);
    }

    private void SwitchRevision(ModEntry mod, ModEntry.Revision old, ModEntry.Revision next)
    {
        var root = GetManagedModsDir();
        foreach (var file in next.Files.Concat(old.Files))
        {
            if (!PathGuard.IsInside(root, file.StoredPath) || !File.Exists(file.StoredPath))
                throw new IOException($"Missing or invalid stored file: {file.InstalledName}");
            if (ConflictOwner(file.Location ?? (old.Files.Contains(file) ? old.Location : next.Location), file.InstalledName, mod.Id) is { } owner)
                throw new IOException($"{file.InstalledName} belongs to {owner}.");
        }
        // Carry player edits forward, including configuration files dropped by a newer version.
        foreach (var f in old.Files.Where(f => IsRunnerConfigured && IsConfiguration(f.InstalledName)))
        {
            var location = f.Location ?? old.Location;
            var live = old.Enabled ? PathGuard.CombineRelative(PreviewDirectory(Current.RunnerDirectory!, location), f.InstalledName)
                : DisabledPath(location, f.InstalledName);
            if (live == null || !File.Exists(live)) live = f.StoredPath;
            if (!f.Customized && ComputeSha256(live) == ComputeSha256(f.StoredPath)) continue;
            var dest = next.Files.FirstOrDefault(n => (n.Location ?? next.Location) == location &&
                n.InstalledName.Equals(f.InstalledName, StringComparison.OrdinalIgnoreCase));
            if (dest == null)
            {
                dest = StoreFiles(_installId ?? Guid.NewGuid().ToString("N"), [new(live, f.InstalledName, location)])[0];
                next.Files.Add(dest);
            }
            else File.Copy(live, dest.StoredPath, true);
            dest.Customized = f.Customized = true;
            if (live != f.StoredPath) File.Copy(live, f.StoredPath, true);
        }

        void Apply(ModEntry.Revision version)
        {
            mod.Files = version.Files;
            mod.Location = version.Location;
            mod.Type = version.Type;
            mod.DownloadedTag = version.Tag;
            mod.DownloadedAssetName = version.Asset;
            mod.Enabled = false;
            if (version.Enabled) EnableMod(mod.Id);
        }
        var installer = mod.ManagedByInstaller;
        try
        {
            if (!installer) TakeOutOfRunner(mod.Id, keepDisabledCopy: false);
            mod.ManagedByInstaller = false;
            Apply(next);
            mod.UpdatedAt = DateTimeOffset.UtcNow;
        }
        catch
        {
            if (ReferenceEquals(mod.Files, next.Files)) TakeOutOfRunner(mod.Id, keepDisabledCopy: false);
            if (installer)
            {
                mod.Files = old.Files;
                mod.Location = old.Location;
                mod.Type = old.Type;
                mod.Enabled = old.Enabled;
                mod.ManagedByInstaller = true;
            }
            else Apply(old);
            throw;
        }
    }

    private static bool IsConfiguration(string path) => Path.GetExtension(path).ToLowerInvariant()
        is ".ini" or ".cfg" or ".conf" or ".json" or ".xml" or ".toml" or ".yaml" or ".yml";

    public void ApplyGitHubInfo(
        string modId,
        string? host,
        string owner,
        string repo,
        string downloadedTag,
        string? assetName,
        bool hasAssets,
        string? latestTag = null,
        GitHubUpdateStatus? status = null)
    {
        var mod = GetMod(modId);
        mod.RepoHost = RepoHosts.IsGitHub(host) ? null : RepoHosts.Normalize(host); // older configs: null means GitHub
        mod.GitHubOwner = owner;
        mod.GitHubRepo = repo;
        mod.NoRepository = false;
        mod.GitHubRepoUrl = GitHubReleaseParser.NormalizeRepositoryUrl(host, owner, repo);
        mod.DownloadedTag = downloadedTag.Trim();
        mod.DownloadedAssetName = string.IsNullOrWhiteSpace(assetName) ? null : assetName.Trim();
        mod.GithubHasAssets = hasAssets;
        mod.LatestTag = string.IsNullOrWhiteSpace(latestTag) ? mod.DownloadedTag : latestTag!.Trim();
        mod.LatestReleaseUrl = RepoHosts.ReleasesUrl(host, owner, repo);
        mod.UpdateStatus = status ?? GitHubUpdateStatus.UpToDate;
        mod.LastCheckedAt = DateTimeOffset.UtcNow;
        mod.LastError = null;
    }

    public void ApplyLatestReleaseInfo(string modId, GitHubReleaseInfo release)
    {
        var mod = GetMod(modId);
        mod.LatestTag = release.Tag;
        mod.LatestReleaseUrl = release.HtmlUrl;
        mod.GithubHasAssets = release.Assets.Count > 0;
        mod.UpdateStatus = GitHubReleaseComparer.Compare(mod.DownloadedTag, mod.LatestTag);
        mod.LastCheckedAt = DateTimeOffset.UtcNow;
        mod.LastError = null;
    }

    public void SetVersionPinned(string modId, bool pinned) => GetMod(modId).VersionPinned = pinned;

    public void SetNoRepository(string modId, bool noRepository) => GetMod(modId).NoRepository = noRepository;

    public void ApplyGitHubError(string modId, string error)
    {
        var mod = GetMod(modId);
        mod.UpdateStatus = GitHubUpdateStatus.Error;
        mod.LastCheckedAt = DateTimeOffset.UtcNow;
        mod.LastError = error;
    }

    public bool IsRunnerConfigured => !string.IsNullOrWhiteSpace(Current.RunnerDirectory) && Directory.Exists(Current.RunnerDirectory);

    public bool HasViseCore => HasViseCoreIn(Current.RunnerDirectory);

    public static bool HasViseCoreIn(string? runnerDirectory) =>
        !string.IsNullOrWhiteSpace(runnerDirectory) && Directory.Exists(runnerDirectory) &&
        (HasViseCoreHere(runnerDirectory) || HasViseCoreHere(Path.Combine(runnerDirectory, "bin")));

    public string InstallDirectoryDisplay => TargetDirectoryDisplay(ModLocation.Mods);

    public string TargetDirectoryDisplay(ModLocation location)
    {
        if (!IsRunnerConfigured)
            return "Not configured";

        return FindTargetDirectory(Current.RunnerDirectory!, location, create: false)
               ?? Path.Combine(Current.RunnerDirectory!, LocationFolderName(location));
    }

    public static ModLocation FileLocation(ModEntry mod, ModFile file) => file.Location ?? mod.Location;

    public static bool IncludesLocation(ModEntry mod, ModLocation location)
    {
        if (mod.Files.Count > 0)
            return mod.Files.Any(file => FileLocation(mod, file) == location);
        if (mod.InstallerFiles.Count > 0)
            return mod.InstallerFiles.Any(key => ParseIndexKey(key).Location == location);
        return mod.Location == location;
    }

    public static string LocationFolderName(ModLocation location) => location switch
    {
        ModLocation.Plugins => "plugins",
        ModLocation.Scripts => "scripts",
        _ => "mods"
    };

    public static string PreviewDirectory(string runner, ModLocation location) =>
        FindTargetDirectory(runner, location, create: false) ?? Path.Combine(runner, LocationFolderName(location));

    public string? ConflictOwner(ModLocation location, string name, string? replacing)
    {
        var key = IndexKey(location, name);
        bool Owns(ModEntry m) => m.InstallerFiles.Contains(key, StringComparer.OrdinalIgnoreCase) ||
            m.Files.Any(f => FileLocation(m, f) == location && string.Equals(f.InstalledName, name, StringComparison.OrdinalIgnoreCase));
        var owner = Mods.FirstOrDefault(m => m.Id != replacing && Owns(m));
        if (owner != null) return owner.Name;
        if (!IsRunnerConfigured) return null;
        var dir = PreviewDirectory(Current.RunnerDirectory!, location);
        var target = PathGuard.CombineRelative(dir, name);
        if (Directory.Exists(target)) return "Existing runner directory";
        for (var parent = Path.GetDirectoryName(target); parent != null; parent = Path.GetDirectoryName(parent))
        {
            if (File.Exists(parent)) return $"Existing file at {parent}";
            if (parent == dir) break;
        }
        if (!File.Exists(target) || Mods.Any(m => m.Id == replacing && Owns(m))) return null;
        return "Existing runner file";
    }

    // Some runners (larp-more-better) keep the game exe, vise_core.dll and the mods, plugins and scripts folders in a
    // "bin" folder inside the runner folder. Uses that folder when it holds VISE or more mod files than the top one.
    private static string ContentRoot(string runner)
    {
        var top = Path.TrimEndingDirectorySeparator(runner);
        var bin = Path.Combine(top, "bin");
        if (!Directory.Exists(top) || !Directory.Exists(bin))
            return top;
        if (HasViseCoreHere(bin) && !HasViseCoreHere(top))
            return bin;
        return CountModFiles(bin) > CountModFiles(top) ? bin : top;
    }

    private static int CountModFiles(string root)
    {
        var count = 0;
        foreach (var name in new[] { "mods", "plugins", "scripts" })
        {
            var dir = Path.Combine(root, name);
            if (Directory.Exists(dir))
                count += Directory.EnumerateFiles(dir).Count();
        }
        return count;
    }

    private static bool HasViseCoreHere(string dir) =>
        Directory.Exists(dir) && Directory.EnumerateFiles(dir).Any(f =>
        {
            var name = Path.GetFileName(f);
            return string.Equals(name, "vise_core.dll", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(name, "libvise_core.so", StringComparison.OrdinalIgnoreCase);
        });

    private static string? FindTargetDirectory(string runner, ModLocation location, bool create)
    {
        var trimmed = ContentRoot(runner);
        var folderName = LocationFolderName(location);

        // Someone may pick the mods folder itself as the runner.
        if (location == ModLocation.Mods && string.Equals(Path.GetFileName(trimmed), "mods", StringComparison.OrdinalIgnoreCase))
            return trimmed;

        if (!Directory.Exists(trimmed))
            return create ? Directory.CreateDirectory(trimmed).FullName : null;

        var existing = Directory.EnumerateDirectories(trimmed)
            .FirstOrDefault(d => string.Equals(Path.GetFileName(d.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)), folderName, StringComparison.OrdinalIgnoreCase));

        if (existing is not null)
            return existing;

        var created = Path.Combine(trimmed, folderName);
        return create ? Directory.CreateDirectory(created).FullName : null;
    }

    private void EnsureRunnerDirectory()
    {
        if (string.IsNullOrWhiteSpace(Current.RunnerDirectory))
            throw new InvalidOperationException("This runner has no runner directory. Use the cog button next to the runner to choose one.");
        if (!Directory.Exists(Current.RunnerDirectory))
            throw new DirectoryNotFoundException($"Configured runner directory does not exist: {Current.RunnerDirectory}");
    }

    // Index keys: bare file names for mods/ (compatible with older indexes), "plugins/x.asi" etc. otherwise.
    private static string IndexKey(ModLocation location, string fileName) =>
        location == ModLocation.Mods ? fileName : $"{LocationFolderName(location)}/{fileName}";

    private string ManagedIndexPath() => Path.Combine(GetRunManagedDir(), "managed-files.txt");

    // The index is read once per operation and written once at the end, not per file:
    // rewriting it for every file made mods with many files slow to enable and disable.
    private Dictionary<string, string> ReadManagedIndex()
    {
        var index = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var path = ManagedIndexPath();
        if (File.Exists(path))
            foreach (var line in File.ReadAllLines(path))
            {
                var (key, modId) = ParseIndexLine(line);
                index.Remove(key);   // a later line for the same file wins, and moves to the end
                index[key] = modId;
            }
        return index;
    }

    private void WriteManagedIndex(Dictionary<string, string> index)
    {
        var path = ManagedIndexPath();
        if (index.Count > 0 || File.Exists(path))
            File.WriteAllLines(path, index.Select(e => $"{e.Key}|{e.Value}"));
    }

    private static void MarkManagedTarget(Dictionary<string, string> index, string key, string modId)
    {
        index.Remove(key);
        index[key] = modId;
    }

    private static (string key, string modId) ParseIndexLine(string line)
    {
        var cut = line.LastIndexOf('|');
        return cut < 0 ? (line, string.Empty) : (line[..cut], line[(cut + 1)..]);
    }

    private static string ComputeSha256(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }
}
