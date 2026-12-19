using Gta6ModManager.Core.Models;
using Gta6ModManager.Core.Services;
using Xunit;

namespace Gta6ModManager.Core.Tests;

public sealed class RunnerVersionTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "gta6mm-runner-version", Guid.NewGuid().ToString("N"));

    public RunnerVersionTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    [Fact]
    public void Reads_version_json_in_bin_from_the_runner_folder()
    {
        Directory.CreateDirectory(Path.Combine(_root, "bin"));
        File.WriteAllText(Path.Combine(_root, "bin", "version.json"), "{\"version\": \"v0.6.3\"}");
        Assert.Equal("v0.6.3", RunnerVersion.Detect(_root));
    }

    [Fact]
    public void Reads_build_txt_above_a_bin_runner_folder()
    {
        var bin = Path.Combine(_root, "bin");
        Directory.CreateDirectory(bin);
        File.WriteAllText(Path.Combine(_root, "BUILD.txt"), "larp-more-better v0.6.3 for Windows x64\nversion=v0.6.3\nengine_commit=e605\n");
        Assert.Equal("v0.6.3", RunnerVersion.Detect(bin));
    }

    [Fact]
    public void Reads_the_first_changelog_heading_and_adds_a_v()
    {
        File.WriteAllText(Path.Combine(_root, "CHANGELOG.md"),
            "# Changelog\n\n## Unreleased\n\n## 0.7.0 - Camera controls\n\n## 0.6.9 - Older\n");
        Assert.Equal("v0.7.0", RunnerVersion.Detect(_root));
    }

    [Fact]
    public void Falls_back_to_the_installed_tag_and_ignores_text_that_is_not_a_version()
    {
        Assert.Null(RunnerVersion.Detect(_root));
        Assert.Equal("v1.2.0", RunnerVersion.Of(new ModRunner { Id = "a", Name = "A", RunnerDirectory = _root, InstalledVersion = "1.2.0" }));
        Assert.Null(RunnerVersion.Normalize("nightly"));
        Assert.Equal("v0.4.15-beta.1", RunnerVersion.Normalize("v0.4.15-beta.1"));
    }
}
