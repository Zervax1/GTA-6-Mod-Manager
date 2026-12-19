using Gta6ModManager.Core.Models;
using Gta6ModManager.Core.Services;
using Xunit;

namespace Gta6ModManager.Core.Tests;

public sealed class RunnerLogFilesTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("gta6mm-logs-");

    public void Dispose() => _root.Delete(recursive: true);

    private string Make(params string[] parts)
    {
        var path = Path.Combine([_root.FullName, .. parts]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "x");
        return path;
    }

    private ModRunner Runner(string exe, string? gameFolder = null) => new()
    {
        Id = "a",
        Name = "Test",
        RunnerDirectory = gameFolder ?? Path.GetDirectoryName(exe),
        RunnerExePath = exe,
    };

    [Fact]
    public void Larp_in_bin_follows_its_launcher_logs_crash_logs_and_the_session_mirror()
    {
        var exe = Make("larp", "bin", "larp.exe");
        Make("larp", "larp-launcher.exe");
        var crashes = Make("larp", "data", "4D5307E6", "crashes.log");
        var session = Path.Combine(_root.FullName, "session");

        var runnerEntry = Runner(exe);
        Assert.True(RunnerLogFiles.IsLarp(runnerEntry));

        var files = RunnerLogFiles.Find(runnerEntry, session, larpLogFile: true);
        Assert.Contains(files, f => f.Label == "larp" && f.Path == Path.Combine(session, "larp.log") && f.CopyName is null);
        Assert.Contains(files, f => f.Label == "play.log" && f.Path == Path.Combine(_root.FullName, "larp", "logs", "play.log"));
        var crash = Assert.Single(files, f => f.Label == "crashes");
        Assert.Equal(crashes, crash.Path);
        Assert.False(crash.Fresh);
        Assert.Equal(1, crash.StartLength);
    }

    [Fact]
    public void Vise_in_the_game_folder_is_followed_once()
    {
        var exe = Make("game", "game.exe");
        Make("game", "vise_core.dll");

        var files = RunnerLogFiles.Find(Runner(exe), Path.Combine(_root.FullName, "s"), larpLogFile: false);

        Assert.False(RunnerLogFiles.IsLarp(Runner(exe)));
        Assert.Equal(["VISE", "VISE console", "VISE trace"], files.Select(f => f.Label));
        Assert.True(files[0].Fresh);
        Assert.False(files[1].Fresh);
    }

    [Fact]
    public void A_file_that_only_grows_counts_once_it_grew_and_is_read_from_where_it_was()
    {
        var path = Make("game", "vise_console.log");
        var file = new SessionLogFile { Label = "VISE console", Path = path, Fresh = false, StartLength = 1 };
        Assert.False(RunnerLogFiles.WrittenSince(file, DateTime.Now));

        File.AppendAllText(path, "\nnew line\n");
        Assert.True(RunnerLogFiles.WrittenSince(file, DateTime.Now));
        Assert.Equal(["", "new line"], new FileTail(path, file.StartLength).ReadNew());
    }

    [Fact]
    public void Larp_log_file_is_exported_unless_the_runner_sets_it()
    {
        var extra = new Dictionary<string, string> { ["LARP_LOG_FILE"] = RunnerLogFiles.WinePath("/home/me/logs/larp.log") };
        var script = RunnerLauncher.BuildScript("GAMEID=0", "umu-run larp.exe", extraEnvironment: extra);

        Assert.Contains("export LARP_LOG_FILE='Z:\\home\\me\\logs\\larp.log'\n", script);
        Assert.True(RunnerLauncher.SetsVariable("GAMEID=0\nexport LARP_LOG_FILE=C:\\x.log", "LARP_LOG_FILE"));
        Assert.False(RunnerLauncher.SetsVariable("LARP_LOG=info", "LARP_LOG_FILE"));
    }
}
