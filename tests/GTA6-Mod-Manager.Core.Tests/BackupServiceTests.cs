using System.IO.Compression;
using Gta6ModManager.Core.Infrastructure;
using Gta6ModManager.Core.Models;
using Gta6ModManager.Core.Services;
using Xunit;

namespace Gta6ModManager.Core.Tests;

public sealed class BackupServiceTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "gta6-mod-manager-tests", Guid.NewGuid().ToString("N"));

    private async Task<ModManager> NewManagerAsync(string name)
    {
        Directory.CreateDirectory(_root);
        var manager = new ModManager(new ConfigStore(Path.Combine(_root, name, "config.json")));
        await manager.LoadAsync();
        return manager;
    }

    private string WriteSource(string relative, string text)
    {
        var path = Path.Combine(_root, "sources", relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    [Fact]
    public async Task Restore_on_a_new_computer_recreates_profiles_mods_links_and_enabled_state()
    {
        var runner = Path.Combine(_root, "runner");
        Directory.CreateDirectory(runner);

        var source = await NewManagerAsync("source");
        var profile = source.CreateProfile("Main game", RunnerPlatform.LinuxProton);
        source.SetRunnerDirectory(runner);
        var radio = source.AddMod(new[]
        {
            new ModFileSource(WriteSource("radio/radio.asi", "asi"), "radio.asi", ModLocation.Mods),
            new ModFileSource(WriteSource("radio/cfg.ini", "cfg"), "Radio/cfg.ini", ModLocation.Mods)
        }, "Radio");
        source.ApplyGitHubInfo(radio.Id, "codeberg.org", "someone", "radio", "v1.2", "radio.zip", hasAssets: true);
        source.EnableMod(radio.Id);
        source.AddMod(new[] { new ModFileSource(WriteSource("hud/hud.dll", "dll"), "hud.dll", ModLocation.Plugins) }, "Hud");
        source.AddInstallerMod("Big installer mod", "install.sh");
        source.Config.Theme = "gta6";

        var zip = Path.Combine(_root, "backup.zip");
        var exported = new BackupService(source).Export(zip);
        Assert.Equal(2, exported.Mods);
        Assert.Equal(3, exported.Files);
        Assert.Equal(1, exported.SkippedInstallerMods);

        // "Another computer": an empty manager, and the runner's files gone.
        Directory.Delete(runner, recursive: true);
        Directory.CreateDirectory(runner);
        var target = await NewManagerAsync("target");
        var result = new BackupService(target).Import(zip, restoreTheme: true);

        Assert.Contains("Main game", result.Profiles);
        Assert.Equal(2, result.Mods);
        Assert.Equal(1, result.Enabled);
        Assert.Contains(result.Problems, p => p.Contains("Big installer mod"));
        Assert.Equal("gta6", target.Config.Theme);

        var restored = target.Config.Profiles.Single(p => p.Name == "Main game");
        Assert.Equal(RunnerPlatform.LinuxProton, restored.Platform);
        var restoredRadio = restored.Mods.Single(m => m.Name == "Radio");
        Assert.True(restoredRadio.Enabled);
        Assert.Equal("codeberg.org", restoredRadio.RepoHost);
        Assert.Equal("someone", restoredRadio.GitHubOwner);
        Assert.Equal("v1.2", restoredRadio.DownloadedTag);
        Assert.False(restored.Mods.Single(m => m.Name == "Hud").Enabled);
        Assert.Equal("cfg", File.ReadAllText(Path.Combine(runner, "mods", "Radio", "cfg.ini")));
        Assert.Equal("asi", File.ReadAllText(Path.Combine(runner, "mods", "radio.asi")));
    }

    [Fact]
    public async Task Restore_on_the_same_computer_adds_a_renamed_profile_and_leaves_mods_disabled()
    {
        var runner = Path.Combine(_root, "runner");
        Directory.CreateDirectory(runner);
        var manager = await NewManagerAsync("same");
        manager.CreateProfile("Main game");
        manager.SetRunnerDirectory(runner);
        var mod = manager.AddMod(new[] { new ModFileSource(WriteSource("a.asi", "a"), "a.asi") }, "A");
        manager.EnableMod(mod.Id);
        var activeBefore = manager.ActiveProfile.Id;

        var zip = Path.Combine(_root, "backup.zip");
        new BackupService(manager).Export(zip);
        var result = new BackupService(manager).Import(zip, restoreTheme: false);

        Assert.Contains("Main game (restored)", result.Profiles);
        Assert.Equal(0, result.Enabled);
        Assert.Contains(result.Problems, p => p.Contains("another profile already uses"));
        Assert.Equal(activeBefore, manager.ActiveProfile.Id);
        Assert.True(manager.Config.Profiles.Single(p => p.Name == "Main game").Mods.Single().Enabled);
    }

    [Fact]
    public async Task Restore_refuses_unsafe_install_paths_from_a_tampered_backup()
    {
        var manager = await NewManagerAsync("tamper");
        var zip = Path.Combine(_root, "evil.zip");
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            var file = archive.CreateEntry("files/0/0/0");
            using (var w = new StreamWriter(file.Open())) w.Write("payload");
            var manifest = archive.CreateEntry("backup.json");
            using var mw = new StreamWriter(manifest.Open());
            mw.Write("""
                {"format":1,"profiles":[{"name":"Evil","mods":[{"name":"Evil","files":[
                  {"entry":"files/0/0/0","installedName":"../../outside.txt"}]}]}]}
                """);
        }

        var result = new BackupService(manager).Import(zip, restoreTheme: false);
        Assert.Equal(0, result.Mods);
        Assert.Contains(result.Problems, p => p.StartsWith("Evil:"));
        Assert.False(File.Exists(Path.Combine(_root, "outside.txt")));
    }

    [Fact]
    public async Task Import_rejects_a_zip_that_is_not_a_backup()
    {
        var manager = await NewManagerAsync("notbackup");
        var zip = Path.Combine(_root, "random.zip");
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
            archive.CreateEntry("readme.txt");

        Assert.Throws<InvalidDataException>(() => new BackupService(manager).Import(zip, restoreTheme: false));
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
