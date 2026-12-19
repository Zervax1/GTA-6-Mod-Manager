using Gta6ModManager.Core.Infrastructure;
using System.Runtime.Versioning;
using Xunit;

namespace Gta6ModManager.Core.Tests;

public sealed class RecycleBinTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "gta6-mod-manager-tests", Guid.NewGuid().ToString("N"));

    public RecycleBinTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    private string Trash => Path.Combine(_root, "Trash");

    // Everything in the test folder counts as one drive, so items go to the home trash.
    [SupportedOSPlatform("linux")]
    private FreedesktopTrash NewTrash() => new(Trash, _ => _root);

    private string MakeRunner(string name)
    {
        var folder = Path.Combine(_root, name);
        Directory.CreateDirectory(Path.Combine(folder, "mods"));
        File.WriteAllText(Path.Combine(folder, "mods", "radio.asi"), "asi");
        return folder;
    }

    [Fact]
    public void Moves_a_folder_with_its_contents_and_records_where_it_came_from()
    {
        if (!OperatingSystem.IsLinux()) return;
        var runner = MakeRunner("My Runner");

        NewTrash().MoveToTrash(runner);

        Assert.False(Directory.Exists(runner));
        Assert.Equal("asi", File.ReadAllText(Path.Combine(Trash, "files", "My Runner", "mods", "radio.asi")));
        var info = File.ReadAllText(Path.Combine(Trash, "info", "My Runner.trashinfo"));
        Assert.StartsWith("[Trash Info]\n", info);
        Assert.Contains("Path=" + runner.Replace(" ", "%20") + "\n", info);
        Assert.Matches(@"DeletionDate=\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d\n", info);
    }

    [Fact]
    public void Gives_a_second_item_with_the_same_name_its_own_entry()
    {
        if (!OperatingSystem.IsLinux()) return;
        var trash = NewTrash();
        trash.MoveToTrash(MakeRunner("vodka"));
        trash.MoveToTrash(MakeRunner("vodka"));

        Assert.True(Directory.Exists(Path.Combine(Trash, "files", "vodka")));
        Assert.True(Directory.Exists(Path.Combine(Trash, "files", "vodka.2")));
        Assert.True(File.Exists(Path.Combine(Trash, "info", "vodka.2.trashinfo")));
    }

    [Fact]
    public void Refuses_a_folder_that_holds_the_trash_and_leaves_it_in_place()
    {
        if (!OperatingSystem.IsLinux()) return;
        Directory.CreateDirectory(Trash);

        RecycleBin trash = NewTrash();

        Assert.Throws<InvalidOperationException>(() => trash.MoveToTrash(_root));
        Assert.True(Directory.Exists(Trash));
    }

    [Fact]
    public void Items_on_another_drive_go_to_that_drives_own_trash_with_a_relative_path()
    {
        if (!OperatingSystem.IsLinux()) return;
        var drive = Path.Combine(_root, "drive");
        Directory.CreateDirectory(drive);
        var runner = Path.Combine(drive, "games", "runner");
        Directory.CreateDirectory(runner);
        var trash = new FreedesktopTrash(Trash, path => PathGuard.IsInside(drive, path) || path == drive ? drive : _root);

        trash.MoveToTrash(runner);

        var driveTrash = Directory.GetDirectories(drive, ".Trash-*").Single();
        Assert.True(Directory.Exists(Path.Combine(driveTrash, "files", "runner")));
        Assert.Contains("Path=games/runner\n", File.ReadAllText(Path.Combine(driveTrash, "info", "runner.trashinfo")));
        Assert.False(Directory.Exists(Trash));
    }

    [Theory]
    [InlineData("36 25 0:32 / / rw,relatime - btrfs /dev/nvme0n1p2 rw", "/")]
    [InlineData("80 36 0:45 / /mnt/My\\040Games rw - ext4 /dev/sdb1 rw", "/mnt/My Games")]
    [InlineData("short line", null)]
    public void Reads_mount_points_from_mountinfo(string line, string? expected) =>
        Assert.Equal(expected, MountTable.ParseMountPoint(line));

    [Fact]
    public void Picks_the_deepest_mount_holding_a_path()
    {
        var mounts = new[] { "/", "/home", "/mnt/games", "/mnt/gam" };

        Assert.Equal("/mnt/games", MountTable.LongestMatch("/mnt/games/vodka", mounts));
        Assert.Equal("/home", MountTable.LongestMatch("/home/me", mounts));
        Assert.Equal("/", MountTable.LongestMatch("/mnt/gamesx", mounts));
    }
}
