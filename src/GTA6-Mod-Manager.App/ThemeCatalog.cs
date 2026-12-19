using Gta6ModManager.Core.Models;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;

namespace Gta6ModManager.App;

// A palette. Everything else (cards, inputs, borders, danger/success colors, the window gradient)
// is derived from these in ThemeService, so every theme gets the same treatment.
public sealed record ThemeDefinition(
    string Id,
    string Name,
    string AccentColor,
    string AccentAltColor,
    string BackgroundColor,
    string SurfaceColor,
    string TextColor,
    string TextSecondaryColor,
    string TextMutedColor,
    bool IsLight,
    string? AccentForegroundColor = null); // text on accent buttons; derived from IsLight when null

public static class ThemeCatalog
{
    // Six dark palettes and five light palettes. The purple-pink-orange GTA VI palette is the default (and must stay
    // first: unknown theme ids fall back to Themes[0]).
    public static readonly IReadOnlyList<ThemeDefinition> Themes = new[]
    {
        // Dark
        new ThemeDefinition("gta6", "GTA VI",
            "#FF2E97", "#FF8A3D", "#1B0A33", "#3B1363",
            "#FFF0F8", "#E3BDEB", "#A383B8", false),
        new ThemeDefinition("nightfall", "Nightfall",
            "#148EFF", "#8B5CF6", "#06111A", "#0F2433",
            "#FFFFFF", "#B6BECB", "#7A8392", false, "#FFFFFF"),
        new ThemeDefinition("midnight", "Midnight",
            "#7C6CFF", "#FF7AC6", "#0A0E24", "#1B2245",
            "#EEF2FF", "#AEB8DA", "#7884A8", false),
        new ThemeDefinition("neon", "Neon",
            "#2BFF88", "#00D1FF", "#0B0A1F", "#1B1840",
            "#E8FFF3", "#A2DBBF", "#6A9A84", false),
        new ThemeDefinition("sunset", "Sunset",
            "#FF8A3D", "#FF4F6D", "#1A0A1C", "#3B1433",
            "#FFF1E8", "#E6BCA6", "#A88472", false),
        new ThemeDefinition("obsidian", "Obsidian",
            "#FF4D6D", "#5B8CFF", "#0C0A16", "#231C3A",
            "#F3F5FA", "#AEB5C7", "#7C8499", false),

        // Light
        new ThemeDefinition("ice", "Ice",
            "#2563EB", "#0891B2", "#EDEFFC", "#FFFFFF",
            "#0F1B2D", "#3F4F69", "#6B7A93", true),
        new ThemeDefinition("porcelain", "Porcelain",
            "#4F5D7A", "#8B6BB8", "#F6EFF3", "#FFFFFF",
            "#1E2230", "#525869", "#868B9C", true),
        new ThemeDefinition("citrus", "Citrus",
            "#C2410C", "#4D7C0F", "#FBF6E9", "#FFFFFF",
            "#2A2414", "#5C523A", "#8C8266", true),
        new ThemeDefinition("rose", "Rose",
            "#DB2777", "#9333EA", "#FDF0EA", "#FFFFFF",
            "#2E1424", "#6B4459", "#9A7789", true),
        new ThemeDefinition("sand", "Sand",
            "#A16207", "#0F766E", "#F5EDE1", "#FFFDF9",
            "#2D251C", "#63564A", "#91847A", true)
    };

    public const string CustomId = "custom";
    public const string DefaultId = "gta6";

    // The user's own palette (Settings → Custom theme), loaded from the config at startup.
    public static ThemeDefinition Custom { get; private set; } = FromColors(new CustomThemeColors());

    public static void SetCustom(CustomThemeColors? colors) => Custom = FromColors(colors ?? new CustomThemeColors());

    public static ThemeDefinition FromColors(CustomThemeColors c) => new(
        CustomId, "Custom",
        ValidOr(c.Accent, "#FF2E97"), ValidOr(c.AccentAlt, "#D946EF"),
        ValidOr(c.Background, "#1A0714"), ValidOr(c.Surface, "#3D0F31"),
        ValidOr(c.Text, "#FFF0F8"), ValidOr(c.TextSecondary, "#F5B8DD"), ValidOr(c.TextMuted, "#B87BA3"),
        c.IsLight);

