using System.Text.Json.Serialization;
using Gta6ModManager.Core.Models;
using Gta6ModManager.Core.Services;

namespace Gta6ModManager.Core.Infrastructure;

// JSON for the config file and backups, generated at build time instead of by reflection, so the
// trimmed release build keeps working. Same format as before: indented, camelCase, enums as text.
[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UseStringEnumConverter = true)]
[JsonSerializable(typeof(ManagerConfig))]
[JsonSerializable(typeof(UserSettings))]
[JsonSerializable(typeof(InstallJournal))]
[JsonSerializable(typeof(BackupService.BackupManifest))]
[JsonSerializable(typeof(RunnerSessionInfo))]
[JsonSerializable(typeof(RunnerDefinition))]
[JsonSerializable(typeof(List<RunnerDefinition>))]
internal sealed partial class CoreJsonContext : JsonSerializerContext;
