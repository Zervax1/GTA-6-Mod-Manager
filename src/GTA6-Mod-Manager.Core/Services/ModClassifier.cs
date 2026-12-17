using Gta6ModManager.Core.Models;

namespace Gta6ModManager.Core.Services;

public static class ModClassifier
{
    private static readonly string[] WindowsBinaryFiles = { ".asi", ".dll" };
    private static readonly string[] LinuxBinaryFiles = { ".so" };
    private static readonly string[] ScriptFiles = { ".lua", ".luau", ".cs", ".js", ".ts", ".xml", ".ini" };
    private static readonly string[] ViseScriptFiles = { ".luau", ".lua" };

    public static ModType Classify(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        return ext switch
        {
            ".asi" => ModType.AsiPlugin,
            ".dll" => ModType.NativeDll,
            ".so" => ModType.NativeLibrary,
            ".lua" or ".luau" or ".cs" or ".js" or ".ts" or ".xml" or ".ini" => ModType.Script,
            ".zip" or ".7z" or ".rar" or ".tar" or ".gz" or ".tgz" => ModType.Archive,
            _ => ModType.Other
        };
    }

    public static bool IsSupportedInstallFile(string path, ModFileKind fileKind = ModFileKind.Windows)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        return ext switch
        {
            _ when WindowsBinaryFiles.Contains(ext) => fileKind == ModFileKind.Windows,
            _ when LinuxBinaryFiles.Contains(ext) => fileKind == ModFileKind.Linux,
            _ when ScriptFiles.Contains(ext) => true,
            _ => false
        };
    }

    // Ticked by default in the install dialog for the given destination.
    public static bool IsDefaultInstallFile(string path, ModLocation location, ModFileKind fileKind) => location switch
    {
        ModLocation.Plugins => IsPluginFile(path, fileKind),
        ModLocation.Scripts => ViseScriptFiles.Contains(Path.GetExtension(path).ToLowerInvariant()),
        _ => IsSupportedInstallFile(path, fileKind)
    };

    // Files adopted automatically when a runner folder is scanned. Config files (.ini) are never
    // adopted as mods on their own; they belong to the mod that ships them.
    public static bool IsScannableFile(string path, ModLocation location, ModFileKind fileKind)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext == ".ini")
            return false;

        return location switch
        {
            ModLocation.Plugins => IsPluginFile(path, fileKind) && !IsViseComponent(path),
            ModLocation.Scripts => ViseScriptFiles.Contains(ext),
            _ => IsSupportedInstallFile(path, fileKind)
        };
    }

    private static bool IsPluginFile(string path, ModFileKind fileKind)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        return fileKind == ModFileKind.Windows ? ext is ".asi" or ".dll" : ext == ".so";
    }

    // VISE's own plugins (vise-menu.asi, vise-luau.asi, libvise-luau.so, ...) are managed by its installer.
    public static bool IsViseComponent(string path)
    {
        var name = Path.GetFileName(path);
        return name.StartsWith("vise-", StringComparison.OrdinalIgnoreCase) ||
               name.StartsWith("vise_", StringComparison.OrdinalIgnoreCase) ||
               name.StartsWith("libvise", StringComparison.OrdinalIgnoreCase);
    }

    // What the runner loads most reliably at each destination.
    public static bool IsRecommendedInstallFile(string path, ModLocation location, ModFileKind fileKind)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        return ext == RecommendedExtension(location, fileKind);
    }

    public static string RecommendedExtension(ModLocation location, ModFileKind fileKind) => location switch
    {
        ModLocation.Plugins => fileKind == ModFileKind.Windows ? ".asi" : ".so",
        ModLocation.Scripts => ".luau",
        _ => fileKind == ModFileKind.Windows ? ".dll" : ".so"
    };

    public static string SupportedExtensions(ModFileKind fileKind) => string.Join(", ",
        fileKind == ModFileKind.Windows
            ? WindowsBinaryFiles.Concat(ScriptFiles)
            : LinuxBinaryFiles.Concat(ScriptFiles));

    public static string DisplayName(ModType type) => type switch
    {
        ModType.AsiPlugin => "ASI Plugin",
        ModType.NativeDll => "DLL",
        ModType.NativeLibrary => "Shared Lib",
        ModType.Script => "Script",
        ModType.Archive => "Archive",
        _ => "Other"
    };
}