    public static CustomThemeColors ToColors(ThemeDefinition t) => new()
    {
        Accent = t.AccentColor,
        AccentAlt = t.AccentAltColor,
        Background = t.BackgroundColor,
        Surface = t.SurfaceColor,
        Text = t.TextColor,
        TextSecondary = t.TextSecondaryColor,
        TextMuted = t.TextMutedColor,
        IsLight = t.IsLight
    };

    // Accepts #RGB, #RRGGBB or #AARRGGBB (with or without '#'); returns #RRGGBB, or null if it isn't a colour.
    public static string? NormalizeHex(string? value)
    {
        var v = value?.Trim();
        if (string.IsNullOrEmpty(v))
            return null;
        if (!v.StartsWith('#'))
            v = "#" + v;
        if (v.Length is not (4 or 7 or 9) || !Color.TryParse(v, out var color))
            return null;
        return $"#{color.R:X2}{color.G:X2}{color.B:X2}";
    }

    private static string ValidOr(string? value, string fallback) => NormalizeHex(value) ?? fallback;

    public static ThemeDefinition Get(string? id)
    {
        if (string.Equals(id?.Trim(), CustomId, StringComparison.OrdinalIgnoreCase))
            return Custom;

        if (!string.IsNullOrWhiteSpace(id))
        {
            var match = Themes.FirstOrDefault(t => string.Equals(t.Id, id.Trim(), StringComparison.OrdinalIgnoreCase));
            if (match is not null)
                return match;
        }

        return Themes[0];
    }

    public static string Normalize(string? id)
    {
        var value = id?.Trim().ToLowerInvariant();
        return value switch
        {
            "dark" or "system" or "synthwave" => "gta6",
            "light" => "ice",
            CustomId => CustomId,
            _ when Themes.Any(t => string.Equals(t.Id, value, StringComparison.OrdinalIgnoreCase)) => value!,
            _ => DefaultId
        };
    }
}

public static class ThemeService
{
    private static IResourceDictionary? _applied;
    internal static ThemeDefinition Current { get; private set; } = ThemeCatalog.Themes[0];
    internal static RadialGradientBrush TabGlow { get; } = new();

