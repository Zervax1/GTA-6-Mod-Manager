using Gta6ModManager.Core.Infrastructure;
using Xunit;

namespace Gta6ModManager.Core.Tests;

public sealed class PathGuardTests
{
    [Theory]
    [InlineData("mods\\config.ini", "mods/config.ini")]
    [InlineData("nested//file.dll", "nested/file.dll")]
    public void NormalizeRelative_normalizes_safe_paths(string input, string expected)
    {
        Assert.Equal(expected, PathGuard.NormalizeRelative(input));
    }

    [Theory]
    [InlineData("../outside.dll")]
    [InlineData("nested/../../outside.dll")]
    [InlineData("/absolute/file.dll")]
    [InlineData("C:\\absolute\\file.dll")]
    [InlineData("./config.ini")]
    [InlineData("")]
    public void NormalizeRelative_rejects_unsafe_paths(string input)
    {
        Assert.Null(PathGuard.NormalizeRelative(input));
    }

    [Fact]
    public void CombineRelative_rejects_traversal()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));

        Assert.Throws<InvalidOperationException>(() => PathGuard.CombineRelative(root, "../outside.dll"));
    }
}