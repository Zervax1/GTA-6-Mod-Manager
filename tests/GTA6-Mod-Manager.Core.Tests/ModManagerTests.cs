using Gta6ModManager.Core.Infrastructure;
using Gta6ModManager.Core.Models;
using Gta6ModManager.Core.Services;
using Xunit;

namespace Gta6ModManager.Core.Tests;

public sealed class ModManagerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "gta6-mod-manager-tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task Update_and_rollback_survive_reload_and_preserve_live_config_edits()
    {
        var runner = Directory.CreateDirectory(Path.Combine(_root, "runner")).FullName;
        var store = new ConfigStore(Path.Combine(_root, "app", "config.json"));
        var manager = new ModManager(store);
        await manager.LoadAsync();
        manager.SetRunnerDirectory(runner);
        var binary = Path.Combine(_root, "example.dll");
        var config = Path.Combine(_root, "example.ini");
        File.WriteAllText(binary, "version one");
        File.WriteAllText(config, "default");
        ModFileSource[] sources = [new(binary, "example.dll"), new(config, "example.ini")];
        var mod = manager.AddMod(sources, "Example");
        mod.DownloadedTag = "v1";
        manager.EnableMod(mod.Id);
        var live = manager.GetTargetDirectory(ModLocation.Mods);
        File.WriteAllText(Path.Combine(live, "example.ini"), "player setting");
        File.WriteAllText(binary, "version two");
        manager.ReplaceModFiles(mod.Id, sources);
        mod.DownloadedTag = "v2";
        Assert.Equal("version two", File.ReadAllText(Path.Combine(live, "example.dll")));
        Assert.Equal("player setting", File.ReadAllText(Path.Combine(live, "example.ini")));
        File.WriteAllText(Path.Combine(live, "example.ini"), "new player setting");
        manager.DisableMod(mod.Id);
        await manager.SaveAsync();
        manager = new ModManager(store);
        await manager.LoadAsync();
        manager.Rollback(mod.Id);
        Assert.True(manager.GetMod(mod.Id).Enabled);
        Assert.Equal("v1", manager.GetMod(mod.Id).DownloadedTag);
        Assert.Equal("version one", File.ReadAllText(Path.Combine(live, "example.dll")));
        Assert.Equal("new player setting", File.ReadAllText(Path.Combine(live, "example.ini")));
        Assert.Equal("Example", manager.ConflictOwner(ModLocation.Mods, "example.dll", null));
        Assert.Null(manager.ConflictOwner(ModLocation.Plugins, "example.dll", null));
        var path = Path.Combine(_root, "list.json");
        File.WriteAllText(path, SharedModList.FromProfile(manager.ActiveProfile).Serialize());
        var item = Assert.Single(SharedModList.Read(path).Mods);
        Assert.Equal(new SharedMod("Example", null, "v1", true), item);
        Assert.DoesNotContain(_root, File.ReadAllText(path));
    }

    [Fact]
    public async Task Config_edit_writes_the_runner_copy_keeps_the_original_and_can_be_reset()
    {
        var runner = Directory.CreateDirectory(Path.Combine(_root, "runner")).FullName;
        var manager = new ModManager(new ConfigStore(Path.Combine(_root, "app", "config.json")));
        await manager.LoadAsync();
        manager.SetRunnerDirectory(runner);
        var ini = Path.Combine(_root, "example.ini");
        var dll = Path.Combine(_root, "example.dll");
        File.WriteAllBytes(ini, [0xEF, 0xBB, 0xBF, .. "a=1\r\nb=2"u8.ToArray()]);
        File.WriteAllText(dll, "binary");
        var mod = manager.AddMod([new(ini, "example.ini"), new(dll, "example.dll")], "Example");
        manager.EnableMod(mod.Id);
        var live = Path.Combine(manager.GetTargetDirectory(ModLocation.Mods), "example.ini");

        var doc = manager.ReadConfigFile(mod.Id, "example.ini", ModLocation.Mods);
        Assert.Equal("a=1\nb=2", doc.Text);
        Assert.True(doc.HasBom);
        Assert.True(doc.UsesCrlf);
        Assert.False(doc.DiffersFromOriginal);

        manager.SaveConfigFile(mod.Id, "example.ini", ModLocation.Mods, "a=5\nb=2", doc);
        var bytes = File.ReadAllBytes(live);
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes[..3]);
        Assert.Equal("a=5\r\nb=2", System.Text.Encoding.UTF8.GetString(bytes[3..]));
        Assert.Equal("a=1\r\nb=2", File.ReadAllText(manager.GetMod(mod.Id).Files.Single(f => f.InstalledName == "example.ini").StoredPath).TrimStart('\uFEFF'));
        Assert.True(manager.ReadConfigFile(mod.Id, "example.ini", ModLocation.Mods).DiffersFromOriginal);
        Assert.False(File.Exists(live + ".gta6mm-edit"));

        manager.ResetConfigFile(mod.Id, "example.ini", ModLocation.Mods);
        Assert.Equal("a=1\nb=2", manager.ReadConfigFile(mod.Id, "example.ini", ModLocation.Mods).Text);

        Assert.Throws<InvalidOperationException>(() => manager.ReadConfigFile(mod.Id, "example.dll", ModLocation.Mods));
        Assert.NotNull(ModManager.CheckConfigSyntax("x.json", "{ nope"));
        Assert.Null(ModManager.CheckConfigSyntax("x.json", "{ \"a\": 1, }"));
    }

    [Fact]
    public async Task Pinned_flag_survives_reload()
    {
        var manager = new ModManager(new ConfigStore(Path.Combine(_root, "app", "config.json")));
        await manager.LoadAsync();
        Directory.CreateDirectory(_root);
        var file = Path.Combine(_root, "example.dll");
        File.WriteAllText(file, "binary");
        var mod = manager.AddMod([new(file, "example.dll")], "Example");
        manager.SetVersionPinned(mod.Id, true);
        await manager.SaveAsync();

        var reloaded = new ModManager(new ConfigStore(Path.Combine(_root, "app", "config.json")));
        await reloaded.LoadAsync();
        Assert.True(reloaded.GetMod(mod.Id).VersionPinned);
    }

    [Fact]
    public async Task Unconfirmed_updates_keep_original_disabled_version_and_leave_foreign_files_untouched()
    {
        var runner = Directory.CreateDirectory(Path.Combine(_root, "runner")).FullName;
        var manager = new ModManager(new ConfigStore(Path.Combine(_root, "app", "config.json")));
        await manager.LoadAsync();
        manager.SetRunnerDirectory(runner);
        var src = Path.Combine(_root, "plugin.dll");
        File.WriteAllText(src, "one");
        ModFileSource[] sources = [new(src, "plugin.dll")];
        var mod = manager.AddMod(sources, "Plugin");
        mod.DownloadedTag = "v1";
        File.WriteAllText(src, "two");
        manager.ReplaceModFiles(mod.Id, sources);
        File.WriteAllText(src, "three");
        manager.ReplaceModFiles(mod.Id, sources);
        var unknown = Path.Combine(manager.GetTargetDirectory(ModLocation.Mods), "other.dll");
        File.WriteAllText(unknown, "unmanaged");
        Assert.Throws<InvalidOperationException>(() => manager.ReplaceModFiles(mod.Id, [new(src, "other.dll")]));
        Assert.Equal("unmanaged", File.ReadAllText(unknown));
        manager.Rollback(mod.Id);
        Assert.False(mod.Enabled);
        Assert.Equal("one", File.ReadAllText(Assert.Single(mod.Files).StoredPath));
        Assert.False(File.Exists(Path.Combine(runner, "mods", "plugin.dll")));
        await manager.SaveAsync();
        manager.ReplaceModFiles(mod.Id, sources);
        var saved = Assert.Single(mod.PreviousVersion!.Files).StoredPath;
        manager.ConfirmVersion(mod.Id);
        await manager.SaveAsync();
        Assert.False(File.Exists(saved));
        Assert.Null(mod.PreviousVersion);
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

    private static string Snapshot(string dir) => !Directory.Exists(dir) ? "" : string.Join("\n",
        Directory.EnumerateFileSystemEntries(dir, "*", SearchOption.AllDirectories).Order()
            .Where(f => File.Exists(f) || dir.EndsWith("runner")).Select(f => f + (File.Exists(f) ? "=" + File.ReadAllText(f) : "/")));

    [Fact]
    public async Task InstallFiles_installs_enabled_mod_and_leaves_no_journal()
    {
        var (manager, runner, source) = await SetUpAsync();
        var mod = await manager.InstallFilesAsync([new(source, "radio.ini", ModLocation.Mods)], "Radio", ModLocation.Mods, true);
        Assert.True(mod.Enabled);
        Assert.True(File.Exists(Path.Combine(runner, "mods", "radio.ini")));
        Assert.False(Directory.Exists(Path.Combine(_root, "appdata", "pending-install")));
    }

    [Fact]
    public async Task Failed_fresh_install_leaves_runner_and_library_unchanged()
    {
        var (manager, runner, source) = await SetUpAsync();
        var other = Path.Combine(_root, "other.dll");
        await File.WriteAllTextAsync(other, "dll");
        var before = Snapshot(runner);
        var storeBefore = Snapshot(Path.Combine(_root, "appdata"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => manager.InstallFilesAsync(
            [new(source, "radio.ini", ModLocation.Mods), new(other, "other.dll", ModLocation.Plugins)],
            "Radio", ModLocation.Mods, true, null, _ => throw new InvalidOperationException("boom")));
        Assert.Empty(manager.ListMods());
        Assert.Equal(before, Snapshot(runner));
        Assert.Equal(storeBefore, Snapshot(Path.Combine(_root, "appdata")));
    }

    [Fact]
    public async Task Failed_update_restores_previous_version_files()
    {
        var (manager, runner, source) = await SetUpAsync();
        var mod = await manager.InstallFilesAsync([new(source, "radio.ini", ModLocation.Mods)], "Radio", ModLocation.Mods, true);
        var v2 = Path.Combine(_root, "v2.ini");
        await File.WriteAllTextAsync(v2, "version 2");
        var before = Snapshot(runner);
        await Assert.ThrowsAsync<InvalidOperationException>(() => manager.InstallFilesAsync(
            [new(v2, "radio.ini", ModLocation.Mods)], "Radio", ModLocation.Mods, true, mod.Id, _ => throw new InvalidOperationException("boom")));
        Assert.Equal(before, Snapshot(runner));
        var kept = Assert.Single(manager.ListMods());
        Assert.Null(kept.PreviousVersion);
        Assert.All(kept.Files, f => Assert.True(File.Exists(f.StoredPath)));
    }

    [Fact]
    public async Task PreviewInstall_reports_conflicts_same_version_and_kept_config()
    {
        var (manager, runner, source) = await SetUpAsync();
        var mod = await manager.InstallFilesAsync([new(source, "radio.ini", ModLocation.Mods)], "Radio", ModLocation.Mods, true,
            setRelease: id => manager.GetMod(id).DownloadedTag = "v1");

        var fresh = manager.PreviewInstall([(ModLocation.Mods, "radio.ini"), (ModLocation.Mods, "free.dll")], null, null);
        var conflict = Assert.Single(fresh.Conflicts);
        Assert.Equal("Radio", conflict.Owner);
        Assert.EndsWith("radio.ini", conflict.Path);

        Assert.Empty(manager.PreviewInstall([(ModLocation.Mods, "radio.ini")], mod.Id, "v2").Conflicts);
        Assert.False(manager.PreviewInstall([(ModLocation.Mods, "radio.ini")], mod.Id, "v2").AlreadyInstalled);
        Assert.True(manager.PreviewInstall([(ModLocation.Mods, "radio.ini")], mod.Id, "V1").AlreadyInstalled);
        Assert.Empty(manager.PreviewInstall([(ModLocation.Mods, "radio.ini")], mod.Id, "v2").KeptFiles);

        await File.WriteAllTextAsync(Path.Combine(runner, "mods", "radio.ini"), "player edit");
        Assert.Equal(["radio.ini"], manager.PreviewInstall([(ModLocation.Mods, "radio.ini")], mod.Id, "v2").KeptFiles);
    }

    [Fact]
    public async Task Interrupted_install_is_rolled_back_at_next_start()
    {
        var (manager, runner, _) = await SetUpAsync();
        await manager.SaveAsync();
        var target = Path.Combine(runner, "mods", "radio.ini");
        var added = Path.Combine(runner, "mods", "new.dll");
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var id = Guid.NewGuid().ToString("N");
        var journalDir = Directory.CreateDirectory(Path.Combine(_root, "appdata", "pending-install")).FullName;
        // As left by a crash: radio.ini overwritten, new.dll published (marker + matching hash), no config commit.
        await File.WriteAllTextAsync(Path.Combine(journalDir, "0.before"), "original");
        await File.WriteAllTextAsync(target, "partial");
        await File.WriteAllTextAsync(added, "dll");
        var marker = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(added))) + ".move";
        await File.WriteAllTextAsync(Path.Combine(journalDir, marker),
            Convert.ToHexString(System.Security.Cryptography.SHA256.HashData("dll"u8.ToArray())));
        var json = System.Text.Json.JsonSerializer.Serialize(new
        {
            id, profile = manager.ActiveProfile.Id, paths = new[] { target, added }, missingDirectories = Array.Empty<string>()
        });
        await File.WriteAllTextAsync(Path.Combine(journalDir, "plan.json"), json);

        var restarted = new ModManager(new ConfigStore(Path.Combine(_root, "appdata", "config.json")));
        await restarted.LoadAsync();

        Assert.Equal("original", await File.ReadAllTextAsync(target));
        Assert.False(File.Exists(added));
        Assert.False(Directory.Exists(journalDir));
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
