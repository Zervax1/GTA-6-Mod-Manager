using System.Diagnostics;

namespace Gta6ModManager.App.Services;

// The only places the app hands something to the desktop to open. Links come from the PortWatch
// catalogue, GitHub and what users paste, so only plain web addresses are opened: a "link" that is
// really a local program, a file:// path or another app's protocol handler is ignored.
public static class ShellOpen
{
    public static bool IsWebUrl(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
        (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp) &&
        !string.IsNullOrEmpty(uri.Host);

    public static bool WebUrl(string? url)
    {
        if (!IsWebUrl(url))
            return false;

        return Start(new Uri(url!).AbsoluteUri);
    }

    // A folder of the app's own (data folder, logs): only an existing directory, never a file to run.
    public static bool Folder(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
            return false;

        return Start(Path.GetFullPath(path));
    }

    // A text file of the app's own, e.g. a script log. Only .log/.txt files, so nothing gets executed.
    public static bool TextFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return false;

        var ext = Path.GetExtension(path);
        if (!ext.Equals(".log", StringComparison.OrdinalIgnoreCase) && !ext.Equals(".txt", StringComparison.OrdinalIgnoreCase))
            return false;

        return Start(Path.GetFullPath(path));
    }

    private static bool Start(string target)
    {
        try
        {
            using var _ = Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
            return true;
        }
        catch
        {
            return false;
        }
    }
}
