using System.Text.Json;
using Gta6ModManager.Core.Infrastructure;
using Gta6ModManager.Core.Models;

namespace Gta6ModManager.Core.Services;

public sealed record InstallConflict(string Path, string Owner);

// AlreadyInstalled: the target mod already has this version. KeptFiles: edited config files an update keeps.
public sealed record InstallPreview(IReadOnlyList<InstallConflict> Conflicts, bool AlreadyInstalled, string? InstalledVersion,
    IReadOnlyList<string> KeptFiles);

internal sealed record InstallJournal(string Id, string Runner, List<string> Paths, List<string> MissingDirectories);

public sealed partial class ModManager
{
    private string? _installId;
    private string JournalDir => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(ConfigPath))!, "pending-install");
    private string JournalPath => Path.Combine(JournalDir, "plan.json");

    // Save the before-images first. The atomic config replacement is the commit point.
    public async Task<ModEntry> InstallFilesAsync(IReadOnlyList<ModFileSource> files, string name, ModLocation location,
        bool enable, string? replacing = null, Action<string>? setRelease = null)
    {
        await _saveLock.WaitAsync();
        try
        {
            RecoverInstall();
            var sources = NormalizeSources(files, location);
            var old = replacing == null ? null : GetMod(replacing);
            var runnerEntry = Current;
            var before = JsonSerializer.SerializeToUtf8Bytes(_config, CoreJsonContext.Default.ManagerConfig);
            var obsoleteCount = _obsoleteRevisions.Count;
            var id = Guid.NewGuid().ToString("N");
            var paths = new HashSet<string>(OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase);
            void IncludeTarget(ModLocation dest, string relative)
            {
                if (!IsRunnerConfigured) return;
                paths.Add(PathGuard.CombineRelative(PreviewDirectory(runnerEntry.RunnerDirectory!, dest), relative));
                if (DisabledPath(dest, relative) is { } disabled) paths.Add(disabled);
            }
            foreach (var source in sources)
            {
                var dest = source.Location ?? location;
                if (ConflictOwner(dest, source.InstalledName, replacing) is { } owner)
                    throw new DuplicateModException($"{source.InstalledName} belongs to {owner}.");
                if (old == null && DisabledPath(dest, source.InstalledName) is { } disabled && File.Exists(disabled))
                    throw new DuplicateModException($"A disabled copy of {source.InstalledName} already exists.");
                IncludeTarget(dest, source.InstalledName);
            }
            if (old != null)
                foreach (var file in old.Files)
                {
                    IncludeTarget(FileLocation(old, file), file.InstalledName);
                    paths.Add(file.StoredPath);
                }
            if (IsRunnerConfigured)
                paths.Add(Path.Combine(runnerEntry.RunnerDirectory!, _config.ManagedFolderName, "managed-files.txt"));
            var absent = new HashSet<string>();
            Directory.CreateDirectory(JournalDir);
            var plan = new InstallJournal(id, runnerEntry.Id, paths.ToList(), []);
            for (int i = 0; i < plan.Paths.Count; i++)
            {
                var path = plan.Paths[i];
                CheckJournalPath(path);
                for (var dir = Path.GetDirectoryName(path); dir != null && !Directory.Exists(dir); dir = Path.GetDirectoryName(dir))
                    absent.Add(dir);
                if (File.Exists(path)) File.Copy(path, BackupPath(i));
            }
            plan.MissingDirectories.AddRange(absent.OrderByDescending(s => s.Length));
            File.WriteAllText(JournalPath + ".tmp", JsonSerializer.Serialize(plan, CoreJsonContext.Default.InstallJournal));
            File.Move(JournalPath + ".tmp", JournalPath);
            _installId = id;
            try
            {
                var mod = old == null ? AddMod(sources, name, location) : ReplaceModFiles(old.Id, sources);
                if (old == null && enable && IsRunnerConfigured) EnableMod(mod.Id);
                setRelease?.Invoke(mod.Id);
                mod.LastInstallId = id;
                await _store.SaveAsync(_config);
                _installId = null;
                // Committed: a cleanup failure must not report the install as failed. Startup retries it.
                try { RecoverInstall(); } catch (Exception ex) { Log.Info($"Install cleanup deferred: {ex.Message}"); }
                return mod;
            }
            catch (Exception original)
            {
                _installId = null;
                _config = JsonSerializer.Deserialize(before, CoreJsonContext.Default.ManagerConfig)!;
                _obsoleteRevisions.RemoveRange(obsoleteCount, _obsoleteRevisions.Count - obsoleteCount);
                try { RecoverInstall(); }
                catch (Exception recovery) { throw new AggregateException("Install failed and could not be fully rolled back; it will be retried at next start.", original, recovery); }
                throw;
            }
            finally { _installId = null; }
        }
        finally { _saveLock.Release(); }
    }

    // Read-only look at what an install would do, for the preview shown before anything is written.
    public InstallPreview PreviewInstall(IReadOnlyList<(ModLocation Location, string Name)> files, string? replacing, string? version)
    {
        var old = replacing == null ? null : GetMod(replacing);
        var conflicts = new List<InstallConflict>();
        foreach (var (location, name) in files)
        {
            var shown = IsRunnerConfigured ? PathGuard.CombineRelative(PreviewDirectory(Current.RunnerDirectory!, location), name)
                : Path.Combine(LocationFolderName(location), name);
            if (ConflictOwner(location, name, replacing) is { } owner)
                conflicts.Add(new InstallConflict(shown, owner));
            else if (old == null && DisabledPath(location, name) is { } disabled && File.Exists(disabled))
                conflicts.Add(new InstallConflict(shown, "A disabled copy of this file"));
        }

        var same = old != null && !string.IsNullOrWhiteSpace(version) && !string.IsNullOrWhiteSpace(old.DownloadedTag) &&
            string.Equals(old.DownloadedTag.Trim(), version.Trim(), StringComparison.OrdinalIgnoreCase);

        var kept = new List<string>();
        if (old != null && IsRunnerConfigured)
            foreach (var f in old.Files.Where(f => IsConfiguration(f.InstalledName)))
            {
                var location = FileLocation(old, f);
                var live = old.Enabled ? PathGuard.CombineRelative(PreviewDirectory(Current.RunnerDirectory!, location), f.InstalledName)
                    : DisabledPath(location, f.InstalledName);
                if (live == null || !File.Exists(live)) live = f.StoredPath;
                if (f.Customized || File.Exists(live) && File.Exists(f.StoredPath) && ComputeSha256(live) != ComputeSha256(f.StoredPath))
                    kept.Add(f.InstalledName);
            }
        return new InstallPreview(conflicts, same, old?.DownloadedTag, kept);
    }

    private string BackupPath(int i) => Path.Combine(JournalDir, i + ".before");
    private static string TempTarget(string path, string id) => Path.Combine(Path.GetDirectoryName(path)!, "." + id + "-" + Path.GetFileName(path));

    private void PublishInstallFile(string source, string target)
    {
        var temp = TempTarget(target, _installId!);
        File.Copy(source, temp);
        // A marker plus a missing temporary file means the non-overwriting rename succeeded.
        var marker = MarkerPath(target);
        File.WriteAllText(marker, ComputeSha256(temp));
        File.Move(temp, target);
    }

    private string MarkerPath(string path) => Path.Combine(JournalDir,
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(path))) + ".move");

    private void CheckJournalPath(string path)
    {
        var runner = Current.RunnerDirectory;
        if (!PathGuard.IsInside(GetManagedModsDir(), path) &&
            !(runner != null && (PathGuard.IsInside(runner, path) || DisabledRoot() is { } disabled && PathGuard.IsInside(disabled, path))))
            throw new IOException($"Install path is outside this runner: {path}");
        for (var part = path; part != null; part = Path.GetDirectoryName(part))
            if (new FileInfo(part).LinkTarget != null)
                throw new IOException($"Install path passes through a symbolic link: {part}");
    }

    private void RecoverInstall()
    {
        if (!Directory.Exists(JournalDir)) return;
        if (File.Exists(JournalPath))
        {
            var plan = JsonSerializer.Deserialize(File.ReadAllText(JournalPath), CoreJsonContext.Default.InstallJournal)
                ?? throw new IOException("Unreadable pending install.");
            if (!Guid.TryParseExact(plan.Id, "N", out _)) throw new IOException("Invalid pending install ID.");
            InRunner(plan.Runner, () =>
            {
                var committed = Mods.Any(m => m.LastInstallId == plan.Id);
                for (int i = 0; i < plan.Paths.Count; i++)
                {
                    var path = plan.Paths[i];
                    CheckJournalPath(path);
                    var temp = TempTarget(path, plan.Id);
                    if (!committed && File.Exists(BackupPath(i)))
                    {
                        if (!File.Exists(path) || ComputeSha256(path) != ComputeSha256(BackupPath(i)))
                        {
                            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                            File.Copy(BackupPath(i), path, true);
                        }
                    }
                    else if (!committed && File.Exists(path) && !File.Exists(temp) &&
                        File.Exists(MarkerPath(path)) && ComputeSha256(path) == File.ReadAllText(MarkerPath(path)))
                        File.Delete(path);
                    else if (!committed && IsRunnerConfigured && path == Path.Combine(Current.RunnerDirectory!, _config.ManagedFolderName, "managed-files.txt")
                        && File.Exists(path) && !File.Exists(BackupPath(i)))
                        File.Delete(path);
                    if (File.Exists(temp)) File.Delete(temp);
                }
                if (!committed)
                {
                    var generation = PathGuard.Combine(GetManagedModsDir(), plan.Id);
                    if (Directory.Exists(generation)) Directory.Delete(generation, true);
                    foreach (var dir in plan.MissingDirectories)
                    {
                        CheckJournalPath(Path.Combine(dir, "."));
                        if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir);
                    }
                }
                return 0;
            });
        }
        // Remove the manifest last so a failed restoration can be retried on startup.
        File.Delete(JournalPath);
        Directory.Delete(JournalDir, true);
    }
}
