using System.Text.Json.Serialization;

namespace Gta6ModManager.Core.Models;

[JsonConverter(typeof(JsonStringEnumConverter<RunnerPlatform>))]
public enum RunnerPlatform
{
    Windows,
    LinuxProton
}

[JsonConverter(typeof(JsonStringEnumConverter<ModFileKind>))]
public enum ModFileKind
{
    Windows,
    Linux
}
