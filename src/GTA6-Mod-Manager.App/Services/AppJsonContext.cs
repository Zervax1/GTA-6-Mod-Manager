using System.Text.Json.Serialization;

namespace Gta6ModManager.App.Services;

// install.json, generated at build time instead of by reflection so the trimmed build keeps working.
[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(InstallManifest))]
internal sealed partial class AppJsonContext : JsonSerializerContext;
