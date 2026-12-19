using Gta6ModManager.Core.Infrastructure;
using System.Globalization;
using System.Text.Json;
using Gta6ModManager.Core.Models;

namespace Gta6ModManager.Core.Services;

// Starting VODKA's executable directly on Linux, without its launcher, the way the launcher itself does it: VODKA's own
// linux/run.sh (which converts paths, picks the shader compiler, sets up umu and Proton's sandbox), with the launcher's
// settings passed as LARP_* variables.
//
// The paths come from the runner as set in the manager: run.sh and shader-replace/ beside the runner exe, and the runner's
// Proton version. The game folder and the graphics, input and content settings come from VODKA's launcher configuration
// (launcher-config.json beside the exe in portable mode, otherwise $XDG_CONFIG_HOME/vodka), read at every Play so a
// setting changed in the launcher applies here too. Mirrors launcher/src-tauri/src/process/environment.rs.
public static class VodkaLaunch
{
    public sealed record Plan(string Command, string Environment, string GameExe);

    private const string GameExeName = "game_scarlett_master.exe";

    // A VODKA runner on Linux (Proton) that starts vodka.exe itself rather than its launcher.
    public static bool Applies(ModRunner runner) =>
        !OperatingSystem.IsWindows()
        && runner.Platform == RunnerPlatform.LinuxProton
        && !runner.UseLauncher
        && string.Equals(Path.GetFileName(runner.RunnerExePath), "vodka.exe", StringComparison.OrdinalIgnoreCase)
        && KnownRunners.Detect(runner) is { Id: "vodka" };

    public static string RunScript(ModRunner runner) =>
        Path.Combine(Path.GetDirectoryName(runner.RunnerExePath!)!, "linux", "run.sh");

    // Where the launcher keeps launcher-config.json for this installation.
    public static string ConfigDirectory(string installDir)
    {
        if (File.Exists(Path.Combine(installDir, "launcher-config.json")) || File.Exists(Path.Combine(installDir, "vodka-portable.txt")))
            return installDir;
        var xdg = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        var config = string.IsNullOrWhiteSpace(xdg) || !Path.IsPathRooted(xdg)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config")
            : xdg;
        return Path.Combine(config, "vodka");
    }

