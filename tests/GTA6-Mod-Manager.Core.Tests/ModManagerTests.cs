using Gta6ModManager.Core.Infrastructure;
using Gta6ModManager.Core.Models;
using Gta6ModManager.Core.Services;
using Xunit;

namespace Gta6ModManager.Core.Tests;

public sealed class ModManagerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "gta6-mod-manager-tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task Mixed_destination_files_enable_disable_and_remove_independently()
    {
        var appData = Path.Combine(_root, "appdata");
        var runner = Path.Combine(_root, "runner");
        Directory.CreateDirectory(runner);

        var pluginSource = Path.Combine(_root, "plugin", "shared.ini");
        var scriptSource = Path.Combine(_root, "script", "shared.ini");
        Directory.CreateDirectory(Path.GetDirectoryName(pluginSource)!);
        Directory.CreateDirectory(Path.GetDirectoryName(scriptSource)!);
        await File.WriteAllTextAsync(pluginSource, "plugin config");
        await File.WriteAllTextAsync(scriptSource, "script config");

        var manager = new ModManager(new ConfigStore(Path.Combine(appData, "config.json")));
        await manager.LoadAsync();
        manager.SetRunnerDirectory(runner);

        var mod = manager.AddMod(new[]
        {
            new ModFileSource(pluginSource, "shared.ini", ModLocation.Plugins),
            new ModFileSource(scriptSource, "shared.ini", ModLocation.Scripts)
        }, "Mixed destinations");

        Assert.Equal(2, mod.Files.Select(file => file.StoredPath).Distinct(StringComparer.Ordinal).Count());
        Assert.All(mod.Files, file => Assert.True(PathGuard.IsInside(manager.GetManagedModsDir(), file.StoredPath)));

        manager.EnableMod(mod.Id);

        var pluginTarget = Path.Combine(runner, "plugins", "shared.ini");
        var scriptTarget = Path.Combine(runner, "scripts", "shared.ini");
        Assert.Equal("plugin config", await File.ReadAllTextAsync(pluginTarget));
        Assert.Equal("script config", await File.ReadAllTextAsync(scriptTarget));

        manager.DisableMod(mod.Id);
        Assert.False(File.Exists(pluginTarget));
        Assert.False(File.Exists(scriptTarget));

        manager.EnableMod(mod.Id);
        manager.RemoveMod(mod.Id);
        Assert.False(File.Exists(pluginTarget));
        Assert.False(File.Exists(scriptTarget));
        Assert.Empty(manager.ListMods());
    }

    [Fact]
    public async Task Config_round_trip_preserves_each_file_destination()
    {
        var configPath = Path.Combine(_root, "appdata", "config.json");
        var manager = new ModManager(new ConfigStore(configPath));
        await manager.LoadAsync();
        var pluginSource = Path.Combine(_root, "plugin.ini");
        var scriptSource = Path.Combine(_root, "script.ini");
        Directory.CreateDirectory(_root);
        await File.WriteAllTextAsync(pluginSource, "plugin");
        await File.WriteAllTextAsync(scriptSource, "script");

        var mod = manager.AddMod(new[]
        {
            new ModFileSource(pluginSource, "same.ini", ModLocation.Plugins),
            new ModFileSource(scriptSource, "same.ini", ModLocation.Scripts)
        }, "Mixed destinations");
        await manager.SaveAsync();

        var reloaded = new ModManager(new ConfigStore(configPath));
        await reloaded.LoadAsync();
        var saved = reloaded.GetMod(mod.Id);

        Assert.Equal(new[] { ModLocation.Plugins, ModLocation.Scripts },
            saved.Files.Select(file => ModManager.FileLocation(saved, file)).ToArray());
    }

    private async Task<(ModManager Manager, string Runner, string Source)> SetUpAsync()
    {
        var runner = Path.Combine(_root, "runner");
        Directory.CreateDirectory(runner);
        var source = Path.Combine(_root, "source", "radio.ini");
        Directory.CreateDirectory(Path.GetDirectoryName(source)!);
        await File.WriteAllTextAsync(source, "original");

        var manager = new ModManager(new ConfigStore(Path.Combine(_root, "appdata", "config.json")));
        await manager.LoadAsync();
        manager.SetRunnerDirectory(runner);
        return (manager, runner, source);
    }

    [Fact]
    public async Task Disable_moves_files_to_dot_disabled_and_enable_brings_back_edits()
    {
        var (manager, runner, source) = await SetUpAsync();
        var mod = manager.AddMod(new[] { new ModFileSource(source, "Radio/cfg/radio.ini", ModLocation.Mods) }, "Radio");
        manager.EnableMod(mod.Id);

        var target = Path.Combine(runner, "mods", "Radio", "cfg", "radio.ini");
        var disabled = Path.Combine(runner, ModManager.DisabledFolderName, "mods", "Radio", "cfg", "radio.ini");
        await File.WriteAllTextAsync(target, "edited by the user");

        manager.DisableMod(mod.Id);
        Assert.False(File.Exists(target));
        Assert.False(Directory.Exists(Path.Combine(runner, "mods", "Radio")));
        Assert.Equal("edited by the user", await File.ReadAllTextAsync(disabled));

        manager.EnableMod(mod.Id);
        Assert.Equal("edited by the user", await File.ReadAllTextAsync(target));
        Assert.False(Directory.Exists(Path.Combine(runner, ModManager.DisabledFolderName)));
    }

    [Fact]
    public async Task Removing_a_disabled_mod_clears_its_dot_disabled_copy()
    {
        var (manager, runner, source) = await SetUpAsync();
        var mod = manager.AddMod(new[] { new ModFileSource(source, "radio.ini", ModLocation.Mods) }, "Radio");
        manager.EnableMod(mod.Id);
        manager.DisableMod(mod.Id);
        Assert.True(File.Exists(Path.Combine(runner, ModManager.DisabledFolderName, "mods", "radio.ini")));

        manager.RemoveMod(mod.Id);
        Assert.False(Directory.Exists(Path.Combine(runner, ModManager.DisabledFolderName)));
        Assert.False(File.Exists(Path.Combine(runner, "mods", "radio.ini")));
    }

    [Fact]
    public async Task Updating_a_disabled_mod_drops_the_old_disabled_files()
    {
        var (manager, runner, source) = await SetUpAsync();
        var mod = manager.AddMod(new[] { new ModFileSource(source, "radio.ini", ModLocation.Mods) }, "Radio");
        manager.EnableMod(mod.Id);
        manager.DisableMod(mod.Id);

        var newSource = Path.Combine(_root, "v2", "radio.ini");
        Directory.CreateDirectory(Path.GetDirectoryName(newSource)!);
        await File.WriteAllTextAsync(newSource, "version 2");
        manager.ReplaceModFiles(mod.Id, new[] { new ModFileSource(newSource, "radio.ini", ModLocation.Mods) });
        Assert.False(Directory.Exists(Path.Combine(runner, ModManager.DisabledFolderName)));

        manager.EnableMod(mod.Id);
        Assert.Equal("version 2", await File.ReadAllTextAsync(Path.Combine(runner, "mods", "radio.ini")));
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_root))
                Directory.Delete(_root, recursive: true);
        }
        catch
        {
        }
    }
}