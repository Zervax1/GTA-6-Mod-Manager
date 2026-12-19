using Gta6ModManager.Core.Models;
using Gta6ModManager.Core.Services;
using Xunit;

namespace Gta6ModManager.Core.Tests;

public sealed class VodkaLaunchTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "gta6mm-vodka", Guid.NewGuid().ToString("N"));
    private string Install => Path.Combine(_root, "vodka");
    private string Game => Path.Combine(_root, "Grand Theft Auto VI", "game");

    public VodkaLaunchTests()
    {
        Directory.CreateDirectory(Path.Combine(Install, "linux"));
        Directory.CreateDirectory(Path.Combine(Install, "shader-replace"));
        File.WriteAllText(Path.Combine(Install, "vodka.exe"), "x");
        File.WriteAllText(Path.Combine(Install, "linux", "run.sh"), "#!/bin/sh");
        Directory.CreateDirectory(Game);
        File.WriteAllText(Path.Combine(Game, "game_scarlett_master.exe"), "x");
        File.WriteAllText(Path.Combine(Game, "bindings.ini"), "x");
        // Stands in for the verified Microsoft DLL: a file named "verified" beside vodka.exe counts as it.
        File.WriteAllText(Path.Combine(Install, "d3dcompiler_47.dll"), "verified");
        VodkaLaunch.CompilerCheckForTests = path => File.Exists(path) && File.ReadAllText(path) == "verified";
    }

    public void Dispose()
    {
        VodkaLaunch.CompilerCheckForTests = null;
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    private ModRunner Runner(string? command = null) => new()
    {
        Id = "v", Name = "vodka", RunnerDirectory = Install, RunnerExePath = Path.Combine(Install, "vodka.exe"),
        Platform = RunnerPlatform.LinuxProton, ProtonPath = "/opt/GE-Proton11-18",
        ProtonCommand = command ?? RunnerLauncher.DefaultProtonCommand(Path.Combine(Install, "vodka.exe")),
        ProtonEnvironment = "GAMEID=0\nLARP_RESOLUTION=1920x1080"
    };

    // Portable mode: the launcher's settings beside the exe.
    private void WriteConfig(string json) => File.WriteAllText(Path.Combine(Install, "launcher-config.json"), json);

    [Fact]
    public void Builds_the_run_script_command_from_the_runner_paths_and_the_launcher_settings()
    {
        if (OperatingSystem.IsWindows()) return;
        WriteConfig($$$"""
        {"paths": {"gameDir": "{{{Game}}}", "dataDir": "/data", "cacheDir": ""},
         "linux": {"runner": "proton", "proton": "/somewhere/else", "pins": {"frame_generation": "off"}},
         "launch": {"console": "series-x", "resolution": "2560x1440", "skipIntro": true, "ultimateEdition": true,
                    "viceCityPack": true, "subrenderWorkers": 8, "weatherFix": true, "disableNativeMods": true,
                    "allowTearing": true, "asyncCompute": true, "streamBudget": 6144},
         "theme": {"preset": "ember", "colors": {} } }
        """);

        var plan = VodkaLaunch.Build(Runner(), out var problem);
        Assert.Null(problem);
        var q = RunnerLauncher.ShellQuote;
        Assert.Equal($"bash {q(Path.Combine(Install, "linux", "run.sh"))} {q(Path.Combine(Game, "game_scarlett_master.exe"))} -- " +
                     "'--console' 'series-x' '--stream-budget' '6144' '--' '-skipToIIS'", plan!.Command);
        var env = plan.Environment.Split('\n');
        Assert.Contains("PROTONPATH='/opt/GE-Proton11-18'", env);          // the runner's Proton, not VODKA's
        Assert.Contains($"LARP_SHADER_REPLACE={q(Path.Combine(Install, "shader-replace"))}", env);
        Assert.Contains($"LARP_MNK_BINDINGS={q(Path.Combine(Game, "bindings.ini"))}", env);
        Assert.Contains("LARP_LINUX_DATA='/data'", env);
        Assert.Contains("LARP_OWNED='9PN4LLBR8RCH,9PLVSSH8849X'", env);
        Assert.Contains("LARP_RESOLUTION='2560x1440'", env);
        Assert.Contains("LARP_FRAME_GENERATION='off'", env);
        Assert.Contains("LARP_SUBRENDER_WORKERS='8'", env);
        Assert.Contains("LARP_NO_MODS='1'", env);
        Assert.DoesNotContain(env, l => l.StartsWith("LARP_LINUX_CACHE=") || l.StartsWith("LARP_NO_TEARING="));
    }

    [Fact]
    public void Play_runs_the_script_and_the_runners_own_lines_win()
    {
        if (OperatingSystem.IsWindows()) return;
        WriteConfig($$$"""{"paths": {"gameDir": "{{{Game}}}"}, "launch": {"resolution": "2560x1440"}}""");
        var runner = Runner();
        Assert.True(VodkaLaunch.Applies(runner));
        Assert.Null(RunnerLauncher.Problem(runner));

        var script = RunnerLauncher.BuildStartInfo(runner).ArgumentList[1];
        Assert.Contains("exec bash ", script);
        Assert.DoesNotContain("umu-run", script);
        var vodkaLine = script.IndexOf("export LARP_RESOLUTION='2560x1440'", StringComparison.Ordinal);
        var userLine = script.IndexOf("export LARP_RESOLUTION=1920x1080", StringComparison.Ordinal);
        Assert.True(vodkaLine >= 0 && userLine > vodkaLine);
    }

    [Fact]
    public void A_command_the_user_wrote_and_the_launcher_mode_are_left_alone()
    {
        if (OperatingSystem.IsWindows()) return;
        WriteConfig($$$"""{"paths": {"gameDir": "{{{Game}}}"}}""");
        Assert.False(RunnerLauncher.UsesVodkaScript(Runner("umu-run my-own-thing")));
        var launcherMode = Runner();
        launcherMode.UseLauncher = true;
        Assert.False(VodkaLaunch.Applies(launcherMode));
    }

    [Fact]
    public void Says_why_when_the_game_folder_or_the_scripts_are_missing()
    {
        if (OperatingSystem.IsWindows()) return;
        WriteConfig("""{"paths": {"gameDir": ""}}""");
        Assert.Contains("No game folder is set in VODKA", RunnerLauncher.Problem(Runner()));

        WriteConfig($$$"""{"paths": {"gameDir": "{{{Game}}}"}, "linux": {"protonPrefix": "{{{Path.Combine(_root, "prefix")}}}"}}""");
        File.WriteAllText(Path.Combine(Install, "d3dcompiler_47.dll"), "something else");
        Assert.Contains("shader compiler (d3dcompiler_47.dll) is missing", RunnerLauncher.Problem(Runner()));

        // The compiler in the Proton prefix counts too.
        var system32 = Path.Combine(_root, "prefix", "pfx", "drive_c", "windows", "system32");
        Directory.CreateDirectory(system32);
        File.Delete(Path.Combine(Install, "d3dcompiler_47.dll"));
        File.WriteAllText(Path.Combine(system32, "d3dcompiler_47.dll"), "verified");
        Assert.Null(RunnerLauncher.Problem(Runner()));

        File.Delete(Path.Combine(Install, "linux", "run.sh"));
        Assert.Contains("Linux scripts weren't found", RunnerLauncher.Problem(Runner()));
    }

    [Fact]
    public async Task Installing_the_compiler_runs_vodkas_setup_script_and_reports_the_result()
    {
        if (OperatingSystem.IsWindows()) return;
        WriteConfig($$$"""{"paths": {"gameDir": "{{{Game}}}"}, "linux": {"protonPrefix": "{{{Path.Combine(_root, "prefix")}}}"}}""");
        var exe = Path.Combine(Install, "vodka.exe");
        var dll = Path.Combine(Install, "d3dcompiler_47.dll");
        File.Delete(dll);
        Assert.False(VodkaLaunch.NeedsCompiler(exe));   // no setup.sh: not a Linux install

        // A stand-in for VODKA's script: checks it was asked for the compiler and is run from the install folder.
        var setup = Path.Combine(Install, "linux", "setup.sh");
        File.WriteAllText(setup, "[ \"$1\" = --install-compiler ] || exit 2\nprintf verified > d3dcompiler_47.dll\necho 'Installed the compiler.'\n");
        Assert.True(VodkaLaunch.NeedsCompiler(exe));

        var (ok, output) = await VodkaLaunch.InstallCompilerAsync(exe);
        Assert.True(ok);
        Assert.Equal("Installed the compiler.", output);
        Assert.False(VodkaLaunch.NeedsCompiler(exe));

        // A failing script is reported as failed, with its message.
        File.Delete(dll);
        File.WriteAllText(setup, "echo 'Microsoft SDK cabinet checksum mismatch. Nothing installed.' >&2\nexit 1\n");
        (ok, output) = await VodkaLaunch.InstallCompilerAsync(exe);
        Assert.False(ok);
        Assert.Contains("checksum mismatch", output);
        Assert.True(VodkaLaunch.NeedsCompiler(exe));
    }
}
