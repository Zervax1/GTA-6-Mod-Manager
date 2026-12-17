using Gta6ModManager.Core.Models;

namespace Gta6ModManager.Core.Services;

public static class ModClassifier
{
    public static ModType Classify(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        return ext switch
        {
            ".asi" => ModType.AsiPlugin,
            ".dll" => ModType.NativeDll,
            ".lua" or ".cs" or ".js" or ".ts" or ".xml" or ".ini" => ModType.Script,
            ".zip" or ".7z" or ".rar" => ModType.Archive,
            _ => ModType.Other
        };
    }

    public static bool IsSupportedInstallFile(string path)
    {
        var type = Classify(path);
        return type is ModType.AsiPlugin or ModType.NativeDll or ModType.Script;
    }

    public static string DisplayName(ModType type) => type switch
    {
        ModType.AsiPlugin => "ASI Plugin",
        ModType.NativeDll => "DLL",
        ModType.Script => "Script",
        ModType.Archive => "Archive",
        _ => "Other"
    };
}
