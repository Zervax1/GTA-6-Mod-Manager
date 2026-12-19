using Gta6ModManager.Core.Infrastructure;
using Gta6ModManager.Core.Models;
using Gta6ModManager.Core.Services;
using Xunit;

namespace Gta6ModManager.Core.Tests;

public sealed class ModManagerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "gta6-mod-manager-tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task Catalog_identity_is_preserved_independently_of_runner_name()
    {
        var store = new ConfigStore(Path.Combine(_root, "identity.json"));
        var manager = new ModManager(store);
        await manager.LoadAsync();
        var custom = manager.CreateRunner("My runner");
        custom.CatalogId = "custom-" + custom.Id;
        var vodka = manager.CreateRunner("Vodka");
        vodka.CatalogId = "vodka";
        await manager.SaveAsync();
        await manager.LoadAsync();
        Assert.Equal("custom-" + custom.Id, manager.GetRunner(custom.Id).CatalogId);
        Assert.Equal("vodka", manager.GetRunner(vodka.Id).CatalogId);
    }

    [Fact]
    public async Task Removing_last_runner_stays_empty_after_reload_and_keeps_files()
    {
        var folder = Path.Combine(_root, "last-runner");
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, "runner.exe");
        await File.WriteAllTextAsync(file, "runner");
        var store = new ConfigStore(Path.Combine(_root, "config.json"));
        var manager = new ModManager(store);
        await manager.LoadAsync();
        var runner = manager.CreateRunner("Last runner");
        manager.SetRunnerDirectory(folder, runner.Id);
        manager.DeleteRunner(runner.Id);
        await manager.SaveAsync();
        await manager.LoadAsync();
        Assert.Empty(manager.ListRunners());
        Assert.Null(manager.Config.ActiveRunnerId);
        Assert.False(manager.IsRunnerConfigured);
        Assert.Empty(manager.ListMods());
        Assert.True(File.Exists(file));
    }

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
    public async Task Mod_folder_moves_whole_unless_it_holds_other_files()
    {
        var appData = Path.Combine(_root, "appdata");
        var runner = Path.Combine(_root, "runner");
        var source = Path.Combine(_root, "src");
        Directory.CreateDirectory(runner);
        Directory.CreateDirectory(source);
        var sources = new List<ModFileSource>();
        foreach (var name in new[] { "Pack/a.dat", "Pack/deep/b.dat", "loose.dat" })
        {
            var path = Path.Combine(source, name.Replace('/', '_'));
            await File.WriteAllTextAsync(path, name);
            sources.Add(new ModFileSource(path, name));
        }

        var manager = new ModManager(new ConfigStore(Path.Combine(appData, "config.json")));
        await manager.LoadAsync();
        manager.SetRunnerDirectory(runner);
        var mod = manager.AddMod(sources, "Pack");
        var mods = Path.Combine(runner, "mods");
        var disabled = Path.Combine(runner, ModManager.DisabledFolderName, "mods");

        // Own folder: moved whole, edits kept both ways.
        manager.EnableMod(mod.Id);
        await File.WriteAllTextAsync(Path.Combine(mods, "Pack", "deep", "b.dat"), "edited");
        manager.DisableMod(mod.Id);
        Assert.False(Directory.Exists(Path.Combine(mods, "Pack")));
        Assert.False(File.Exists(Path.Combine(mods, "loose.dat")));
        Assert.Equal("edited", await File.ReadAllTextAsync(Path.Combine(disabled, "Pack", "deep", "b.dat")));
        manager.EnableMod(mod.Id);
        Assert.Equal("edited", await File.ReadAllTextAsync(Path.Combine(mods, "Pack", "deep", "b.dat")));
        Assert.Equal("loose.dat", await File.ReadAllTextAsync(Path.Combine(mods, "loose.dat")));
        Assert.False(Directory.Exists(Path.Combine(runner, ModManager.DisabledFolderName)));

        // A file written into the mod's own folder after install belongs to the mod: it goes aside and comes back with it,
        // and a settings-like one is kept in .disabled/ when the mod is removed.
        var userFile = Path.Combine(mods, "Pack", "mine.txt");
        await File.WriteAllTextAsync(userFile, "user");
        manager.DisableMod(mod.Id);
        Assert.False(Directory.Exists(Path.Combine(mods, "Pack")));
        Assert.True(File.Exists(Path.Combine(disabled, "Pack", "a.dat")));
        Assert.Equal("user", await File.ReadAllTextAsync(Path.Combine(disabled, "Pack", "mine.txt")));
        manager.EnableMod(mod.Id);
        Assert.True(File.Exists(Path.Combine(mods, "Pack", "a.dat")));
        Assert.Equal("edited", await File.ReadAllTextAsync(Path.Combine(mods, "Pack", "deep", "b.dat")));
        Assert.Equal("user", await File.ReadAllTextAsync(userFile));

        manager.RemoveMod(mod.Id);
        Assert.False(Directory.Exists(Path.Combine(mods, "Pack")));
        Assert.Equal("user", await File.ReadAllTextAsync(Path.Combine(disabled, "Pack", "mine.txt")));
    }

    // A mod with many files used to rewrite the managed-files index once per file.
    [Fact]
    public async Task Mod_with_many_files_enables_and_disables_quickly_and_keeps_the_index_right()
    {
        const int count = 1500;
        var appData = Path.Combine(_root, "appdata");
        var runner = Path.Combine(_root, "runner");
        var source = Path.Combine(_root, "big");
        Directory.CreateDirectory(runner);
        Directory.CreateDirectory(source);
        var sources = new List<ModFileSource>();
        for (var i = 0; i < count; i++)
        {
            var path = Path.Combine(source, $"file{i}.dat");
            await File.WriteAllTextAsync(path, i.ToString());
            sources.Add(new ModFileSource(path, $"big/sub{i % 10}/file{i}.dat"));
        }

        var manager = new ModManager(new ConfigStore(Path.Combine(appData, "config.json")));
        await manager.LoadAsync();
        manager.SetRunnerDirectory(runner);
        var mod = manager.AddMod(sources, "Big mod");
        var index = Path.Combine(manager.GetRunManagedDir(), "managed-files.txt");

        var watch = System.Diagnostics.Stopwatch.StartNew();
        manager.EnableMod(mod.Id);
        manager.DisableMod(mod.Id);
        manager.EnableMod(mod.Id);
        watch.Stop();

        Assert.Equal(count, Directory.EnumerateFiles(Path.Combine(runner, "mods"), "*.dat", SearchOption.AllDirectories).Count());
        Assert.Equal(count, File.ReadAllLines(index).Count(line => line.EndsWith("|" + mod.Id)));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"Took {watch.Elapsed}");

        manager.DisableMod(mod.Id);
        Assert.False(Directory.Exists(Path.Combine(runner, "mods", "big")));
        Assert.Empty(File.ReadAllLines(index));
        Console.WriteLine($"TIMING enable+disable+enable of {count} files: {watch.ElapsedMilliseconds} ms");
    }

    [Fact]
    public async Task Config_round_trip_preserves_each_file_destination()
    {
        var configPath = Path.Combine(_root, "appdata", "config.json");
        var manager = new ModManager(new ConfigStore(configPath));
        await manager.LoadAsync();
        manager.CreateRunner("Test runner");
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

    // A radio plugin: radio.asi loose in plugins/ and its own folder plugins/Radio/ holding radio.ini.
    private async Task<(ModManager Manager, string Runner, ModEntry Mod)> SetUpFolderModAsync()
    {
        var (manager, runner, source) = await SetUpAsync();
        var asi = Path.Combine(_root, "source", "radio.asi");
        await File.WriteAllTextAsync(asi, "plugin");
        var mod = manager.AddMod(new[]
        {
            new ModFileSource(asi, "radio.asi", ModLocation.Plugins),
            new ModFileSource(source, "Radio/radio.ini", ModLocation.Plugins)
        }, "Radio", ModLocation.Plugins);
        manager.EnableMod(mod.Id);
        return (manager, runner, mod);
    }

    [Fact]
    public async Task Files_a_mod_writes_into_its_folder_move_with_disable_and_enable()
    {
        var (manager, runner, mod) = await SetUpFolderModAsync();
        var folder = Path.Combine(runner, "plugins", "Radio");
        await File.WriteAllTextAsync(Path.Combine(folder, "radio.log"), "log");
        Directory.CreateDirectory(Path.Combine(folder, "cache"));
        await File.WriteAllTextAsync(Path.Combine(folder, "cache", "art.bin"), "art");

        manager.DisableMod(mod.Id);
        Assert.False(Directory.Exists(folder));
        var aside = Path.Combine(runner, ModManager.DisabledFolderName, "plugins", "Radio");
        Assert.True(File.Exists(Path.Combine(aside, "radio.log")));
        Assert.True(File.Exists(Path.Combine(aside, "cache", "art.bin")));

        manager.EnableMod(mod.Id);
        Assert.Equal("log", await File.ReadAllTextAsync(Path.Combine(folder, "radio.log")));
        Assert.Equal("art", await File.ReadAllTextAsync(Path.Combine(folder, "cache", "art.bin")));
        Assert.False(Directory.Exists(Path.Combine(runner, ModManager.DisabledFolderName)));
    }

    [Fact]
    public async Task Removing_a_mod_keeps_settings_it_wrote_and_a_reinstall_gets_them_back()
    {
        var (manager, runner, mod) = await SetUpFolderModAsync();
        var folder = Path.Combine(runner, "plugins", "Radio");
        await File.WriteAllTextAsync(Path.Combine(folder, "subsonic.ini"), "server=home");
        await File.WriteAllTextAsync(Path.Combine(folder, "radio.log"), "log");

        manager.RemoveMod(mod.Id);
        Assert.False(Directory.Exists(folder));
        var aside = Path.Combine(runner, ModManager.DisabledFolderName, "plugins", "Radio");
        Assert.Equal("server=home", await File.ReadAllTextAsync(Path.Combine(aside, "subsonic.ini")));
        Assert.False(File.Exists(Path.Combine(aside, "radio.log")));

        var (_, _, again) = (manager, runner, await ReinstallFolderModAsync(manager));
        Assert.Equal("server=home", await File.ReadAllTextAsync(Path.Combine(folder, "subsonic.ini")));
        Assert.False(Directory.Exists(Path.Combine(runner, ModManager.DisabledFolderName)));
        Assert.True(again.Enabled);
    }

    private async Task<ModEntry> ReinstallFolderModAsync(ModManager manager)
    {
        var asi = Path.Combine(_root, "source", "radio.asi");
        var ini = Path.Combine(_root, "source", "radio.ini");
        await File.WriteAllTextAsync(asi, "plugin");
        var mod = manager.AddMod(new[]
        {
            new ModFileSource(asi, "radio.asi", ModLocation.Plugins),
            new ModFileSource(ini, "Radio/radio.ini", ModLocation.Plugins)
        }, "Radio", ModLocation.Plugins);
        manager.EnableMod(mod.Id);
        return mod;
    }

    [Fact]
    public async Task A_folder_shared_with_another_mod_is_not_taken_along()
    {
        var (manager, runner, mod) = await SetUpFolderModAsync();
        var other = Path.Combine(_root, "source", "addon.ini");
        await File.WriteAllTextAsync(other, "addon");
        var addon = manager.AddMod(new[] { new ModFileSource(other, "Radio/addon.ini", ModLocation.Plugins) }, "Addon", ModLocation.Plugins);
        manager.EnableMod(addon.Id);
        var folder = Path.Combine(runner, "plugins", "Radio");
        await File.WriteAllTextAsync(Path.Combine(folder, "radio.log"), "log");

        manager.DisableMod(mod.Id);
        Assert.True(File.Exists(Path.Combine(folder, "radio.log")));
        Assert.True(File.Exists(Path.Combine(folder, "addon.ini")));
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