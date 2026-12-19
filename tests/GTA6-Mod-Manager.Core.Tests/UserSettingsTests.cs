using Gta6ModManager.Core.Infrastructure;
using Xunit;

namespace Gta6ModManager.Core.Tests;

public sealed class UserSettingsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "gta6-mod-manager-tests", Guid.NewGuid().ToString("N"));

    public UserSettingsTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    private string ConfigPath => Path.Combine(_root, "config.json");
    private string SettingsPath => Path.Combine(_root, UserSettingsStore.FileName);

    [Fact]
    public void Preferences_from_an_older_config_move_into_settings_json()
    {
        File.WriteAllText(ConfigPath, """{ "theme": "neon", "closeToTray": false }""");

        var config = new ConfigStore(ConfigPath).Load();

        Assert.Equal("neon", config.Theme);
        Assert.False(config.CloseToTray);
        Assert.True(File.Exists(SettingsPath));
        var settings = new UserSettingsStore(SettingsPath).Load()!;
        Assert.Equal("neon", settings.Theme);
        Assert.False(settings.CloseToTray);
    }

    [Fact]
    public void Settings_json_wins_over_config_json()
    {
        File.WriteAllText(ConfigPath, """{ "theme": "gta6" }""");
        File.WriteAllText(SettingsPath, """{ "theme": "sunset" }""");

        Assert.Equal("sunset", new ConfigStore(ConfigPath).Load().Theme);
    }

    [Fact]
    public async Task Saving_keeps_the_theme_even_if_config_json_is_replaced()
    {
        var store = new ConfigStore(ConfigPath);
        var config = store.Load();
        config.Theme = "ice";
        config.Effects.Glow = 80;
        await store.SaveAsync(config);

        File.Delete(ConfigPath);
        var reloaded = new ConfigStore(ConfigPath).Load();

        Assert.Equal("ice", reloaded.Theme);
        Assert.Equal(80, reloaded.Effects.Glow);
    }

    [Fact]
    public void An_unreadable_settings_file_falls_back_to_config_json()
    {
        File.WriteAllText(ConfigPath, """{ "theme": "rose" }""");
        File.WriteAllText(SettingsPath, "not json");

        Assert.Equal("rose", new ConfigStore(ConfigPath).Load().Theme);
    }
}
