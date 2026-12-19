using Gta6ModManager.Core.Services;
using Xunit;

namespace Gta6ModManager.Core.Tests;

public sealed class VodkaWindowsLaunchTests
{
    // The shape "vodka-launcher.exe --playtest-plan <dir>" prints (launcher/src-tauri/src/process/plan.rs).
    private const string PlanJson = """
        {
          "adapter": "NVIDIA GeForce RTX 4080",
          "prepare": { "program": "C:\\vodka\\vodka.exe", "cwd": "C:\\vodka", "args": ["prepare-shaders"], "env": {} },
          "localWarm": {
            "program": "C:\\vodka\\vodka.exe",
            "cwd": "C:\\Users\\me\\AppData\\Roaming\\app.skuza.vodka\\data",
            "args": ["run", "D:\\Games\\GTA VI\\game_scarlett_master.exe", "--execute"],
            "env": { "LARP_GAME_DIR": "D:\\Games\\GTA VI", "LARP_VSYNC": "1", "LARP_OLD": null }
          }
        }
        """;

    [Fact]
    public void Reads_the_play_command_from_the_launchers_plan()
    {
        var plan = VodkaWindowsLaunch.Parse(PlanJson);

        Assert.Equal(@"C:\vodka\vodka.exe", plan.Program);
        Assert.Equal(@"C:\Users\me\AppData\Roaming\app.skuza.vodka\data", plan.WorkingDirectory);
        Assert.Equal(new[] { "run", @"D:\Games\GTA VI\game_scarlett_master.exe", "--execute" }, plan.Arguments);
        Assert.Equal(@"D:\Games\GTA VI", plan.Environment["LARP_GAME_DIR"]);
        Assert.Equal("1", plan.Environment["LARP_VSYNC"]);
        Assert.True(plan.Environment.ContainsKey("LARP_OLD"));
        Assert.Null(plan.Environment["LARP_OLD"]);   // removed from the game's environment
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("""{ "prepare": {} }""")]
    [InlineData("""{ "localWarm": { "program": "", "cwd": "C:\\", "args": [] } }""")]
    [InlineData("""{ "localWarm": { "program": 5, "cwd": "C:\\", "args": [] } }""")]
    public void A_plan_it_cant_read_says_to_use_the_launcher(string json)
    {
        var error = Assert.Throws<InvalidOperationException>(() => VodkaWindowsLaunch.Parse(json));
        Assert.Contains("Start with to Launcher", error.Message);
    }

    [Fact]
    public void Portable_settings_are_read_from_the_launchers_folder()
    {
        var dir = Path.Combine(Path.GetTempPath(), "gta6-mod-manager-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            Assert.NotEqual(dir, VodkaWindowsLaunch.SettingsDirectory(dir));
            File.WriteAllText(Path.Combine(dir, "vodka-portable.txt"), "");
            Assert.Equal(dir, VodkaWindowsLaunch.SettingsDirectory(dir));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
