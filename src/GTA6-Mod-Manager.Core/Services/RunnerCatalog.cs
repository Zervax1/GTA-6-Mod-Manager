using System.Text.Json;
using Gta6ModManager.Core.Infrastructure;
using Gta6ModManager.Core.Models;

namespace Gta6ModManager.Core.Services;

// Loads runner definitions from two JSON files:
// - authoritative-runners.json, bundled with the app (read-only, shipped by us)
// - custom-runners.json, stored next to the app config (user additions)
//
// The two are merged by id (custom overrides authoritative for the same id, though that
// shouldn't normally happen). The catalog is small and loaded on demand.
public static class RunnerCatalog
{
    private const string AuthoritativeFileName = "authoritative-runners.json";
    private const string CustomFileName = "custom-runners.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        TypeInfoResolver = CoreJsonContext.Default
    };

    public static string CustomRunnersPath => Path.Combine(
        OperatingSystem.IsWindows()
            ? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share"),
        "GTA6MM", CustomFileName);

    public static IReadOnlyList<RunnerDefinition> LoadAll()
    {
        var byId = new Dictionary<string, RunnerDefinition>(StringComparer.OrdinalIgnoreCase);
        foreach (var def in LoadAuthoritative())
            byId[def.Id] = def;
        foreach (var def in LoadCustom())
            byId[def.Id] = def; // custom wins on id collision
        return byId.Values
            .OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static IReadOnlyList<RunnerDefinition> LoadAuthoritative() => LoadFrom(AuthoritativePath(), authoritative: true);
    public static IReadOnlyList<RunnerDefinition> LoadCustom()
    {
        var legacy = Path.Combine(ConfigStore.GetDefaultAppDataDir(), CustomFileName);
        if (!File.Exists(CustomRunnersPath) && File.Exists(legacy))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(CustomRunnersPath)!);
            File.Copy(legacy, CustomRunnersPath, overwrite: false);
        }
        return LoadFrom(CustomRunnersPath, authoritative: false);
    }

    public static RunnerDefinition? FindById(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
            return null;
        return LoadAll().FirstOrDefault(d => string.Equals(d.Id, id, StringComparison.OrdinalIgnoreCase));
    }

    // Finds the catalog definition that matches a repo (used to detect if an installed runner is a known runner).
    public static RunnerDefinition? FindByRepo(string? host, string owner, string repo)
    {
        var key = RepoHosts.Key(host, owner, repo);
        return LoadAll().FirstOrDefault(d => d.HasRepo && string.Equals(d.RepoKey, key, StringComparison.OrdinalIgnoreCase));
    }

    public static void AddCustom(RunnerDefinition definition)
    {
        if (string.IsNullOrWhiteSpace(definition.Id))
            throw new ArgumentException("Runner id cannot be empty.", nameof(definition));
        if (string.IsNullOrWhiteSpace(definition.Name))
            throw new ArgumentException("Runner name cannot be empty.", nameof(definition));

        var list = LoadCustom().ToList();
        var existing = list.FindIndex(d => string.Equals(d.Id, definition.Id, StringComparison.OrdinalIgnoreCase));
        definition.IsAuthoritative = false;
        if (existing >= 0)
            list[existing] = definition;
        else
            list.Add(definition);
        SaveCustom(list);
    }

    public static void RemoveCustom(string id)
    {
        var list = LoadCustom().Where(d => !string.Equals(d.Id, id, StringComparison.OrdinalIgnoreCase)).ToList();
        SaveCustom(list);
    }

    private static void SaveCustom(IReadOnlyList<RunnerDefinition> list)
    {
        var path = CustomRunnersPath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var json = JsonSerializer.Serialize(list.ToList(), CoreJsonContext.Default.ListRunnerDefinition);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, json);
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    private static IReadOnlyList<RunnerDefinition> LoadFrom(string path, bool authoritative)
    {
        try
        {
            string json;
            if (File.Exists(path))
                json = File.ReadAllText(path);
            else if (authoritative)
            {
                using var stream = typeof(RunnerCatalog).Assembly.GetManifestResourceStream(AuthoritativeFileName);
                if (stream is null) return [];
                using var reader = new StreamReader(stream);
                json = reader.ReadToEnd();
            }
            else
                return [];
            var list = JsonSerializer.Deserialize(json, CoreJsonContext.Default.ListRunnerDefinition) ?? [];
            var result = new List<RunnerDefinition>(list.Count);
            foreach (var item in list)
            {
                if (string.IsNullOrWhiteSpace(item.Id) || string.IsNullOrWhiteSpace(item.Name) || (authoritative && string.IsNullOrWhiteSpace(item.GameExe)))
                    continue;
                item.IsAuthoritative = authoritative;
                item.Id = item.Id.Trim();
                item.Name = item.Name.Trim();
                item.GameExe = item.GameExe?.Trim() ?? string.Empty;
                item.LauncherExe = string.IsNullOrWhiteSpace(item.LauncherExe) ? null : item.LauncherExe.Trim();
                item.LinuxLauncherExe = string.IsNullOrWhiteSpace(item.LinuxLauncherExe) ? null : item.LinuxLauncherExe.Trim();
                item.RepoHost = string.IsNullOrWhiteSpace(item.RepoHost) ? null : item.RepoHost.Trim();
                item.RepoOwner = string.IsNullOrWhiteSpace(item.RepoOwner) ? null : item.RepoOwner.Trim();
                item.RepoName = string.IsNullOrWhiteSpace(item.RepoName) ? null : item.RepoName.Trim();
                result.Add(item);
            }
            return result;
        }
        catch (Exception ex)
        {
            Log.Warn($"Could not read runner definitions from {path}: {ex.Message}");
            return [];
        }
    }

    private static string AuthoritativePath()
    {
        // 1) next to the app binary (installed / build output)
        var baseDir = AppContext.BaseDirectory;
        var besideApp = Path.Combine(baseDir, AuthoritativeFileName);
        if (File.Exists(besideApp))
            return besideApp;

        // 2) dev layout: Assets/Data/authoritative-runners.json copied to output as content
        var inData = Path.Combine(baseDir, "Assets", "Data", AuthoritativeFileName);
        if (File.Exists(inData))
            return inData;

        // 3) source tree fallback (useful when running with dotnet run from project dir)
        var source = Path.GetFullPath(Path.Combine(baseDir, "..", "..", "..", "Assets", "Data", AuthoritativeFileName));
        if (File.Exists(source))
            return source;

        return besideApp; // default (may not exist) -> LoadFrom returns []
    }
}
