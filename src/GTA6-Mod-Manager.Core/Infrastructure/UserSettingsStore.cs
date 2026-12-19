using System.Text.Json;
using Gta6ModManager.Core.Models;

namespace Gta6ModManager.Core.Infrastructure;

// Reads and writes settings.json. The default file is in the local data folder (AppData.LocalRoot), outside the
// installation, so installing a new release never replaces it.
public sealed class UserSettingsStore(string? settingsPath = null)
{
    public const string FileName = "settings.json";

    public string SettingsPath { get; } = settingsPath ?? Path.Combine(AppData.LocalRoot, FileName);

    public bool Exists => File.Exists(SettingsPath);

    // Null when there is no file yet or it can't be read; the caller keeps the settings it has.
    public UserSettings? Load()
    {
        try
        {
            if (!Exists)
                return null;
            var settings = JsonSerializer.Deserialize(File.ReadAllText(SettingsPath), CoreJsonContext.Default.UserSettings);
            if (settings is not null)
                settings.Effects ??= new();
            return settings;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Log.Warn($"Could not read {SettingsPath}; using the settings from config.json. ({ex.Message})");
            return null;
        }
    }

    public async Task SaveAsync(UserSettings settings, CancellationToken cancellationToken = default)
    {
        var temp = NewTempFile();
        try
        {
            await using (var stream = File.Create(temp))
                await JsonSerializer.SerializeAsync(stream, settings, CoreJsonContext.Default.UserSettings, cancellationToken);
            File.Move(temp, SettingsPath, overwrite: true);
        }
        finally { File.Delete(temp); }
    }

    // For loading, which runs on the UI thread at startup: blocking on SaveAsync there would deadlock.
    public void Save(UserSettings settings)
    {
        var temp = NewTempFile();
        try
        {
            using (var stream = File.Create(temp))
                JsonSerializer.Serialize(stream, settings, CoreJsonContext.Default.UserSettings);
            File.Move(temp, SettingsPath, overwrite: true);
        }
        finally { File.Delete(temp); }
    }

    // Written beside the file and moved over it, so a crash mid-write never leaves a half-written settings.json.
    private string NewTempFile()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
        return SettingsPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
    }
}
