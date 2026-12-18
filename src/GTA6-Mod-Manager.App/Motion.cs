namespace Gta6ModManager.App;

// The Settings > Animations switch. Every animation checks it first and just skips itself when it is off.
public static class Motion
{
    public static Gta6ModManager.Core.Models.VisualOptions Options { get; set; } = new();
    public static double Rate => Math.Clamp(Options.Speed, 50, 200) / 100d;
    public static bool Enabled { get; set; } = true;

    // Particles (speed lines, bursts) only show while animations are on too.
    public static bool ParticlesEnabled { get; set; } = true;
    public static bool Particles => Enabled && ParticlesEnabled;
}
