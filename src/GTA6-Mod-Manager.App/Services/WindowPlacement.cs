using Avalonia;
using Avalonia.Controls;

namespace Gta6ModManager.App.Services;

// Avalonia's CenterScreen picks the screen under the window's default position (0,0), which on a
// multi-monitor setup is often not the primary one. This centres a top-level window on the primary
// screen's working area (left alone if the screens can't be read, so CenterScreen still applies).
public static class WindowPlacement
{
    public static void CenterOnPrimary(Window window)
    {
        var screens = window.Screens;
        var screen = screens.Primary ?? screens.All.FirstOrDefault();
        if (screen is null)
            return;

        var area = screen.WorkingArea;
        var scale = screen.Scaling > 0 ? screen.Scaling : 1;

        // Fit on that screen: a window larger than it is shrunk (not below its minimum size).
        var width = double.IsNaN(window.Width) ? window.ClientSize.Width : window.Width;
        var height = double.IsNaN(window.Height) ? window.ClientSize.Height : window.Height;

        // A window sized to its content (the installer) doesn't know its height before layout: measure it.
        if (window.SizeToContent.HasFlag(SizeToContent.Height))
        {
            window.Measure(new Size(width, double.PositiveInfinity));
            height = window.DesiredSize.Height;
        }
        width = Math.Max(window.MinWidth, Math.Min(width, area.Width / scale));
        height = Math.Max(window.MinHeight, Math.Min(height, area.Height / scale));
        if (!double.IsNaN(window.Width)) window.Width = width;
        if (!double.IsNaN(window.Height)) window.Height = height;

        var pixelWidth = (int)Math.Round(width * scale);
        var pixelHeight = (int)Math.Round(height * scale);
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Position = new PixelPoint(
            area.X + Math.Max(0, (area.Width - pixelWidth) / 2),
            area.Y + Math.Max(0, (area.Height - pixelHeight) / 2));
    }
}
