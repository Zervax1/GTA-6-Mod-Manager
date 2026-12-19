using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace Gta6ModManager.App;

// The brushes and pens the effects layers draw with, built once per theme instead of on every frame.
// The effects redraw many times a second, and fresh brushes each frame kept the garbage collector busy.
internal sealed class EffectPaints
{
    private static EffectPaints? _cached;
    private readonly ThemeDefinition _theme;
    private readonly Dictionary<(IBrush Brush, double Size), IPen> _pens = new();

    private EffectPaints(ThemeDefinition theme)
    {
        _theme = theme;
        var accent = Color.Parse(theme.AccentColor);
        Accent = new ImmutableSolidColorBrush(accent);
        AccentAlt = new ImmutableSolidColorBrush(Color.Parse(theme.AccentAltColor));
        Ink = new ImmutableSolidColorBrush(Color.Parse(theme.TextColor));
        Background = new ImmutableSolidColorBrush(Color.Parse(theme.BackgroundColor));
        Halo = new RadialGradientBrush
        {
            GradientStops = { new(accent, 0), new(Color.FromArgb(0, accent.R, accent.G, accent.B), 1) },
        }.ToImmutable();
    }

    public IBrush Accent { get; }
    public IBrush AccentAlt { get; }
    public IBrush Ink { get; }
    public IBrush Background { get; }
    public IBrush Halo { get; }

    public static EffectPaints For(ThemeDefinition theme)
    {
        if (_cached?._theme != theme)
            _cached = new EffectPaints(theme);
        return _cached;
    }

    public IPen Pen(IBrush brush, double size)
    {
        if (!_pens.TryGetValue((brush, size), out var pen))
            _pens[(brush, size)] = pen = new Pen(brush, size).ToImmutable();
        return pen;
    }
}