    public static void Apply(string? id)
    {
        if (Application.Current is null)
            return;

        var theme = ThemeCatalog.Get(id);
        var app = Application.Current;
        if (Current == theme && ReferenceEquals(_applied, app.Resources))
            return;

        // Build off-tree so dynamic resources refresh once for the whole palette.
        var r = new ResourceDictionary();
        foreach (var pair in app.Resources)
            r[pair.Key] = pair.Value;

        var bg = Color.Parse(theme.BackgroundColor);
        var surface = Color.Parse(theme.SurfaceColor);
        var accent = Color.Parse(theme.AccentColor);
        var accentAlt = Color.Parse(theme.AccentAltColor);
        var text = Color.Parse(theme.TextColor);
        var light = theme.IsLight;

        r["WindowBg"] = WindowBrush(theme);
        ApplyBackdrop(r, theme);

        // Surfaces are translucent so the window gradient shows through. Light themes keep more
        // opacity: white on a pale background needs it to stay readable.
        var cardTint = Blend(surface, accentAlt, light ? 0.02 : 0.10);
        Gradient(r, "CardBg", WithAlpha(cardTint, light ? 0xD9 : 0x99), WithAlpha(cardTint, light ? 0xC2 : 0x70));

        var item = light ? Colors.White : Blend(surface, bg, 0.25);
        Gradient(r, "ItemBg", WithAlpha(item, light ? 0xF2 : 0x8C), WithAlpha(item, light ? 0xE6 : 0x66));
        Solid(r, "ItemHoverBg", WithAlpha(Blend(item, accent, light ? 0.06 : 0.10), light ? 0xFF : 0xB3));

        Solid(r, "FlyoutBg", WithAlpha(light ? Colors.White : Blend(bg, surface, 0.6), 0xF7));
        // Dropdown lists share the context menu panel. Fluent's ComboBox template reads this key directly,
        // so a style cannot override it.
        r["ComboBoxDropDownBackground"] = r["FlyoutBg"];
        Gradient(r, "InputBg", WithAlpha(light ? Colors.White : bg, light ? 0xF2 : 0xB3), WithAlpha(light ? Colors.White : bg, light ? 0xE6 : 0x99));

        var button = light ? Colors.White : Blend(surface, Colors.White, 0.05);
        Gradient(r, "SecondaryButtonBg", WithAlpha(button, light ? 0xF2 : 0xB3), WithAlpha(button, light ? 0xE0 : 0x99));
        Gradient(r, "PillBg", WithAlpha(Blend(light ? Colors.White : surface, accent, light ? 0.07 : 0.08), light ? 0xF2 : 0xA6),
            WithAlpha(Blend(light ? Colors.White : surface, accent, light ? 0.10 : 0.06), light ? 0xE6 : 0x8C));

        // Hairlines from the text color, so they suit both light and dark palettes.
        Solid(r, "SecondaryButtonBorder", WithAlpha(text, light ? 0x2E : 0x2E));
        Solid(r, "BorderBrushColor", WithAlpha(text, light ? 0x1F : 0x24));
        Solid(r, "Divider", WithAlpha(text, light ? 0x1A : 0x1F));
        Solid(r, "InputBorder", WithAlpha(text, light ? 0x33 : 0x33));

        Solid(r, "TextPrimary", text);
        Solid(r, "TextSecondary", Color.Parse(theme.TextSecondaryColor));
        Solid(r, "TextMuted", Color.Parse(theme.TextMutedColor));
        Solid(r, "SecondaryText", text);

        Solid(r, "Accent", accent);
        Solid(r, "AccentAlt", accentAlt);
        Solid(r, "AccentHover", Blend(accent, Colors.White, light ? 0.0 : 0.14));
        Solid(r, "AccentSoft", WithAlpha(accent, light ? 0x1F : 0x2E));
        // Use the Fluent indicator brushes so the hover stays inside the square, even with a label.
        Solid(r, "CheckBoxCheckBackgroundStrokeUncheckedPointerOver", accent);
        Solid(r, "CheckBoxCheckBackgroundFillUncheckedPointerOver", WithAlpha(accent, 0x66));
        foreach (var state in new[] { "Checked", "Indeterminate" })
        {
            Solid(r, $"CheckBoxCheckBackgroundStroke{state}PointerOver", text);
            Solid(r, $"CheckBoxCheckBackgroundFill{state}PointerOver", Blend(accent, text, 0.38));
            Solid(r, $"CheckBoxCheckGlyphForeground{state}PointerOver", bg);
        }
        Solid(r, "AccentForeground", theme.AccentForegroundColor is { } fg ? Color.Parse(fg) : light ? Colors.White : Color.Parse("#14060F"));

        // Launcher chrome: translucent top and status bars, and a hero banner that glows with the accent
        // on the left and fades out to the right, holding the runner chips.
        Solid(r, "TopBarBg", light ? WithAlpha(Colors.White, 0xF2) : WithAlpha(Blend(bg, Colors.Black, 0.35), 0xBF));
        Solid(r, "ChipBg", light ? WithAlpha(Colors.White, 0xCC) : WithAlpha(Blend(bg, Colors.Black, 0.2), 0x80));
        Solid(r, "ChipHoverBg", light ? Colors.White : WithAlpha(Blend(bg, surface, 0.6), 0xCC));
        Solid(r, "NavHoverLine", WithAlpha(text, 0x40));
        r["HeroBg"] = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
            GradientStops = new GradientStops
            {
                new GradientStop(WithAlpha(Blend(surface, accent, light ? 0.18 : 0.34), light ? 0xF2 : 0xF0), 0),
                new GradientStop(WithAlpha(Blend(surface, accentAlt, light ? 0.10 : 0.22), light ? 0xE6 : 0xD9), 0.55),
                new GradientStop(WithAlpha(surface, light ? 0xD9 : 0x99), 1)
            }
        };

