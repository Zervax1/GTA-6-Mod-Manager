using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using static System.Math;

namespace Gta6ModManager.App;

public sealed class EffectsLayer : Control
{
    private record Pulse(string Kind, Rect Area, double Start, double Duration);
    private readonly List<Pulse> _pulses = new();
    internal double Time;
    internal Point Mouse = new(-500, -500);
    internal Rect Highlight;
    internal Point WaveOrigin;
    internal double WaveProgress = 1;
    internal bool BackgroundLayer, Drop, Download;
    internal string? Toast;
    internal double ToastEnd;
    internal bool Error;
    internal bool Active => _pulses.Count > 0 || Drop || Download || ToastEnd > Time;
    internal void Play(string kind, Rect area, double duration = .5, double delay = 0)
    {
        if (!Motion.Enabled) return;
        if (_pulses.Count >= 64) _pulses.RemoveAt(0);
        _pulses.Add(new(kind, area, Time + delay, duration));
    }

    internal void Tick(double step)
    {
        var redraw = BackgroundLayer || Active;
        Time += step;
        _pulses.RemoveAll(p => !Motion.Enabled || Time >= p.Start + p.Duration);
        if (redraw) InvalidateVisual();
    }

    public override void Render(DrawingContext d)
    {
        var o = Motion.Options;
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w < 1 || h < 1) return;
        var theme = ThemeService.Current;
        var a = new SolidColorBrush(Color.Parse(theme.AccentColor));
        var b = new SolidColorBrush(Color.Parse(theme.AccentAltColor));
        var ink = new SolidColorBrush(Color.Parse(theme.TextColor));
        var bg = new SolidColorBrush(Color.Parse(theme.BackgroundColor));
        var glow = Clamp(o.Glow, 0, 100) / 100d;
        var n = Clamp(o.Density, 0, 100);
        void Box(IBrush brush, double x, double y, double width, double height) =>
            d.DrawRectangle(brush, null, new Rect(x, y, width, height));
        void Line(IBrush brush, double x, double y, double u, double v, double size = 1) =>
            d.DrawLine(new Pen(brush, size), new(x, y), new(u, v));
        void Label(string text, double x, double y, IBrush brush, double size = 14) =>
            d.DrawText(new FormattedText(text, System.Globalization.CultureInfo.CurrentCulture,
                FlowDirection.LeftToRight, Typeface.Default, size, brush), new(x, y));
        void Halo(Point at, double radius, double alpha)
        {
            using var opacity = d.PushOpacity(alpha * glow);
            d.DrawEllipse(new RadialGradientBrush
            {
                GradientStops = new GradientStops { new(a.Color, 0), new(Color.FromArgb(0, a.Color.R, a.Color.G, a.Color.B), 1) }
            }, null, at, radius, radius);
        }
        if (BackgroundLayer)
        {
            if (!Motion.Enabled || !o.Background) return;
            var offset = o.Parallax && Mouse.X >= 0 ? (Mouse.X / w - .5) * 18 : 0;
            var daylight = o.Clock ? .5 - .5 * Cos(DateTime.Now.TimeOfDay.TotalDays * Tau) : .35;
            var sun = new Point(w - 205 + offset, h - 135 - daylight * 160);
            Halo(sun, 240, .24);
            using (d.PushOpacity(.04 + .12 * daylight))
            {
                using var clip = d.PushGeometryClip(new EllipseGeometry(new Rect(sun.X - 94, sun.Y - 94, 188, 188)));
                for (int i = 0; i < 19; i++) Box(i < 10 ? b : a, sun.X - 94, sun.Y - 94 + i * 10, 188, 10 - i * .42);
            }
            for (int i = 0; i < w / 42 + 2; i++)
            {
                var x = i * 42 - 24 + offset * .5;
                var y = h - 62 - i * 47 % 103;
                using (d.PushOpacity(.055)) Box(ink, x, y, 40, h - y);
                using (d.PushOpacity(.18))
                    for (int j = 0; j < 12; j++)
                        if ((i * 73 + j * 37 + (int)(Time / 4)) % 13 < 4)
                            Box(a, x + 6 + j % 3 * 10, y + 8 + j / 3 * 9, 4, 3);
            }
            using (d.PushOpacity(.25))
            {
                var x = Time * 380 % (w * 5) - 120;
                Line(a, x, h - 36, x + 115, h - 36, 2);
                Line(b, x + 45, h - 40, x + 120, h - 40);
                var flight = Time % 59;
                if (flight > 45)
                {
                    var plane = (flight - 45) / 14 * w;
                    var altitude = h * .18;
                    Line(ink, plane - 17, altitude, plane + 14, altitude, 3);
                    Line(ink, plane - 16, altitude, plane - 20, altitude - 7, 2);
                    Line(ink, plane, altitude, plane - 8, altitude + 8, 3);
                    Line(ink, plane - 2, altitude, plane - 10, altitude - 6, 2);
                }
                var star = Time % 17;
                if (star < 1.4) Line(ink, w * .65 - star * 320, star * 155, w * .65 - star * 320 + 56, star * 155 - 27, 2);
            }
            if (!Motion.Particles) return;
            Point? previous = null;
            using var dim = d.PushOpacity(.18 + .42 * glow);
            for (int i = 0; i < n; i++)
            {
                var p = new Point((i * .61803399 % 1) * w + Sin(Time * .6 + i) * 17 + offset,
                    h - (i * .41421356 % 1 * h + Time * (9 + i % 14)) % h);
                if (o.Cursor && ((Vector)(Mouse - p)).Length < 150)
                {
                    p += (Mouse - p) * .23;
                    if (previous is { } q && ((Vector)(p - q)).Length < 115) Line(a, p.X, p.Y, q.X, q.Y);
                    previous = p;
                }
                d.DrawEllipse(i % 2 == 0 ? a : b, null, p, 1 + i % 2, 1 + i % 2);
                if (i % 4 == 0) Halo(p, 8, .52);
            }
            return;
        }

