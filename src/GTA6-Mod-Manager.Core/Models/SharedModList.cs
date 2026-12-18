using System.Text.Json;
using Gta6ModManager.Core.Infrastructure;

namespace Gta6ModManager.Core.Models;

public sealed record SharedMod(string Name, string? Repository, string? Version, bool Enabled);

public sealed record SharedModList(int Format, string Profile, RunnerPlatform Platform, ModFileKind FileKind, List<SharedMod> Mods)
{
    public static SharedModList FromProfile(ModProfile profile) => new(1, profile.Name, profile.Platform, profile.FileKind,
        profile.Mods.Select(m => new SharedMod(m.Name, m.GitHubRepoUrl, m.DownloadedTag, m.Enabled)).ToList());

    public string Serialize() => JsonSerializer.Serialize(this, CoreJsonContext.Default.SharedModList);

    public static SharedModList Read(string path)
    {
        if (new FileInfo(path).Length > 4 * 1024 * 1024) throw new InvalidDataException("Mod list exceeds 4 MB.");
        var list = JsonSerializer.Deserialize(File.ReadAllText(path), CoreJsonContext.Default.SharedModList);
        if (list is not { Format: 1, Mods: not null } || !Enum.IsDefined(list.Platform) || !Enum.IsDefined(list.FileKind)
            || list.Mods.Any(m => m == null || string.IsNullOrWhiteSpace(m.Name)))
            throw new InvalidDataException("Invalid or unsupported mod list.");
        return list;
    }
}
