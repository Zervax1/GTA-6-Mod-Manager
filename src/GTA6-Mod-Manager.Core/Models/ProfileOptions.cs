using System.Text.Json.Serialization;

namespace Gta6ModManager.Core.Models;

[JsonConverter(typeof(JsonStringEnumConverter<RunnerPlatform>))]
public enum RunnerPlatform
{
    Windows,
    LinuxProton,
    LinuxNative
}

[JsonConverter(typeof(JsonStringEnumConverter<ModFileKind>))]
public enum ModFileKind
{
    Windows,
    Linux
}
