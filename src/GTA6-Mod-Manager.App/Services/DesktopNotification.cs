using System.Diagnostics;
using Gta6ModManager.Core.Infrastructure;

namespace Gta6ModManager.App.Services;

// A notification on the desktop, for news that matters while the window is hidden (a game that crashed). Linux sends it
// through notify-send (libnotify), which every desktop shows; without it, or on Windows, the in-app notice is all there is.
public static class DesktopNotification
{
    public static void Show(string title, string message)
    {
        if (!OperatingSystem.IsLinux())
            return;
        try
        {
            var info = new ProcessStartInfo("notify-send") { UseShellExecute = false };
            foreach (var arg in new[] { "--app-name=GTA 6 Mod Manager", "--urgency=critical", "--icon=dialog-error", title, message })
                info.ArgumentList.Add(arg);
            using var process = Process.Start(info);
        }
        catch (Exception ex)
        {
            Log.Debug($"No desktop notification (notify-send): {ex.Message}");
        }
    }
}
