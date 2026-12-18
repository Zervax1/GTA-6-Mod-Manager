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

public sealed class ModManager
{
    private readonly ConfigStore _store;
    private ManagerConfig _config = new();

    public ModManager(ConfigStore? store = null)
    {
        _store = store ?? new ConfigStore();
    }

    public ManagerConfig Config => _config;
    public string ConfigPath => _store.ConfigPath;

    public ModProfile ActiveProfile =>
        _config.Profiles.FirstOrDefault(p => string.Equals(p.Id, _config.ActiveProfileId, StringComparison.OrdinalIgnoreCase))
        ?? _config.Profiles.First();

    // Profile that profile-specific operations act on. Normally the active profile, but
    // InProfile() can point it at another one (e.g. editing a non-active profile's runner).
    private ModProfile? _scopedProfile;
    private ModProfile Current => _scopedProfile ?? ActiveProfile;

    private List<ModEntry> Mods => Current.Mods;

    private T InProfile<T>(string? profileId, Func<T> action)
    {
        if (string.IsNullOrWhiteSpace(profileId))
            return action();

        var profile = GetProfile(profileId);
        var previous = _scopedProfile;
        _scopedProfile = profile;
        try { return action(); }
        finally { _scopedProfile = previous; }
    }

    public ModProfile GetProfile(string id) =>
        _config.Profiles.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase))
        ?? throw new KeyNotFoundException($"Profile not found: {id}");

    public async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        _config = await _store.LoadAsync(cancellationToken);
    }

    public Task SaveAsync(CancellationToken cancellationToken = default) => _store.SaveAsync(_config, cancellationToken);

    // Profiles
    public IReadOnlyList<ModProfile> ListProfiles() => _config.Profiles.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList();

    public ModProfile CreateProfile(
        string name,
        RunnerPlatform platform = RunnerPlatform.Windows,
        ModFileKind fileKind = ModFileKind.Windows)
    {
        var trimmed = name?.Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
            throw new ArgumentException("Profile name cannot be empty.", nameof(name));
        if (_config.Profiles.Any(p => string.Equals(p.Name, trimmed, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException($"A profile named '{trimmed}' already exists.");

        var profile = new ModProfile
        {
            Id = Guid.NewGuid().ToString("N")[..8],
            Name = trimmed,
            Platform = platform,
            FileKind = ResolveFileKind(platform, fileKind)
        };
        _config.Profiles.Add(profile);
        _config.ActiveProfileId = profile.Id;
        return profile;
    }

    public ModProfile UpdateProfile(
        string id,
        string name,
        RunnerPlatform platform,
        ModFileKind fileKind)
    {
        var profile = GetProfile(id);

        var trimmed = name?.Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
            throw new ArgumentException("Profile name cannot be empty.", nameof(name));
        if (_config.Profiles.Any(p => !ReferenceEquals(p, profile) && string.Equals(p.Name, trimmed, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException($"A profile named '{trimmed}' already exists.");

        profile.Name = trimmed;
        profile.Platform = platform;
        profile.FileKind = ResolveFileKind(platform, fileKind);
        return profile;
    }

    private static ModFileKind ResolveFileKind(RunnerPlatform platform, ModFileKind requested) => platform switch
    {
        RunnerPlatform.Windows => ModFileKind.Windows,
        RunnerPlatform.LinuxNative => ModFileKind.Linux,
        _ => requested
    };

    public void SwitchProfile(string id)
    {
        if (_config.Profiles.All(p => !string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase)))
            throw new KeyNotFoundException($"Profile not found: {id}");
        _config.ActiveProfileId = id;
    }

    public void DeleteProfile(string id)
    {
        if (_config.Profiles.Count <= 1)
            throw new InvalidOperationException("At least one profile must remain.");

        var profile = GetProfile(id);

        _config.Profiles.Remove(profile);
        if (string.Equals(_config.ActiveProfileId, id, StringComparison.OrdinalIgnoreCase))
            _config.ActiveProfileId = _config.Profiles[0].Id;
    }

    // Returns the number of existing mod files that were adopted from the runner's folders.
    public int SetRunnerDirectory(string runnerDirectory, string? profileId = null)
    {
        if (string.IsNullOrWhiteSpace(runnerDirectory))
            throw new ArgumentException("Runner directory cannot be empty.", nameof(runnerDirectory));

        var full = Path.GetFullPath(runnerDirectory);
        if (!Directory.Exists(full))
            throw new DirectoryNotFoundException($"Runner directory does not exist: {full}");

        return InProfile(profileId, () =>
        {
            Current.RunnerDirectory = full;

            // Find an existing mods folder inside the selected runner; create one if absent.
            // Scanning is idempotent (duplicates are filtered), so re-selecting the same runner
            // also adopts any files the user added manually.
            return ScanAll();
        });
    }

    // Adopts untracked files from the mods folder, and from VISE's plugins/scripts folders when VISE is installed.
    public int ScanAll()
    {
        if (!IsRunnerConfigured)
            return 0;

        var added = ScanExistingMods(ModLocation.Mods);
        if (HasViseCore)
        {
            added += ScanExistingMods(ModLocation.Plugins);
            added += ScanExistingMods(ModLocation.Scripts);
        }

        return added;
    }

    // Theme ids are validated by the UI's ThemeCatalog; Core only stores the value.
    public void SetTheme(string theme)
    {
        var value = theme?.Trim().ToLowerInvariant();
        _config.Theme = string.IsNullOrWhiteSpace(value) ? "gta6" : value;
    }

    public void SetCloseToTray(bool closeToTray) => _config.CloseToTray = closeToTray;

    public string GetManagedModsDir()
    {
        var appDir = Path.GetDirectoryName(_store.ConfigPath) ?? ConfigStore.GetDefaultAppDataDir();
        var dir = Path.Combine(appDir, _config.ManagedFolderName, "profiles", Current.Id, "mods");
        Directory.CreateDirectory(dir);
        return dir;
    }

    public string GetModsInstallDirectory() => GetTargetDirectory(ModLocation.Mods);

    // mods/ (any casing) for Mods; VISE's plugins/ and scripts/ next to the runner executable otherwise.
    public string GetTargetDirectory(ModLocation location)
    {
        EnsureRunnerDirectory();
        return FindTargetDirectory(Current.RunnerDirectory!, location, create: true)!;
    }

    // When uninstalling with data deletion: takes every mod of every profile out of its runner folders (as Remove does),
    // then removes the manager's own folder from each runner. Returns how many mods were removed.
    public int RemoveAllModsFromRunners()
    {
        var removed = 0;
        foreach (var profile in _config.Profiles.ToList())
        {
            InProfile(profile.Id, () =>
            {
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
        var sources = NormalizeSources(files, location);

        if (!skipDuplicateCheck && TryFindDuplicateMod(sources, location, out var duplicate, out var reason))
            throw new DuplicateModException(reason ?? $"Duplicate mod detected: {duplicate?.Name}");

        var id = Guid.NewGuid().ToString("N")[..8];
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
            foreach (var file in entry.Files)
                MarkManagedTarget(IndexKey(FileLocation(entry, file), file.InstalledName), id);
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
            File.Copy(source.SourcePath, storedPath, overwrite: true);
            stored.Add(new ModFile { StoredPath = storedPath, InstalledName = source.InstalledName, Location = source.Location });
        }

        return stored;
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

    public int ScanExistingMods(ModLocation location)
    {
        if (!IsRunnerConfigured)
            return 0;

        var dir = FindTargetDirectory(Current.RunnerDirectory!, location, create: location == ModLocation.Mods);
        if (dir is null || !Directory.Exists(dir))
            return 0;

        // Hash every tracked file once, rather than once per scanned file.
        var knownHashes = new HashSet<string>(
            Mods.SelectMany(m => m.Files)
                .Where(f => File.Exists(f.StoredPath))
                .Select(f => ComputeSha256(f.StoredPath)),
            StringComparer.OrdinalIgnoreCase);

        var installerKeys = new HashSet<string>(Mods.SelectMany(m => m.InstallerFiles), StringComparer.OrdinalIgnoreCase);

        var added = 0;
        foreach (var file in Directory.EnumerateFiles(dir).Where(f => ModClassifier.IsScannableFile(f, location, Current.FileKind)))
        {
            var fileName = Path.GetFileName(file);
            if (installerKeys.Contains(IndexKey(location, fileName)))
                continue;
            var source = new[] { new ModFileSource(file, fileName) };
            if (TryFindDuplicateMod(source, location, out _, out _, knownHashes))
                continue;

            var mod = AddMod(source, Path.GetFileNameWithoutExtension(fileName), location, markInstalled: true, skipDuplicateCheck: true);
            knownHashes.Add(ComputeSha256(mod.Files[0].StoredPath));
            added++;
        }

        return added;
    }

    public IReadOnlyList<ModEntry> ListMods() => Mods
        .OrderByDescending(m => m.Enabled)
        .ThenBy(m => m.Name, StringComparer.OrdinalIgnoreCase)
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
            throw new FileNotFoundException($"Stored file '{missing.InstalledName}' is missing. The mod may be corrupted.", missing.StoredPath);

        // Check every file first so a conflict doesn't leave the mod half-installed.
        foreach (var file in mod.Files)
        {
            var location = FileLocation(mod, file);
            var installDir = GetTargetDirectory(location);
            var targetPath = PathGuard.CombineRelative(installDir, file.InstalledName);
            if (File.Exists(targetPath) && !IsManagedTarget(IndexKey(location, file.InstalledName)))
                throw new InvalidOperationException($"A file named '{file.InstalledName}' already exists in {LocationFolderName(location)}/ and is not managed by this tool. Move/rename it first.");
        }

        var restored = 0;
        foreach (var file in mod.Files)
        {
            var location = FileLocation(mod, file);
            var installDir = GetTargetDirectory(location);
            if (!PathGuard.IsInside(GetManagedModsDir(), file.StoredPath))
                throw new InvalidOperationException($"'{file.InstalledName}' isn't stored in the manager's folder; remove and re-add the mod.");
            var target = PathGuard.CombineRelative(installDir, file.InstalledName);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);

            // A copy put aside by Disable comes back as it was (keeping any edits made in the runner);
            // otherwise the stored original is copied in.
            var disabled = DisabledPath(location, file.InstalledName);
            if (disabled is not null && File.Exists(disabled))
            {
                File.Move(disabled, target, overwrite: true);
                RemoveEmptyDisabledFolders(disabled);
                restored++;
            }
            else
            {
                File.Copy(file.StoredPath, target, overwrite: true);
            }
            MarkManagedTarget(IndexKey(location, file.InstalledName), mod.Id);
        }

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

        foreach (var file in mod.Files)
        {
            var location = FileLocation(mod, file);
            var installDir = FindTargetDirectory(Current.RunnerDirectory!, location, create: false);
            var key = IndexKey(location, file.InstalledName);
            var targetPath = installDir is null || PathGuard.NormalizeRelative(file.InstalledName) is null
                ? null
                : PathGuard.CombineRelative(installDir, file.InstalledName);

            var disabled = DisabledPath(location, file.InstalledName);
            if (targetPath is not null && File.Exists(targetPath) && (IsManagedTarget(key) || mod.Enabled))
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
            UnmarkManagedTarget(key);
        }

        mod.Enabled = false;
        Log.Info(keepDisabledCopy
            ? $"Disabled '{mod.Name}' ({mod.Id}): files moved to {DisabledFolderName}/."
            : $"Took '{mod.Name}' ({mod.Id}) out of the runner.");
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

    // Uninstalling with "mods" ticked but the mod list kept: every profile's mod files leave its runner
    // folder, and the mods stay listed (disabled) so they can be enabled again after a reinstall.
    public int DeleteAllModsFromRunners()
    {
        var removed = 0;
        foreach (var profile in _config.Profiles.ToList())
        {
            InProfile(profile.Id, () =>
            {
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
        foreach (var profile in _config.Profiles)
            forgotten += profile.Mods.RemoveAll(m => !m.ManagedByInstaller && m.Files.Count > 0);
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

        // Switching an installer-managed mod to manager-managed files: there is nothing of ours to remove first.
        var fromInstaller = mod.ManagedByInstaller;
        mod.ManagedByInstaller = false;
        if (fromInstaller)
            mod.Notes = null;

        // The old files leave the runner entirely, including copies a Disable put in .disabled/,
        // so enabling later can't bring back the previous version.
        var wasEnabled = mod.Enabled;
        if (!fromInstaller)
            TakeOutOfRunner(mod.Id, keepDisabledCopy: false);

        // Copy the new files to a temporary location first, in case a source is one of the old stored files.
        var staging = Path.Combine(AppCache.TempRoot, "staging", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        var staged = sources.Select(s =>
        {
            var stagedName = $"{LocationFolderName(s.Location ?? mod.Location)}/{s.InstalledName}";
            var path = PathGuard.CombineRelative(staging, stagedName);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.Copy(s.SourcePath, path, overwrite: true);
            return new ModFileSource(path, s.InstalledName, s.Location);
        }).ToList();

        DeleteStoredFiles(mod);
        mod.Files = StoreFiles(mod.Id, staged);
        mod.Location = staged[0].Location ?? mod.Location;
        mod.Type = ClassifyMod(staged.Select(f => f.InstalledName));
        if (!string.IsNullOrWhiteSpace(name))
            mod.Name = name.Trim();

        try { Directory.Delete(staging, recursive: true); } catch { /* temp cleanup only */ }

        if (keepEnabled && wasEnabled)
            EnableMod(mod.Id);

        Log.Info($"Replaced the files of '{mod.Name}' ({mod.Id}): {string.Join(", ", mod.Files.Select(f => f.InstalledName))}");
        return mod;
    }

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

    public void ApplyGitHubError(string modId, string error)
    {
        var mod = GetMod(modId);
        mod.UpdateStatus = GitHubUpdateStatus.Error;
        mod.LastCheckedAt = DateTimeOffset.UtcNow;
        mod.LastError = error;
    }

    public (int total, int enabled, int missing, int updates) GetStatus()
    {
        return (
            Mods.Count,
            Mods.Count(m => m.Enabled),
            Mods.Count(m => m.Files.Any(f => !File.Exists(f.StoredPath))),
            Mods.Count(m => m.UpdateStatus == GitHubUpdateStatus.UpdateAvailable));
    }

    public bool IsRunnerConfigured => !string.IsNullOrWhiteSpace(Current.RunnerDirectory) && Directory.Exists(Current.RunnerDirectory);

    public bool HasViseCore => HasViseCoreIn(Current.RunnerDirectory);

    public static bool HasViseCoreIn(string? runnerDirectory) =>
        !string.IsNullOrWhiteSpace(runnerDirectory) && Directory.Exists(runnerDirectory) &&
        Directory.EnumerateFiles(runnerDirectory)
            .Any(f =>
            {
                var name = Path.GetFileName(f);
                return string.Equals(name, "vise_core.dll", StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(name, "libvise_core.so", StringComparison.OrdinalIgnoreCase);
            });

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

    private static string? FindTargetDirectory(string runner, ModLocation location, bool create)
    {
        var trimmed = runner.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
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
            throw new InvalidOperationException("This profile has no runner directory. Use the cog button next to the profile to choose one.");
        if (!Directory.Exists(Current.RunnerDirectory))
            throw new DirectoryNotFoundException($"Configured runner directory does not exist: {Current.RunnerDirectory}");
    }

    // Index keys: bare file names for mods/ (compatible with older indexes), "plugins/x.asi" etc. otherwise.
    private static string IndexKey(ModLocation location, string fileName) =>
        location == ModLocation.Mods ? fileName : $"{LocationFolderName(location)}/{fileName}";

    private string ManagedIndexPath() => Path.Combine(GetRunManagedDir(), "managed-files.txt");

    private bool IsManagedTarget(string key)
    {
        var index = ManagedIndexPath();
        if (!File.Exists(index)) return false;
        return File.ReadAllLines(index).Any(line => string.Equals(ParseIndexLine(line).key, key, StringComparison.OrdinalIgnoreCase));
    }

    private void MarkManagedTarget(string key, string modId)
    {
        var index = ManagedIndexPath();
        var lines = File.Exists(index) ? File.ReadAllLines(index).ToList() : new List<string>();
        lines.RemoveAll(line => string.Equals(ParseIndexLine(line).key, key, StringComparison.OrdinalIgnoreCase));
        lines.Add($"{key}|{modId}");
        File.WriteAllLines(index, lines);
    }

    private void UnmarkManagedTarget(string key)
    {
        var index = ManagedIndexPath();
        if (!File.Exists(index)) return;
        var lines = File.ReadAllLines(index)
            .Where(line => !string.Equals(ParseIndexLine(line).key, key, StringComparison.OrdinalIgnoreCase))
            .ToList();
        File.WriteAllLines(index, lines);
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