        // The library table's header: the hero's accent glow, fainter, running left to right.
        r["TableHeaderBg"] = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
            GradientStops = new GradientStops
            {
                new GradientStop(WithAlpha(Blend(surface, accent, light ? 0.14 : 0.30), light ? 0xF2 : 0xD9), 0),
                new GradientStop(WithAlpha(Blend(surface, accentAlt, light ? 0.08 : 0.18), light ? 0xE6 : 0xB3), 0.6),
                new GradientStop(WithAlpha(surface, light ? 0xD9 : 0x80), 1)
            }
        };

        // Status colors with enough contrast on each kind of background.
        Solid(r, "SuccessText", Color.Parse(light ? "#15803D" : "#4ADE80"));
        Solid(r, "WarningText", Color.Parse(light ? "#B45309" : "#FBBF24"));
        Solid(r, "ErrorText", Color.Parse(light ? "#BE123C" : "#FF7A90"));
        Solid(r, "DangerBg", Color.Parse(light ? "#FFE4E8" : "#4D3A1F2A"));
        Solid(r, "DangerHoverBg", Color.Parse(light ? "#FECDD5" : "#805A2434"));
        Solid(r, "DangerText", Color.Parse(light ? "#BE123C" : "#FFB4C2"));
        Solid(r, "DangerBorder", Color.Parse(light ? "#FDA4B4" : "#806A2E42"));

        // Fluent controls (check boxes, focus rings, selection) follow the accent.
        r["SystemAccentColor"] = accent;
        r["SystemAccentColorLight1"] = Blend(accent, Colors.White, 0.15);
        r["SystemAccentColorLight2"] = Blend(accent, Colors.White, 0.30);
        r["SystemAccentColorLight3"] = Blend(accent, Colors.White, 0.45);
        r["SystemAccentColorDark1"] = Blend(accent, Colors.Black, 0.15);
        r["SystemAccentColorDark2"] = Blend(accent, Colors.Black, 0.30);
        r["SystemAccentColorDark3"] = Blend(accent, Colors.Black, 0.45);

        Current = theme;
        app.Resources = r;
        _applied = r;
        app.RequestedThemeVariant = light ? ThemeVariant.Light : ThemeVariant.Dark;
    }

    // The window's base: a soft accent glow from the top-left corner over the deep background colour.
    // Dialogs use this alone; the main window adds the backdrop layers below on top of it.
    public static IBrush WindowBrush(ThemeDefinition theme)
    {
        var bg = Color.Parse(theme.BackgroundColor);
        var accent = Color.Parse(theme.AccentColor);
        var light = theme.IsLight;
        return new RadialGradientBrush
        {
            Center = new RelativePoint(0.12, 0.0, RelativeUnit.Relative),
            GradientOrigin = new RelativePoint(0.12, 0.0, RelativeUnit.Relative),
            RadiusX = new RelativeScalar(1.1, RelativeUnit.Relative),
            RadiusY = new RelativeScalar(1.1, RelativeUnit.Relative),
            GradientStops = new GradientStops
            {
                new GradientStop(Blend(bg, accent, light ? 0.12 : 0.30), 0),
                new GradientStop(Blend(bg, accent, light ? 0.04 : 0.07), 0.36),
                new GradientStop(light ? bg : Blend(bg, Colors.Black, 0.30), 0.7),
                new GradientStop(light ? bg : Blend(bg, Colors.Black, 0.45), 1)
            }
        };
    }

    // Main-window backdrop layers, painted in order over WindowBg:
    //  - a sunset haze rising from the bottom edge in the second accent colour,
    //  - a second, smaller glow on the right so the middle isn't flat,
    //  - a vignette that darkens the corners and keeps attention on the content.
    private static void ApplyBackdrop(IResourceDictionary r, ThemeDefinition theme)
    {
        var accent = Color.Parse(theme.AccentColor);
        var accentAlt = Color.Parse(theme.AccentAltColor);
        var light = theme.IsLight;

        r["BackdropHorizon"] = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
            GradientStops = new GradientStops
            {
                new GradientStop(WithAlpha(accentAlt, 0), 0.5),
                new GradientStop(WithAlpha(accentAlt, light ? 0x0C : 0x20), 0.78),
                new GradientStop(WithAlpha(Blend(accentAlt, accent, 0.5), light ? 0x22 : 0x5C), 1)
            }
        };

        // Both tab rows reuse this brush. The glow rises from the selection underline.
        var underline = new RelativePoint(0.5, 1, RelativeUnit.Relative);
        TabGlow.Center = TabGlow.GradientOrigin = underline;
        TabGlow.RadiusX = new RelativeScalar(0.65, RelativeUnit.Relative);
        TabGlow.RadiusY = new RelativeScalar(1, RelativeUnit.Relative);
        TabGlow.GradientStops = new GradientStops
        {
            new GradientStop(WithAlpha(accent, light ? 0x40 : 0x60), 0),
            new GradientStop(WithAlpha(accent, 0), 1)
        };
        // Freeze the resting appearance so only the hovered tab follows the pulse.
        var opacity = TabGlow.Opacity;
        TabGlow.Opacity = 1;
        r["SelectedTabGlow"] = TabGlow.ToImmutable();
        TabGlow.Opacity = opacity;
        r["HoveredTabGlow"] = TabGlow;

        r["BackdropGlow"] = new RadialGradientBrush
        {
            Center = new RelativePoint(0.92, 0.38, RelativeUnit.Relative),
            GradientOrigin = new RelativePoint(0.92, 0.38, RelativeUnit.Relative),
            RadiusX = new RelativeScalar(0.42, RelativeUnit.Relative),
            RadiusY = new RelativeScalar(0.55, RelativeUnit.Relative),
            GradientStops = new GradientStops
            {
                new GradientStop(WithAlpha(accentAlt, light ? 0x12 : 0x33), 0),
                new GradientStop(WithAlpha(accentAlt, 0), 1)
            }
        };

        r["BackdropVignette"] = new RadialGradientBrush
        {
            Center = new RelativePoint(0.5, 0.42, RelativeUnit.Relative),
            GradientOrigin = new RelativePoint(0.5, 0.42, RelativeUnit.Relative),
            RadiusX = new RelativeScalar(0.85, RelativeUnit.Relative),
            RadiusY = new RelativeScalar(0.85, RelativeUnit.Relative),
            GradientStops = new GradientStops
            {
                new GradientStop(WithAlpha(Colors.Black, 0), 0.5),
                new GradientStop(WithAlpha(Colors.Black, light ? 0x0A : 0x59), 1)
            }
        };
    }

    public static IBrush CardBrush(ThemeDefinition theme)
    {
        var surface = Color.Parse(theme.SurfaceColor);
        return new SolidColorBrush(WithAlpha(surface, theme.IsLight ? (byte)0xE6 : (byte)0xB3));
    }

    public static Color Blend(Color from, Color to, double amount)
    {
        byte Mix(byte a, byte b) => (byte)Math.Round(a + (b - a) * amount);
        return Color.FromArgb(Mix(from.A, to.A), Mix(from.R, to.R), Mix(from.G, to.G), Mix(from.B, to.B));
    }

    private static Color WithAlpha(Color color, int alpha) => Color.FromArgb((byte)Math.Clamp(alpha, 0, 255), color.R, color.G, color.B);

    private static void Solid(IResourceDictionary resources, string key, Color color) =>
        resources[key] = new SolidColorBrush(color);

    private static void Gradient(IResourceDictionary resources, string key, Color top, Color bottom)
    {
        resources[key] = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
            GradientStops = new GradientStops
            {
                new GradientStop(top, 0),
                new GradientStop(bottom, 1)
            }
        };
    }
}