        if (Motion.Enabled)
        {
            if (o.Cursor && Highlight.Width > 0)
            {
                using var clip = d.PushClip(Highlight);
                Halo(Mouse, 130, .28);
            }
            if (WaveProgress < 1)
            {
                var t = WaveProgress;
                var x = Max(WaveOrigin.X, w - WaveOrigin.X);
                var y = Max(WaveOrigin.Y, h - WaveOrigin.Y);
                var radius = t * (1.45 - .45 * t) * Sqrt(x * x + y * y);
                using var opacity = d.PushOpacity(.12 * (1 - t * t));
                d.DrawEllipse(a, new Pen(b, 7), WaveOrigin, radius, radius);
            }
            foreach (var pulse in _pulses)
            {
                var t = (Time - pulse.Start) / pulse.Duration;
                if (t < 0 || t >= 1) continue;
                var r = pulse.Area;
                var c = r.Center;
                using var fade = d.PushOpacity(1 - t * t);
                switch (pulse.Kind)
                {
                    case "scan":
                        var y = r.Y + r.Height * t;
                        Line(b, r.X, y, r.Right, y, 2);
                        using (d.PushOpacity(.13)) Box(a, r.X, y - 18, r.Width, 18);
                        break;
                    case "on":
                    case "off":
                        using (d.PushClip(r))
                        {
                            if (pulse.Kind == "off")
                                using (d.PushOpacity(.34)) Box(bg, r.X, r.Y, r.Width * t, r.Height);
                            Halo(new(r.X + r.Width * (pulse.Kind == "on" ? t : 1 - t), c.Y), 110, .85);
                        }
                        break;
                    case "tab":
                    case "back":
                        var x = r.X + r.Width * (pulse.Kind == "tab" ? t : 1 - t);
                        Box(a, x - 18 - 25 * Sin(PI * t), r.Y, 36 + 50 * Sin(PI * t), 3);
                        break;
                    case "burst":
                    case "remove":
                    case "trail":
                        if (!Motion.Particles) break;
                        for (int i = 0; i < n / 2; i++)
                        {
                            var angle = i * 2.4;
                            var dist = (28 + i % 9 * 10) * t;
                            var u = c.X + Cos(angle) * dist;
                            var v = c.Y + Sin(angle) * dist + 30 * t * t;
                            if (pulse.Kind == "remove") u = r.X + r.Width * (i * .618 % 1);
                            if (pulse.Kind == "trail") { u = c.X + i % 9 * 3; v = c.Y + Sin(angle) * 18; }
                            Box(i % 2 == 0 ? a : b, u, v, 4, 4);
                            if (pulse.Kind == "burst" && i % 4 == 0) Line(ink, u - 3, v + 2, u + 7, v + 2);
                        }
                        break;
                    case "check":
                        var length = Min(1, t * 4);
                        Line(a, c.X - 8, c.Y, c.X - 2, c.Y + 6, 3);
                        Line(a, c.X - 2, c.Y + 6, c.X - 2 + 13 * length, c.Y + 6 - 15 * length, 3);
                        break;
                    case "download": DrawDownload(); break;
                    case "ring":
                        d.DrawEllipse(null, new Pen(a, 2), c, 4 + 32 * t, 4 + 32 * t);
                        break;
                }
            }
        }
        void DrawDownload()
        {
            var x = Motion.Enabled ? Time * 420 % (w + 120) - 120 : 0;
            Box(a, x, h - 30, Motion.Enabled ? 120 : w, 3);
            if (Motion.Particles) for (int i = 0; i < n / 5; i++) Box(b, x + i * 6, h - 34 + Sin(Time * 10 + i) * 4, 3, 3);
        }
        if (Download) DrawDownload();
        if (Drop && w > 40 && h > 40)
        {
            var center = new Point(w / 2, h / 2);
            using (d.PushOpacity(.86)) Box(bg, 0, 0, w, h);
            d.DrawRectangle(null, new Pen(a, 3), new Rect(18, 18, w - 36, h - 36), 12, 12);
            Label("Drop ZIP to review files", center.X - 112, center.Y - 15, ink, 20);
            if (Motion.Particles) for (int i = 0; i < n; i++)
            {
                var radius = 130 + 260 * (1 - (Time + i * .618) % 1);
                Box(a, center.X + Cos(i + Time) * radius, center.Y + Sin(i + Time) * radius, 4, 4);
            }
        }
        if (ToastEnd > Time && Toast is { } message)
        {
            var left = w - 360 + (Motion.Enabled ? Max(0, ToastEnd - Time - 2.75) * 1450 : 0);
            IBrush color = Error ? Brushes.OrangeRed : a;
            d.DrawRectangle(bg, new Pen(color), new Rect(left, h - 98, 340, 52), 9, 9);
            using var clip = d.PushClip(new Rect(left, h - 98, 334, 50));
            Label(Error ? "!" : "✓", left + 14, h - 85, color, 19);
            Label(message.Length > 38 ? message[..37] + "…" : message, left + 40, h - 81, ink);
            Box(color, left + 6, h - 50, 328 * (Motion.Enabled ? (ToastEnd - Time) / 3 : 1), 2);
        }
    }
}
