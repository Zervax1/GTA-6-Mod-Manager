using Gta6ModManager.Core.Models;
using Gta6ModManager.Core.Services;
using Xunit;

namespace Gta6ModManager.Core.Tests;

public sealed class RunnerRequirementsTests
{
    private static ModProfile Profile(string? dir, string? exe) =>
        new() { Id = "a", Name = "A", RunnerDirectory = dir, RunnerExePath = exe };

    [Fact]
    public void A_complete_runner_has_no_missing_fields()
    {
        var profile = Profile("/games/larp", "/games/larp/larp.exe");

        Assert.Empty(RunnerRequirements.MissingFields(profile));
        Assert.Null(RunnerRequirements.ErrorText(profile));
    }

    [Fact]
    public void A_proton_runner_also_needs_a_proton_version_and_command()
    {
        var profile = Profile("/games/larp", "/games/larp/larp.exe");
        profile.Platform = RunnerPlatform.LinuxProton;

        Assert.Equal("Missing: Proton version, Proton command", RunnerRequirements.ErrorText(profile));

        profile.ProtonPath = "/steam/proton";
        profile.ProtonCommand = "umu-run larp.exe";
        Assert.Null(RunnerRequirements.ErrorText(profile));
    }

    [Theory]
    [InlineData(null, "/x/a.exe", "Missing: Runner directory")]
    [InlineData("/x", null, "Missing: Path to runner exe")]
    [InlineData("  ", "", "Missing: Runner directory, Path to runner exe")]
    public void Empty_required_fields_are_reported(string? dir, string? exe, string expected)
    {
        Assert.Equal(expected, RunnerRequirements.ErrorText(Profile(dir, exe)));
    }
}
