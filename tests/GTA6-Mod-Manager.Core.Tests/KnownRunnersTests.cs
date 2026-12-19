using Gta6ModManager.Core.Infrastructure;
using Gta6ModManager.Core.Services;
using Xunit;

namespace Gta6ModManager.Core.Tests;

public sealed class KnownRunnersTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("gta6mm-known-");

    public void Dispose() => _root.Delete(recursive: true);

    private string Make(params string[] parts)
    {
        var path = Path.Combine([_root.FullName, .. parts]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "x");
        return path;
    }

    private string Dir(params string[] parts) => Path.Combine([_root.FullName, .. parts]);

    [Fact]
    public void Larp_is_found_from_its_bin_folder_or_its_install_folder()
    {
        var game = Make("larpmb", "bin", "larp.exe");
        var launcher = Make("larpmb", "larp-launcher.exe");

        foreach (var folder in new[] { Dir("larpmb", "bin"), Dir("larpmb", "bin") + "/", Dir("larpmb") })
        {
            var known = KnownRunners.Detect(folder);
            Assert.NotNull(known);
            Assert.Equal("larp-more-better", known.Id);
            Assert.Equal(game, known.GameExe);
            Assert.Equal(launcher, known.LauncherExe);
            Assert.Equal(launcher, known.ExeFor(useLauncher: true));
            Assert.Equal(game, known.ExeFor(useLauncher: false));
        }
    }

    // A file that starts like a Linux program (ELF).
    private string MakeNative(params string[] parts)
    {
        var path = Path.Combine([_root.FullName, .. parts]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, [0x7F, (byte)'E', (byte)'L', (byte)'F', 2, 1, 1, 0]);
        return path;
    }

    [Fact]
    public void On_linux_vodka_prefers_its_native_launcher_and_starts_it_without_proton()
    {
        if (OperatingSystem.IsWindows())
            return;
        var game = Make("vodka", "vodka.exe");
        Make("vodka", "vodka-launcher.exe");
        var native = MakeNative("vodka", "vodka-launcher");

        var vodka = KnownRunners.Detect(Dir("vodka"));
        Assert.Equal(native, vodka!.LauncherExe);
        Assert.Equal(game, vodka.ExeFor(useLauncher: false));
        Assert.True(RunnerLauncher.IsNativeExecutable(native));
        Assert.False(RunnerLauncher.IsNativeExecutable(game));

        var runner = new Gta6ModManager.Core.Models.ModRunner
        {
            Id = "v", Name = "vodka", RunnerDirectory = Dir("vodka"), RunnerExePath = native,
            Platform = Gta6ModManager.Core.Models.RunnerPlatform.LinuxProton, ProtonEnvironment = "FOO=bar"
        };
        Assert.Null(RunnerRequirements.ErrorText(runner));   // no Proton version or command needed
        var script = RunnerLauncher.BuildStartInfo(runner, protonLogDir: "/tmp/x").ArgumentList[1];
        Assert.Contains("export FOO=bar", script);
        Assert.EndsWith("exec " + RunnerLauncher.ShellQuote(native), script);
        Assert.DoesNotContain("umu-run", script);
        Assert.DoesNotContain("PROTON_LOG", script);
    }

    [Fact]
    public void A_windows_only_folder_still_uses_the_windows_launcher()
    {
        Make("vodka", "vodka.exe");
        var windows = Make("vodka", "vodka-launcher.exe");
        Make("vodka", "vodka-launcher");   // not a Linux program
        Assert.Equal(windows, KnownRunners.Detect(Dir("vodka"))!.LauncherExe);
    }

    [Fact]
    public void Vodka_has_its_launcher_beside_it_and_an_unknown_folder_is_nothing()
    {
        Make("vodka", "VODKA.exe");
        Make("vodka", "vodka-launcher.exe");
        Make("other", "game.exe");

        var vodka = KnownRunners.Detect(Dir("vodka"));
        Assert.Equal("vodka", vodka?.Id);
        Assert.True(vodka!.HasLauncher);
        Assert.Null(KnownRunners.Detect(Dir("other")));
    }

    private async Task<ModManager> NewManager()
    {
        var manager = new ModManager(new ConfigStore(Dir("appdata", "config.json")));
        await manager.LoadAsync();
        if (manager.ListRunners().Count == 0) manager.CreateRunner("Test runner");
        return manager;
    }

    [Fact]
    public async Task Choosing_the_folder_fills_in_the_exe_and_the_launcher_switch_follows()
    {
        var game = Make("larpmb", "bin", "larp.exe");
        var launcher = Make("larpmb", "larp-launcher.exe");
        var manager = await NewManager();
        var id = manager.ActiveRunner.Id;

        manager.SetRunnerDirectory(Dir("larpmb", "bin"));
        Assert.Equal(game, manager.ActiveRunner.RunnerExePath);

        manager.SetProton(id, "/opt/proton", RunnerLauncher.DefaultProtonCommand(game), "GAMEID=0");
        manager.SetUseLauncher(id, true);
        Assert.Equal(launcher, manager.ActiveRunner.RunnerExePath);
        // The command the form wrote moves with the exe.
        Assert.Equal(RunnerLauncher.DefaultProtonCommand(launcher), manager.ActiveRunner.ProtonCommand);

        manager.SetUseLauncher(id, false);
        Assert.Equal(game, manager.ActiveRunner.RunnerExePath);
    }

    [Fact]
    public async Task An_exe_of_the_users_own_stays_until_they_clear_it()
    {
        var game = Make("larpmb", "bin", "larp.exe");
        Make("larpmb", "larp-launcher.exe");
        var mine = Make("larpmb", "bin", "larp-znver5.exe");
        var manager = await NewManager();
        var id = manager.ActiveRunner.Id;
        manager.SetRunnerDirectory(Dir("larpmb", "bin"));

        manager.SetProton(id, "/opt/proton", "umu-run --my-flags larp.exe", null);
        manager.SetRunnerExePath(id, mine);
        Assert.True(manager.ActiveRunner.RunnerExeCustom);

        manager.SetUseLauncher(id, true);
        Assert.Equal(mine, manager.ActiveRunner.RunnerExePath);
        Assert.Equal("umu-run --my-flags larp.exe", manager.ActiveRunner.ProtonCommand);

        manager.SetUseLauncher(id, false);
        manager.SetRunnerExePath(id, "");
        Assert.False(manager.ActiveRunner.RunnerExeCustom);
        Assert.Equal(game, manager.ActiveRunner.RunnerExePath);
    }

    [Fact]
    public async Task On_load_an_exe_set_by_hand_before_is_kept_and_the_launcher_is_recognised()
    {
        Make("larpmb", "bin", "larp.exe");
        var launcher = Make("larpmb", "larp-launcher.exe");
        var manager = await NewManager();
        manager.SetRunnerDirectory(Dir("larpmb", "bin"));
        manager.ActiveRunner.RunnerExePath = launcher;
        await manager.SaveAsync();

        var reloaded = await NewManager();
        Assert.True(reloaded.ActiveRunner.UseLauncher);
        Assert.False(reloaded.ActiveRunner.RunnerExeCustom);
        Assert.Equal(launcher, reloaded.ActiveRunner.RunnerExePath);
    }

    [Fact]
    public async Task Larp_started_directly_gets_its_run_arguments_and_says_when_it_has_no_game_folder()
    {
        var game = Make("larpmb", "bin", "larp.exe");
        Make("larpmb", "larp-launcher.exe");
        var manager = await NewManager();
        var id = manager.ActiveRunner.Id;
        manager.SetRunnerDirectory(Dir("larpmb", "bin"));
        var runnerEntry = manager.ActiveRunner;

        Assert.Null(KnownRunners.LaunchArguments(runnerEntry));
        Assert.Contains("no game folder", KnownRunners.Detect(runnerEntry)!.DirectProblem);

        File.WriteAllText(Dir("larpmb", "game-dir.txt"), "X:\\games\\GTA VI\\game\r\n");
        File.WriteAllText(Dir("larpmb", "options.ini"), "[x]\n_console = s\n");
        Assert.Equal(["run", "X:\\games\\GTA VI\\game", "--execute", "--console", "series-s"], KnownRunners.LaunchArguments(runnerEntry));

        // Under Proton the arguments follow the plain command; the launcher gets none.
        manager.SetProton(id, "/opt/proton", RunnerLauncher.DefaultProtonCommand(game), null);
        runnerEntry.Platform = Gta6ModManager.Core.Models.RunnerPlatform.LinuxProton;
        var script = RunnerLauncher.BuildStartInfo(runnerEntry, arguments: KnownRunners.LaunchArguments(runnerEntry)).ArgumentList[^1];
        if (!OperatingSystem.IsWindows())
            Assert.EndsWith("larp.exe\" 'run' 'X:\\games\\GTA VI\\game' '--execute' '--console' 'series-s'", script);

        manager.SetUseLauncher(id, true);
        Assert.Null(KnownRunners.LaunchArguments(runnerEntry));
    }
}
