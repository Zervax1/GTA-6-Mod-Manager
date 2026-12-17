namespace Gta6ModManager.Core.Models;

public sealed class ModEntry
{
    public required string Id { get; init; }
    public required string Name { get; set; }
    public required string SourcePath { get; set; }
    public required ModType Type { get; set; }
    public bool Enabled { get; set; }
    public DateTimeOffset AddedAt { get; init; } = DateTimeOffset.UtcNow;
    public string? InstalledFileName { get; set; }
    public string? Notes { get; set; }
}
