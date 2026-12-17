using System.Text.Json.Serialization;

namespace Gta6ModManager.Core.Models;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum RunnerPlatform
{
    Windows,
    LinuxProton,
    LinuxNative
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ModFileKind
{
    Windows,
    Linux
}
