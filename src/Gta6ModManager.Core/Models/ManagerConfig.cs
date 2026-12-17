namespace Gta6ModManager.Core.Models;

public sealed class ManagerConfig
{
    public string? GameDirectory { get; set; }
    public string ModsDirectoryName { get; set; } = "Mods";
    public string ManagedFolderName { get; set; } = "_gta6_mod_manager";
    public List<ModEntry> Mods { get; set; } = new();
}
