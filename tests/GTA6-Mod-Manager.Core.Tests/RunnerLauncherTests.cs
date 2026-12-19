using Gta6ModManager.Core.Models;
using Gta6ModManager.Core.Services;
using Xunit;

namespace Gta6ModManager.Core.Tests;

public sealed class RunnerLauncherTests
{
    [Fact]
    public void Script_exports_valid_environment_lines_then_execs_the_command()
    {
        var env = "PROTONPATH=\"/opt/proton ge\"\n\n# a comment\nexport GAMEID=0\nnot a variable\nWINEDLLOVERRIDES=\"xinput1_4=n,b\"\r";
        var script = RunnerLauncher.BuildScript(env, "  umu-run \"/games/larp.exe\" ");

        Assert.Equal(
            "export PROTONPATH=\"/opt/proton ge\"\n" +
            "export GAMEID=0\n" +
            "export WINEDLLOVERRIDES=\"xinput1_4=n,b\"\n" +
            "exec umu-run \"/games/larp.exe\"",
            script);
    }

    [Fact]
    public void Script_without_environment_is_just_the_command()
    {
        Assert.Equal("exec umu-run game.exe", RunnerLauncher.BuildScript(null, "umu-run game.exe"));
    }

    [Fact]
    public void Problem_names_a_missing_exe()
    {
        var runnerEntry = new ModRunner
        {
            Id = "a",
            Name = "Test",
            RunnerDirectory = "/nowhere",
            RunnerExePath = "/nowhere/larp.exe",
            Platform = OperatingSystem.IsWindows() ? RunnerPlatform.Windows : RunnerPlatform.LinuxProton,
            ProtonPath = "/opt/proton",
            ProtonCommand = "umu-run /nowhere/larp.exe",
        };

        Assert.Contains("not found", RunnerLauncher.Problem(runnerEntry));
    }

    [Fact]
    public void Script_redirects_output_to_the_session_file_before_the_command()
    {
        var script = RunnerLauncher.BuildScript("GAMEID=0", "umu-run game.exe", "/logs/it's here/output.log");

        Assert.Equal(
            "export GAMEID=0\n" +
            "exec >>'/logs/it'\\''s here/output.log' 2>&1\n" +
            "exec umu-run game.exe",
            script);
    }

    [Fact]
    public void Script_turns_on_the_proton_log_into_the_session_folder()
    {
        var script = RunnerLauncher.BuildScript(null, "umu-run game.exe", protonLogDir: "/logs/s1");

        Assert.Contains("export PROTON_LOG=1\n", script);
        Assert.Contains("export PROTON_LOG_DIR='/logs/s1'\n", script);
        Assert.EndsWith("exec umu-run game.exe", script);
    }

    [Fact]
    public void Script_output_reaches_the_file_through_sh()
    {
        if (OperatingSystem.IsWindows())
            return;

        var dir = Directory.CreateTempSubdirectory("gta6mm-tail-");
        try
        {
            var output = Path.Combine(dir.FullName, "out put.log");
            var script = RunnerLauncher.BuildScript("GREETING=\"hello there\"", "sh -c 'echo \"$GREETING\"; echo oops >&2'", output);
            using var process = System.Diagnostics.Process.Start("/bin/sh", ["-c", script]);
            process.WaitForExit();

            var tail = new FileTail(output);
            Assert.Equal(["hello there", "oops"], tail.ReadNew());
            Assert.Empty(tail.ReadNew());

            File.AppendAllText(output, "more\npart");
            Assert.Equal(["more"], tail.ReadNew());
            File.AppendAllText(output, "ial\n");
            Assert.Equal(["partial"], tail.ReadNew());
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData("/src/Core/Services/ModManager.Install.cs", "Mods")]
    [InlineData("/src/Core/Services/GitHubReleaseService.cs", "GitHub")]
    [InlineData("C:\\src\\Core\\Services\\RunnerSessions.cs", "Runner")]
    [InlineData("/src/App/Services/AppUpdater.cs", "Install")]
    [InlineData("/src/App/MainWindow.axaml.cs", "App")]
    public void Log_lines_are_sorted_by_the_file_that_wrote_them(string file, string source)
    {
        Assert.Equal(source, Gta6ModManager.Core.Infrastructure.Log.SourceOf(file));
    }
}
