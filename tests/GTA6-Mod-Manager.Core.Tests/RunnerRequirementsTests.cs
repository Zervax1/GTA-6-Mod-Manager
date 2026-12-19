using Gta6ModManager.Core.Models;
using Gta6ModManager.Core.Services;
using Xunit;

namespace Gta6ModManager.Core.Tests;

public sealed class RunnerRequirementsTests
{
    // A Windows runner: only the folder and exe are required (the Proton fields are tested separately).
    private static ModRunner Runner(string? dir, string? exe) =>
        new() { Id = "a", Name = "A", RunnerDirectory = dir, RunnerExePath = exe, Platform = RunnerPlatform.Windows };

    [Fact]
    public void A_complete_runner_has_no_missing_fields()
    {
        var runnerEntry = Runner("/games/larp", "/games/larp/larp.exe");

        Assert.Empty(RunnerRequirements.MissingFields(runnerEntry));
        Assert.Null(RunnerRequirements.ErrorText(runnerEntry));
    }

    [Fact]
    public void A_proton_runner_also_needs_a_proton_version_and_command()
    {
        var runnerEntry = Runner("/games/larp", "/games/larp/larp.exe");
        runnerEntry.Platform = RunnerPlatform.LinuxProton;

        Assert.Equal("Missing: Proton version, Proton command", RunnerRequirements.ErrorText(runnerEntry));

        runnerEntry.ProtonPath = "/steam/proton";
        runnerEntry.ProtonCommand = "umu-run larp.exe";
        Assert.Null(RunnerRequirements.ErrorText(runnerEntry));
    }

    [Theory]
    [InlineData(null, "/x/a.exe", "Missing: Runner directory")]
    [InlineData("/x", null, "Missing: Path to runner exe")]
    [InlineData("  ", "", "Missing: Runner directory, Path to runner exe")]
    public void Empty_required_fields_are_reported(string? dir, string? exe, string expected)
    {
        Assert.Equal(expected, RunnerRequirements.ErrorText(Runner(dir, exe)));
    }
}
