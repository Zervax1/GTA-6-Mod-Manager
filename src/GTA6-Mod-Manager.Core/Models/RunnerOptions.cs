using System.Text.Json.Serialization;

namespace Gta6ModManager.Core.Models;

[JsonConverter(typeof(JsonStringEnumConverter<RunnerPlatform>))]
public enum RunnerPlatform
{
    Windows,
    LinuxProton
}

public static class RunnerPlatforms
{
    // What a runner added on this computer plays through: Windows here, Proton on Linux (a Windows runner can't be
    // played on Linux).
    public static RunnerPlatform ForThisComputer => OperatingSystem.IsWindows() ? RunnerPlatform.Windows : RunnerPlatform.LinuxProton;
}

[JsonConverter(typeof(JsonStringEnumConverter<ModFileKind>))]
public enum ModFileKind
{
    Windows,
    Linux
}
