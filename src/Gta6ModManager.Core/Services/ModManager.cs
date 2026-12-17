using Gta6ModManager.Core.Infrastructure;
using Gta6ModManager.Core.Models;

namespace Gta6ModManager.Core.Services;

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

    public async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        _config = await _store.LoadAsync(cancellationToken);
    }

    public Task SaveAsync(CancellationToken cancellationToken = default) => _store.SaveAsync(_config, cancellationToken);

    public void SetGameDirectory(string gameDirectory)
    {
        if (string.IsNullOrWhiteSpace(gameDirectory))
            throw new ArgumentException("Game directory cannot be empty.", nameof(gameDirectory));

        var full = Path.GetFullPath(gameDirectory);
        if (!Directory.Exists(full))
            throw new DirectoryNotFoundException($"Game directory does not exist: {full}");

        _config.GameDirectory = full;
    }

    public string GetManagedModsDir()
    {
        var appDir = Path.GetDirectoryName(_store.ConfigPath) ?? ConfigStore.GetDefaultAppDataDir();
        var dir = Path.Combine(appDir, _config.ModsDirectoryName);
        Directory.CreateDirectory(dir);
        return dir;
    }

    public string GetGameManagedDir()
    {
        EnsureGameDirectory();
        var dir = Path.Combine(_config.GameDirectory!, _config.ManagedFolderName);
        Directory.CreateDirectory(dir);
        return dir;
    }

    public ModEntry AddMod(string sourcePath, string? name = null)
    {
        if (string.IsNullOrWhiteSpace(sourcePath))
            throw new ArgumentException("Source path cannot be empty.", nameof(sourcePath));

        var full = Path.GetFullPath(sourcePath);
        if (!File.Exists(full))
            throw new FileNotFoundException("Mod file not found.", full);

        var type = ModClassifier.Classify(full);
        if (type == ModType.Archive)
            throw new NotSupportedException("Archive files are not supported yet. Extract the mod first, then add the .asi/.dll/script file.");
        if (!ModClassifier.IsSupportedInstallFile(full))
            throw new NotSupportedException($"Unsupported mod file type: {Path.GetExtension(full)}. Supported: .asi, .dll, .lua, .cs, .js, .ts, .xml, .ini");

        var id = Guid.NewGuid().ToString("N")[..8];
        var fileName = Path.GetFileName(full);
        var storedName = $"{id}__{fileName}";
        var storedPath = Path.Combine(GetManagedModsDir(), storedName);
        File.Copy(full, storedPath, overwrite: false);

        var entry = new ModEntry
        {
            Id = id,
            Name = string.IsNullOrWhiteSpace(name) ? Path.GetFileNameWithoutExtension(fileName) : name.Trim(),
            SourcePath = storedPath,
            Type = type,
            Enabled = false,
            InstalledFileName = fileName
        };

        _config.Mods.Add(entry);
        return entry;
    }

    public IReadOnlyList<ModEntry> ListMods() => _config.Mods
        .OrderByDescending(m => m.Enabled)
        .ThenBy(m => m.Name, StringComparer.OrdinalIgnoreCase)
        .ThenBy(m => m.Id)
        .ToList();

    public ModEntry GetMod(string id)
    {
        var match = _config.Mods.FirstOrDefault(m => string.Equals(m.Id, id, StringComparison.OrdinalIgnoreCase));
        return match ?? throw new KeyNotFoundException($"Mod not found: {id}");
    }

    public void EnableMod(string id)
    {
        EnsureGameDirectory();
        var mod = GetMod(id);
        if (!File.Exists(mod.SourcePath))
            throw new FileNotFoundException("Stored mod file is missing. The mod may be corrupted.", mod.SourcePath);

        var targetName = mod.InstalledFileName ?? Path.GetFileName(StripIdPrefix(mod.SourcePath));
        var targetPath = Path.Combine(_config.GameDirectory!, targetName);

        if (File.Exists(targetPath) && !IsManagedTarget(targetName))
            throw new InvalidOperationException($"A file named '{targetName}' already exists in the game directory and is not managed by this tool. Move/rename it first.");

        File.Copy(mod.SourcePath, targetPath, overwrite: true);
        MarkManagedTarget(targetName, mod.Id);
        mod.Enabled = true;
        mod.InstalledFileName = targetName;
    }

    public void DisableMod(string id)
    {
        EnsureGameDirectory();
        var mod = GetMod(id);
        var targetName = mod.InstalledFileName ?? Path.GetFileName(StripIdPrefix(mod.SourcePath));
        var targetPath = Path.Combine(_config.GameDirectory!, targetName);

        if (File.Exists(targetPath) && (IsManagedTarget(targetName) || mod.Enabled))
        {
            File.Delete(targetPath);
            UnmarkManagedTarget(targetName);
        }

        mod.Enabled = false;
    }

    public void RemoveMod(string id, bool deleteInstalled = true)
    {
        var mod = GetMod(id);
        if (deleteInstalled && !string.IsNullOrWhiteSpace(_config.GameDirectory) && Directory.Exists(_config.GameDirectory))
        {
            try { DisableMod(mod.Id); } catch { /* best effort */ }
        }

        if (File.Exists(mod.SourcePath))
            File.Delete(mod.SourcePath);

        _config.Mods.Remove(mod);
    }

    public (int total, int enabled, int missing) GetStatus()
    {
        var total = _config.Mods.Count;
        var enabled = _config.Mods.Count(m => m.Enabled);
        var missing = _config.Mods.Count(m => !File.Exists(m.SourcePath));
        return (total, enabled, missing);
    }

    public bool IsGameConfigured => !string.IsNullOrWhiteSpace(_config.GameDirectory) && Directory.Exists(_config.GameDirectory);

    private void EnsureGameDirectory()
    {
        if (string.IsNullOrWhiteSpace(_config.GameDirectory))
            throw new InvalidOperationException("Game directory is not configured.");
        if (!Directory.Exists(_config.GameDirectory))
            throw new DirectoryNotFoundException($"Configured game directory does not exist: {_config.GameDirectory}");
    }

    private string ManagedIndexPath() => Path.Combine(GetGameManagedDir(), "managed-files.txt");

    private bool IsManagedTarget(string fileName)
    {
        var index = ManagedIndexPath();
        if (!File.Exists(index)) return false;
        return File.ReadAllLines(index).Any(line => string.Equals(ParseIndexLine(line).fileName, fileName, StringComparison.OrdinalIgnoreCase));
    }

    private void MarkManagedTarget(string fileName, string modId)
    {
        var index = ManagedIndexPath();
        var lines = File.Exists(index) ? File.ReadAllLines(index).ToList() : new List<string>();
        lines.RemoveAll(line => string.Equals(ParseIndexLine(line).fileName, fileName, StringComparison.OrdinalIgnoreCase));
        lines.Add($"{fileName}|{modId}");
        File.WriteAllLines(index, lines);
    }

    private void UnmarkManagedTarget(string fileName)
    {
        var index = ManagedIndexPath();
        if (!File.Exists(index)) return;
        var lines = File.ReadAllLines(index)
            .Where(line => !string.Equals(ParseIndexLine(line).fileName, fileName, StringComparison.OrdinalIgnoreCase))
            .ToList();
        File.WriteAllLines(index, lines);
    }

    private static (string fileName, string modId) ParseIndexLine(string line)
    {
        var parts = line.Split('|', 2);
        return (parts.Length > 0 ? parts[0] : string.Empty, parts.Length > 1 ? parts[1] : string.Empty);
    }

    private static string StripIdPrefix(string storedPath)
    {
        var name = Path.GetFileName(storedPath);
        var idx = name.IndexOf("__", StringComparison.Ordinal);
        return idx >= 0 && idx + 2 < name.Length ? name[(idx + 2)..] : name;
    }
}