    // The command and environment lines for Play, or null with the reason it can't be built.
    public static Plan? Build(ModRunner runner, out string? problem, string? configDirectory = null)
    {
        problem = null;
        var installDir = Path.GetDirectoryName(runner.RunnerExePath!)!;
        var runSh = RunScript(runner);
        if (!File.Exists(runSh))
        {
            problem = $"VODKA's Linux scripts weren't found next to the runner exe ({runSh}). Use the Linux release of VODKA, or start its launcher.";
            return null;
        }

        var configPath = Path.Combine(configDirectory ?? ConfigDirectory(installDir), "launcher-config.json");
        JsonElement root;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(configPath));
            root = doc.RootElement.Clone();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            problem = $"VODKA's settings couldn't be read ({configPath}). Open VODKA's launcher once and choose the game folder.";
            return null;
        }

        var paths = Obj(root, "paths");
        var linux = Obj(root, "linux");
        var launch = Obj(root, "launch");

        // The game: the file chosen in the launcher, or game_scarlett_master.exe in the game folder.
        var gameDir = Str(paths, "gameDir");
        var gameFile = Str(linux, "gameFile");
        var game = gameFile.Length > 0 && File.Exists(gameFile) ? gameFile
            : gameDir.Length > 0 ? Path.Combine(gameDir, GameExeName) : string.Empty;
        if (game.Length == 0 || !File.Exists(game))
        {
            problem = gameDir.Length == 0
                ? "No game folder is set in VODKA. Open VODKA's launcher once and choose the game folder."
                : $"The game wasn't found where VODKA's settings say: {game}";
            return null;
        }

        // run.sh refuses to start without Microsoft's shader compiler, which VODKA can't ship: say so before Play rather than
        // after it exits.
        var prefix = NonEmpty(Str(linux, "protonPrefix")) ?? DefaultPrefix();
        if (!HasCompiler(installDir, prefix))
        {
            problem = $"VODKA's shader compiler (d3dcompiler_47.dll) is missing. Run \"bash linux/setup.sh --install-compiler\" in {installDir}, " +
                      "or choose Install shader compiler in VODKA's launcher.";
            return null;
        }

        var env = new List<(string Key, string Value)>();
        void Set(string key, string? value)
        {
            if (!string.IsNullOrEmpty(value))
                env.Add((key, value));
        }

        // Runner and folders. The runner's own Proton version wins over the one saved in VODKA.
        Set("VODKA_RUNNER", "proton");
        Set("PROTONPATH", NonEmpty(runner.ProtonPath) ?? NonEmpty(Str(linux, "proton")));
        Set("WINEPREFIX", NonEmpty(Str(linux, "protonPrefix")));
        Set("LARP_LINUX_DATA", NonEmpty(Str(paths, "dataDir")));
        Set("LARP_LINUX_CACHE", NonEmpty(Str(paths, "cacheDir")));
        var shaders = NonEmpty(Str(paths, "shaderReplace")) ?? Path.Combine(installDir, "shader-replace");
        if (Directory.Exists(shaders))
            Set("LARP_SHADER_REPLACE", shaders);
        Set("LARP_FSR_PATH", NonEmpty(Str(linux, "fsr")));
        Set("LARP_MNK_BINDINGS", Bindings(Str(paths, "bindings"), Path.GetDirectoryName(game)!, Str(paths, "dataDir")));

        // Settings, as the launcher passes them.
        var owned = new List<string>();
        if (Bool(launch, "ultimateEdition", false)) owned.Add("9PN4LLBR8RCH");
        if (Bool(launch, "viceCityPack", false)) owned.Add("9PLVSSH8849X");
        if (owned.Count > 0) Set("LARP_OWNED", string.Join(',', owned));

        var dlssPreset = Str(launch, "dlssPreset");
        if (dlssPreset.Length > 0 && dlssPreset != "default") Set("LARP_DLSS_PRESET", dlssPreset);
        var resolution = Str(launch, "resolution");
        if (resolution.Length > 0 && resolution != "default") Set("LARP_RESOLUTION", resolution);
        var workers = Num(launch, "subrenderWorkers");
        if (workers is > 0) Set("LARP_SUBRENDER_WORKERS", Format(workers.Value));
        Set("LARP_LAZY_PIPELINES", Bool(launch, "lazyPipelines", false) ? "1" : "0");
        Set("LARP_PERF_OVERLAY", Bool(launch, "perfOverlay", false) ? "1" : "0");
        if (Bool(launch, "hidePipelineBanner", false)) Set("LARP_HIDE_PIPELINE_BANNER", "1");
        var language = Str(launch, "gameLanguage");
        if (language.Length > 0 && language != "auto") Set("LARP_GAME_LANGUAGE", language);
        if (!Bool(launch, "allowTearing", true)) Set("LARP_NO_TEARING", "1");
        if (Bool(launch, "vsync", false)) Set("LARP_VSYNC", "1");
        if (!Bool(launch, "asyncCompute", true)) Set("LARP_ASYNC_COMPUTE", "0");
        if (Bool(launch, "weatherFix", false)) Set("LARP_WEATHER_FIX", "1");
        if (Bool(launch, "rainFix", false)) Set("LARP_RAIN_FIX", "1");
        if (!Bool(launch, "dsTriggers", true)) Set("LARP_DS_TRIGGERS", "0");
        if (!Bool(launch, "dsHaptics", true)) Set("LARP_DS_HAPTICS", "0");
        var strength = Str(launch, "dsTriggerStrength");
        if (strength is "strong" or "medium" or "weak" or "off") Set("LARP_DS_TRIGGER_STRENGTH", strength);
        var lightbar = Str(launch, "dsLightbar");
        if (lightbar.Length > 0 && lightbar != "dynamic") Set("LARP_DS_LIGHTBAR", lightbar);
        switch (Str(launch, "dsInput"))
        {
            case "native": Set("LARP_DUALSENSE", "native"); Set("LARP_DS_SDL", "0"); break;
            case "sdl": Set("LARP_DUALSENSE", "auto"); Set("LARP_DS_SDL", "1"); break;
        }
        if (Num(launch, "keptMipsMb") is { } mips) Set("LARP_KEPT_MIPS_MB", Format(mips));
        if (Num(launch, "dstorageCacheGb") is { } cache) Set("LARP_DSTORAGE_CACHE_GB", Format(cache));
        Set("LARP_RT", "hardware");
        Set("LARP_ULTRAWIDE", Bool(launch, "ultrawide", false) ? "1" : "0");
        if (Bool(launch, "disableNativeMods", false)) Set("LARP_NO_MODS", "1");
        if (Num(launch, "mipBias") is { } bias) Set("LARP_MIP_BIAS", Format(bias));
        if (Bool(launch, "gpuCrashDiagnostics", false)) Set("LARP_D3D12_DRED", "1");
        if (Obj(root, "theme") is { ValueKind: JsonValueKind.Object } theme && Str(theme, "preset") is { Length: > 0 } preset)
        {
            var parts = new List<string> { preset };
            if (Obj(theme, "colors") is { ValueKind: JsonValueKind.Object } colors)
                parts.AddRange(colors.EnumerateObject().Select(c => $"{c.Name}={c.Value}"));
            Set("LARP_OVERLAY_THEME", string.Join(';', parts));
        }
        // Graphics overrides pinned in the launcher's System page.
        if (Obj(linux, "pins") is { ValueKind: JsonValueKind.Object } pins && Str(pins, "frame_generation") is { Length: > 0 } frameGeneration)
            Set("LARP_FRAME_GENERATION", frameGeneration);

        // run.sh GAME -- vodka run options -- title arguments
        var args = new List<string> { "--console", NonEmpty(Str(launch, "console")) ?? "series-s" };
        if (Num(launch, "streamBudget") is { } stream) args.AddRange(["--stream-budget", Format(stream)]);
        if (Num(launch, "cardBudget") is { } card) args.AddRange(["--card-budget", Format(card)]);
        args.Add("--");
        if (Bool(launch, "skipIntro", true)) args.Add("-skipToIIS");

        var command = "bash " + RunnerLauncher.ShellQuote(runSh) + " " + RunnerLauncher.ShellQuote(game) + " --"
                      + string.Concat(args.Select(a => " " + RunnerLauncher.ShellQuote(a)));
        var environment = string.Join('\n', env.Select(e => e.Key + "=" + RunnerLauncher.ShellQuote(e.Value)));
        return new Plan(command, environment, game);
    }

    public const string SdkLicenseUrl = "https://learn.microsoft.com/legal/windows-sdk/license";

    // Whether this VODKA install on Linux still needs the shader compiler: it has its Linux scripts, and the verified DLL is
    // neither beside vodka.exe nor in the Proton prefix VODKA's settings name (or run.sh's default one).
    public static bool NeedsCompiler(string? vodkaExe)
    {
        if (OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(vodkaExe) || !File.Exists(vodkaExe))
            return false;
        var installDir = Path.GetDirectoryName(vodkaExe)!;
        if (!File.Exists(Path.Combine(installDir, "linux", "setup.sh")))
            return false;
        return !HasCompiler(installDir, PrefixFor(installDir));
    }

    private static string PrefixFor(string installDir)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(ConfigDirectory(installDir), "launcher-config.json")));
            if (NonEmpty(Str(Obj(doc.RootElement, "linux"), "protonPrefix")) is { } prefix)
                return prefix;
        }
        catch
        {
            // No settings yet: run.sh uses its default prefix.
        }
        return DefaultPrefix();
    }

    // Runs VODKA's own "linux/setup.sh --install-compiler": it downloads the Windows SDK cabinet from Microsoft, checks the
    // cabinet's and the DLL's SHA-256, and puts d3dcompiler_47.dll beside vodka.exe. Only call it after the user has accepted
    // the Windows SDK license. Returns whether it worked, and the script's output.
    public static async Task<(bool Ok, string Output)> InstallCompilerAsync(string vodkaExe, CancellationToken cancellation = default)
    {
        var installDir = Path.GetDirectoryName(vodkaExe)!;
        var info = new System.Diagnostics.ProcessStartInfo("bash")
        {
            WorkingDirectory = installDir,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        info.ArgumentList.Add(Path.Combine(installDir, "linux", "setup.sh"));
        info.ArgumentList.Add("--install-compiler");

        using var process = System.Diagnostics.Process.Start(info) ?? throw new InvalidOperationException("Could not start bash.");
        var stdout = process.StandardOutput.ReadToEndAsync(cancellation);
        var stderr = process.StandardError.ReadToEndAsync(cancellation);
        await process.WaitForExitAsync(cancellation);
        var output = ((await stdout) + (await stderr)).Trim();
        var ok = process.ExitCode == 0 && HasCompiler(installDir, PrefixFor(installDir));
        if (ok)
            Log.Info($"Installed VODKA's shader compiler in {installDir}.");
        else
            Log.Warn($"Installing VODKA's shader compiler in {installDir} failed (exit code {process.ExitCode}): {output}");
        return (ok, output);
    }

    // The verified x64 d3dcompiler_47.dll from the Windows SDK, as linux/common.sh checks it: beside vodka.exe, or in the
    // Proton prefix's system32.
    private const string CompilerSha256 = "3e56c1a0867aa04cbca948b3664fcac5d51275865cd044a45a3fd6ce636ee914";

    public static bool HasCompiler(string installDir, string prefix) =>
        new[]
        {
            Path.Combine(installDir, "d3dcompiler_47.dll"),
            Path.Combine(prefix, "drive_c", "windows", "system32", "d3dcompiler_47.dll"),
            Path.Combine(prefix, "pfx", "drive_c", "windows", "system32", "d3dcompiler_47.dll")
        }.Any(IsVerifiedCompiler);

    // run.sh's default prefix: $XDG_DATA_HOME/vodka/proton.
    private static string DefaultPrefix()
    {
        var xdg = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        var data = string.IsNullOrWhiteSpace(xdg) || !Path.IsPathRooted(xdg)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share")
            : xdg;
        return Path.Combine(data, "vodka", "proton");
    }

    // Hashing 4.7 MB on every Play-button refresh would be wasteful: the answer is kept per file, size and change time.
    private static readonly Dictionary<string, (long Size, DateTime Changed, bool Ok)> CompilerChecks = new();

    // Tests can't hold Microsoft's DLL: they stand in their own check here.
    internal static Func<string, bool>? CompilerCheckForTests;

    private static bool IsVerifiedCompiler(string path)
    {
        if (CompilerCheckForTests is { } check)
            return check(path);
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists)
                return false;
            lock (CompilerChecks)
            {
                if (CompilerChecks.TryGetValue(path, out var seen) && seen.Size == info.Length && seen.Changed == info.LastWriteTimeUtc)
                    return seen.Ok;
            }
            using var stream = info.OpenRead();
            var ok = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(stream)) == CompilerSha256;
            lock (CompilerChecks)
                CompilerChecks[path] = (info.Length, info.LastWriteTimeUtc, ok);
            return ok;
        }
        catch
        {
            return false;
        }
    }

    // The launcher's choice of bindings file: the one set, else bindings.ini in the game folder, else in the data folder.
    private static string? Bindings(string configured, string gameDir, string dataDir)
    {
        if (configured.Length > 0)
            return configured;
        var inGame = Path.Combine(gameDir, "bindings.ini");
        if (File.Exists(inGame))
            return inGame;
        var inData = dataDir.Length > 0 ? Path.Combine(dataDir, "bindings.ini") : null;
        return inData is not null && File.Exists(inData) ? inData : null;
    }

    private static JsonElement Obj(JsonElement parent, string name) =>
        parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out var value) ? value : default;

    private static string Str(JsonElement parent, string name) =>
        Obj(parent, name) is { ValueKind: JsonValueKind.String } value ? value.GetString() ?? string.Empty : string.Empty;

    private static bool Bool(JsonElement parent, string name, bool fallback) =>
        Obj(parent, name) switch
        {
            { ValueKind: JsonValueKind.True } => true,
            { ValueKind: JsonValueKind.False } => false,
            _ => fallback
        };

    private static double? Num(JsonElement parent, string name) =>
        Obj(parent, name) is { ValueKind: JsonValueKind.Number } value ? value.GetDouble() : null;

    private static string Format(double value) => value.ToString(CultureInfo.InvariantCulture);

    private static string? NonEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
}
