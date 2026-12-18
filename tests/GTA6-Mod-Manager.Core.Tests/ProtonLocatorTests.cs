using Xunit;
using Gta6ModManager.Core.Services;

namespace Gta6ModManager.Core.Tests;

public sealed class ProtonLocatorTests : IDisposable
{
    private readonly string _home = Path.Combine(Path.GetTempPath(), "proton-test-" + Guid.NewGuid().ToString("N"));

    private void MakeProton(string dir)
    {
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "proton"), "#!/usr/bin/env python3");
    }

    [Fact]
    public void Finds_steam_and_custom_proton_and_ignores_folders_without_a_proton_script()
    {
        var steam = Path.Combine(_home, ".local", "share", "Steam");
        MakeProton(Path.Combine(steam, "steamapps", "common", "Proton 9.0"));
        MakeProton(Path.Combine(steam, "compatibilitytools.d", "GE-Proton9-20"));
        Directory.CreateDirectory(Path.Combine(steam, "steamapps", "common", "Proton Hotfix"));

        var found = ProtonLocator.Find(_home, Array.Empty<string>());

        Assert.Equal(new[] { "GE-Proton9-20", "Proton 9.0" }, found.Select(p => p.Name));
    }

    [Fact]
    public void Finds_proton_in_another_steam_library_and_lists_each_install_once()
    {
        var steam = Path.Combine(_home, ".local", "share", "Steam");
        var library = Path.Combine(_home, "games", "SteamLibrary");
        MakeProton(Path.Combine(library, "steamapps", "common", "Proton - Experimental"));
        Directory.CreateDirectory(Path.Combine(steam, "steamapps"));
        File.WriteAllText(Path.Combine(steam, "steamapps", "libraryfolders.vdf"),
            $"\"libraryfolders\"\n{{\n  \"1\"\n  {{\n    \"path\"\t\t\"{library}\"\n  }}\n}}\n");
        // ~/.steam/steam is usually a link to the same folder.
        Directory.CreateDirectory(Path.Combine(_home, ".steam"));
        Directory.CreateSymbolicLink(Path.Combine(_home, ".steam", "steam"), steam);

        var found = ProtonLocator.Find(_home, Array.Empty<string>());

        Assert.Single(found);
        Assert.Equal("Proton - Experimental", found[0].Name);
    }

    [Fact]
    public void Lists_each_version_once_when_the_other_steam_folders_are_links_to_the_default_one()
    {
        var steam = Path.Combine(_home, ".local", "share", "Steam");
        MakeProton(Path.Combine(steam, "steamapps", "common", "Proton 10.0"));
        MakeProton(Path.Combine(steam, "compatibilitytools.d", "GE-Proton11-18"));
        Directory.CreateSymbolicLink(Path.Combine(steam, "compatibilitytools.d", "Proton-GE Latest"), Path.Combine(steam, "compatibilitytools.d", "GE-Proton11-18"));
        Directory.CreateDirectory(Path.Combine(_home, ".steam"));
        Directory.CreateSymbolicLink(Path.Combine(_home, ".steam", "steam"), steam);
        Directory.CreateSymbolicLink(Path.Combine(_home, ".steam", "root"), steam + "/");

        var found = ProtonLocator.Find(_home, Array.Empty<string>());

        Assert.Equal(new[] { "GE-Proton11-18", "Proton 10.0" }, found.Select(p => p.Name));
        Assert.All(found, p => Assert.StartsWith(steam, p.Path));
    }

    public void Dispose()
    {
        if (Directory.Exists(_home))
            Directory.Delete(_home, recursive: true);
    }
}
