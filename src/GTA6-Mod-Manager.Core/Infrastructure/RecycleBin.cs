using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace Gta6ModManager.Core.Infrastructure;

// Moves files and folders to the desktop's trash (the Recycle Bin on Windows) so a deletion can be
// undone from the file manager. When an item cannot be trashed, MoveToTrash throws and the item stays
// where it was: it is never deleted permanently as a fallback.
public abstract class RecycleBin
{
    public static RecycleBin Current { get; } = Create();

    // What the desktop calls it, for messages: "Recycle Bin" or "Trash".
    public abstract string DisplayName { get; }

    public abstract void MoveToTrash(string path);

    private static RecycleBin Create()
    {
        if (OperatingSystem.IsWindows())
            return new WindowsRecycleBin();
        if (OperatingSystem.IsLinux())
            return FreedesktopTrash.ForCurrentUser();
        return new UnsupportedRecycleBin();
    }

    protected static string ExistingFullPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            throw new ArgumentException("Path cannot be empty.", nameof(path));

        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        if (!Path.Exists(full))
            throw new FileNotFoundException($"Nothing to move to the trash at {full}.", full);
        return full;
    }
}

internal sealed class UnsupportedRecycleBin : RecycleBin
{
    public override string DisplayName => "Trash";

    public override void MoveToTrash(string path) =>
        throw new PlatformNotSupportedException("Moving files to the trash is not supported on this system.");
}

