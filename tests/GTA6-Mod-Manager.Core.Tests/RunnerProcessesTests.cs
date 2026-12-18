using Gta6ModManager.Core.Services;
using Xunit;

namespace Gta6ModManager.Core.Tests;

public sealed class RunnerProcessesTests
{
    [Theory]
    [InlineData("larp.exe", true)]           // Linux, under Wine
    [InlineData("larp", true)]               // Windows
    [InlineData("larp-launcher.e", true)]    // Linux keeps 15 characters
    [InlineData("larp-znver5.exe", false)]
    [InlineData("vodka", false)]
    public void Processes_are_matched_by_exe_name(string processName, bool matches)
    {
        Assert.Equal(matches, RunnerProcesses.Matches(processName, ["larp.exe", "larp-launcher.exe"]));
    }

    [Fact]
    public void Exit_codes_are_described()
    {
        Assert.Equal("0xC0000005, access violation", RunnerSessions.DescribeExitCode(unchecked((int)0xC0000005)));
        Assert.Equal("3", RunnerSessions.DescribeExitCode(3));
        if (!OperatingSystem.IsWindows())
            Assert.Equal("139, ended by SIGSEGV, a crash", RunnerSessions.DescribeExitCode(139));
    }
}