// The shell's own delete with "allow undo", the same as pressing Delete in Explorer.
[SupportedOSPlatform("windows")]
internal sealed class WindowsRecycleBin : RecycleBin
{
    private const uint FO_DELETE = 0x0003;
    private const ushort FOF_SILENT = 0x0004;
    private const ushort FOF_NOCONFIRMATION = 0x0010;
    private const ushort FOF_ALLOWUNDO = 0x0040;
    private const ushort FOF_NOERRORUI = 0x0400;
    // Asks before deleting permanently when an item is too big for the Recycle Bin, despite NOCONFIRMATION.
    private const ushort FOF_WANTNUKEWARNING = 0x4000;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEOPSTRUCT
    {
        public IntPtr hwnd;
        public uint wFunc;
        public string pFrom;
        public string? pTo;
        public ushort fFlags;
        [MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        public string? lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperation(ref SHFILEOPSTRUCT operation);

    public override string DisplayName => "Recycle Bin";

    public override void MoveToTrash(string path)
    {
        var full = ExistingFullPath(path);
        var operation = new SHFILEOPSTRUCT
        {
            wFunc = FO_DELETE,
            pFrom = full + "\0\0",   // a list of paths ending in an empty one
            fFlags = FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT | FOF_NOERRORUI | FOF_WANTNUKEWARNING,
        };

        var result = SHFileOperation(ref operation);
        if (operation.fAnyOperationsAborted)
            throw new OperationCanceledException("Moving to the Recycle Bin was cancelled.");
        if (result != 0)
            throw new IOException($"Could not move {full} to the Recycle Bin (error 0x{result:X}).");
        if (Path.Exists(full))
            throw new IOException($"Could not move everything in {full} to the Recycle Bin. Some files may be in use.");
    }
}

// The freedesktop.org trash used by GNOME, KDE and the other Linux desktops:
// https://specifications.freedesktop.org/trash-spec/latest/
// Items on the home drive go to $XDG_DATA_HOME/Trash; items on another drive go to that drive's own
// .Trash/$uid or .Trash-$uid, since moving them home would mean copying everything.
[SupportedOSPlatform("linux")]
internal sealed class FreedesktopTrash : RecycleBin
{
    private readonly string _homeTrash;
    private readonly Func<string, string?> _mountPointOf;

    internal FreedesktopTrash(string homeTrash, Func<string, string?>? mountPointOf = null)
    {
        _homeTrash = Path.GetFullPath(homeTrash);
        _mountPointOf = mountPointOf ?? MountTable.MountPointOf;
    }

    public static FreedesktopTrash ForCurrentUser()
    {
        var dataHome = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        if (string.IsNullOrWhiteSpace(dataHome) || !Path.IsPathRooted(dataHome))
            dataHome = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share");
        return new FreedesktopTrash(Path.Combine(dataHome, "Trash"));
    }

    public override string DisplayName => "Trash";

    public override void MoveToTrash(string path)
    {
        var full = ExistingFullPath(path);
        if (full == Path.GetPathRoot(full))
            throw new InvalidOperationException("A drive's root folder cannot be moved to the trash.");
        if (PathGuard.IsInside(full, _homeTrash) || full == _homeTrash)
            throw new InvalidOperationException($"{full} holds the trash itself and cannot be moved into it.");

        var itemMount = _mountPointOf(full);
        var homeMount = _mountPointOf(Path.GetDirectoryName(_homeTrash)!);
        if (itemMount is null || itemMount == homeMount)
        {
            try
            {
                new TrashDirectory(_homeTrash, relativeTo: null).Move(full);
                return;
            }
            catch (IOException) when (itemMount is not null)
            {
                // Same mount but still not renameable (a btrfs subvolume, a bind mount): try the drive's trash.
            }
        }

        if (itemMount is null)
            throw new IOException($"Could not move {full} to the Trash.");
        new TrashDirectory(TopDirectoryTrash(itemMount), relativeTo: itemMount).Move(full);
    }

    // $topdir/.Trash/$uid when an administrator set up a shared .Trash (a sticky folder, not a link),
    // otherwise $topdir/.Trash-$uid.
    private static string TopDirectoryTrash(string topDirectory)
    {
        var uid = getuid().ToString(CultureInfo.InvariantCulture);
        var shared = new DirectoryInfo(Path.Combine(topDirectory, ".Trash"));
        if (shared.Exists && shared.LinkTarget is null && shared.UnixFileMode.HasFlag(UnixFileMode.StickyBit))
        {
            var mine = Path.Combine(shared.FullName, uid);
            try
            {
                Directory.CreateDirectory(mine, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                return mine;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Fall through to .Trash-$uid as the spec asks.
            }
        }

        var personal = Path.Combine(topDirectory, ".Trash-" + uid);
        try
        {
            Directory.CreateDirectory(personal, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
        catch (UnauthorizedAccessException ex)
        {
            throw new IOException($"There is no trash on the drive at {topDirectory} and it cannot be created there.", ex);
        }
        return personal;
    }

    [DllImport("libc")]
    private static extern uint getuid();

    // One trash folder: files/ holds the items, info/ a .trashinfo per item saying where it came from.
    private sealed class TrashDirectory(string root, string? relativeTo)
    {
        private string FilesDir => Path.Combine(root, "files");
        private string InfoDir => Path.Combine(root, "info");

        public void Move(string full)
        {
            const UnixFileMode privateDir = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
            Directory.CreateDirectory(FilesDir, privateDir);
            Directory.CreateDirectory(InfoDir, privateDir);

            var (name, infoPath) = Reserve(Path.GetFileName(full), InfoText(full));
            var target = Path.Combine(FilesDir, name);
            try
            {
                if (Directory.Exists(full))
                    Directory.Move(full, target);
                else
                    File.Move(full, target);
            }
            catch
            {
                File.Delete(infoPath);
                throw;
            }
        }

        // Claims a free name by creating its .trashinfo first, so two deletions never pick the same one.
        private (string Name, string InfoPath) Reserve(string baseName, string infoText)
        {
            var stem = Path.GetFileNameWithoutExtension(baseName);
            var extension = Path.GetExtension(baseName);
            for (var i = 1; ; i++)
            {
                var name = i == 1 ? baseName : $"{stem}.{i}{extension}";
                var infoPath = Path.Combine(InfoDir, name + ".trashinfo");
                if (Path.Exists(Path.Combine(FilesDir, name)) || Path.Exists(infoPath))
                    continue;
                try
                {
                    using var stream = new FileStream(infoPath, FileMode.CreateNew, FileAccess.Write);
                    stream.Write(Encoding.UTF8.GetBytes(infoText));
                    return (name, infoPath);
                }
                catch (IOException) when (Path.Exists(infoPath))
                {
                    // Taken in the meantime by another program: try the next name.
                }
            }
        }

        private string InfoText(string full)
        {
            // The home trash stores absolute paths; a drive's trash stores them relative to the drive.
            var original = relativeTo is null ? full : Path.GetRelativePath(relativeTo, full);
            var escaped = string.Join('/', original.Split('/').Select(Uri.EscapeDataString));
            var date = DateTime.Now.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);
            return $"[Trash Info]\nPath={escaped}\nDeletionDate={date}\n";
        }
    }
}

// The mount points listed in /proc/self/mountinfo, used to tell which drive a path is on.
internal static class MountTable
{
    public static string? MountPointOf(string path)
    {
        string[] lines;
        try
        {
            lines = File.ReadAllLines("/proc/self/mountinfo");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        return LongestMatch(full, lines.Select(ParseMountPoint).OfType<string>());
    }

    // full is an absolute Unix path without a trailing slash.
    internal static string? LongestMatch(string full, IEnumerable<string> mountPoints) =>
        mountPoints
            .Where(m => m == "/" || full == m || full.StartsWith(m + "/", StringComparison.Ordinal))
            .MaxBy(m => m.Length);

    // Field 5 is the mount point, with spaces and other special characters written as \040-style octal.
    internal static string? ParseMountPoint(string line)
    {
        var fields = line.Split(' ');
        return fields.Length > 4 ? Unescape(fields[4]) : null;
    }

    // The kernel only escapes space, tab, newline and backslash, so each escape is one ASCII character.
    private static string Unescape(string value)
    {
        if (!value.Contains('\\'))
            return value;

        var text = new StringBuilder(value.Length);
        for (var i = 0; i < value.Length; i++)
        {
            if (value[i] == '\\' && IsOctal(value, i + 1))
            {
                text.Append((char)Convert.ToInt32(value.Substring(i + 1, 3), 8));
                i += 3;
            }
            else
            {
                text.Append(value[i]);
            }
        }
        return text.ToString();
    }

    private static bool IsOctal(string value, int start) =>
        start + 3 <= value.Length && value.Substring(start, 3).All(c => c is >= '0' and <= '7');
}
