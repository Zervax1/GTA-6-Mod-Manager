using Avalonia.Controls;
using Avalonia.Interactivity;
using Gta6ModManager.Core.Infrastructure;
using Gta6ModManager.Core.Services;

namespace Gta6ModManager.App;

// GUI editor for common larp-more-better launcher settings (options.ini / env.ini).
public partial class LarpSettingsWindow : Window
{
    private readonly string _root;
    private readonly Dictionary<string, string> _options = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _env = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _optionLines = [];
    private readonly List<string> _envLines = [];

    public LarpSettingsWindow()
    {
        InitializeComponent();
        _root = "";
    }

    public LarpSettingsWindow(string runnerDirectory)
    {
        InitializeComponent();
        _root = ResolveRoot(runnerDirectory);
        PathText.Text = $"Install root: {_root}";

        SetupChoices();
        FrameRateSlider.PropertyChanged += (_, e) => { if (e.Property.Name == "Value") FrameRateValueText.Text = FrameRateLabel(FrameRateSlider.Value); };
        MonitorSlider.PropertyChanged += (_, e) => { if (e.Property.Name == "Value") MonitorValueText.Text = MonitorLabel(MonitorSlider.Value); };
        LoadFile(Path.Combine(_root, "options.ini"), _optionLines, _options);
        LoadFile(Path.Combine(_root, "env.ini"), _envLines, _env);
        LoadUi();
        StatusText.Text = "Saves to options.ini and env.ini. Existing unknown keys are kept.";
    }

    public static bool IsLarpRunner(string? runnerDirectory)
    {
        if (string.IsNullOrWhiteSpace(runnerDirectory))
            return false;
        return KnownRunners.Detect(runnerDirectory)?.Id == "larp-more-better";
    }

    private void SetupChoices()
    {
        ConsoleBox.ItemsSource = new[] { "series-x (default)", "series-s" };
        VsyncBox.ItemsSource = new[] { "default", "on", "off" };
        NoTearingBox.ItemsSource = new[] { "default", "on", "off" };
        DisplayModeBox.ItemsSource = new[] { "default", "borderless", "windowed", "fullscreen" };
        MfgUnlockerBox.ItemsSource = new[] { "auto", "on", "off" };
        PrewarmBox.ItemsSource = new[] { "default", "full", "essential" };
        ShaderReplaceBox.ItemsSource = new[] { "default", "on", "off" };
        CpuCoresBox.ItemsSource = new[] { "default", "fast", "free", "title" };
        AudioBufferBox.ItemsSource = new[] { "default", "low", "medium", "high" };
    }

    private void LoadUi()
    {
        ConsoleBox.SelectedItem = Get(_options, "_console") == "s" ? "series-s" : "series-x (default)";
        VsyncBox.SelectedItem = Pick(VsyncBox, Get(_options, "vsync"), "default");
        NoTearingBox.SelectedItem = Pick(NoTearingBox, Get(_options, "no_tearing"), "default");
        DisplayModeBox.SelectedItem = Pick(DisplayModeBox, Get(_options, "display_mode"), "default");
        FrameRateSlider.Value = ParseInt(Get(_env, "LARP_FRAME_RATE"), 0, 0, 240);
        FrameRateValueText.Text = FrameRateLabel(FrameRateSlider.Value);
        MonitorSlider.Value = ParseInt(Get(_env, "LARP_MONITOR"), 0, 0, 9);
        MonitorValueText.Text = MonitorLabel(MonitorSlider.Value);

        StreamlineBox.IsChecked = Get(_options, "streamline", "on") != "off";
        FrameWarpBox.IsChecked = Get(_options, "frame_warp") == "on";
        MfgUnlockerBox.SelectedItem = Pick(MfgUnlockerBox, Get(_options, "mfg_unlocker"), "auto");
        LowMemoryBox.IsChecked = Get(_options, "low_memory") == "on";
        PrewarmBox.SelectedItem = Pick(PrewarmBox, Get(_options, "launcher_prewarm_tier"), "default");
        ShaderReplaceBox.SelectedItem = Pick(ShaderReplaceBox, Get(_options, "shader_replace"), "default");

        CpuCoresBox.SelectedItem = Pick(CpuCoresBox, Get(_options, "cpu_cores"), "default");
        ShadowAltBox.IsChecked = Get(_options, "shadow_forms") == "alt";
        AudioBufferBox.SelectedItem = Pick(AudioBufferBox, Get(_options, "audio_buffer"), "default");
    }

    private void SaveUi()
    {
        SetChoice(_options, "_console", ConsoleBox.SelectedItem as string == "series-s" ? "s" : "");
        SetChoice(_options, "vsync", Sel(VsyncBox));
        SetChoice(_options, "no_tearing", Sel(NoTearingBox));
        SetChoice(_options, "display_mode", Sel(DisplayModeBox));
        SetText(_env, "LARP_FRAME_RATE", FrameRateSlider.Value <= 0 ? "" : ((int)Math.Round(FrameRateSlider.Value)).ToString());
        SetText(_env, "LARP_MONITOR", MonitorSlider.Value <= 0 ? "" : ((int)Math.Round(MonitorSlider.Value)).ToString());

        SetChoice(_options, "streamline", StreamlineBox.IsChecked == true ? "on" : "off");
        SetChoice(_options, "frame_warp", FrameWarpBox.IsChecked == true ? "on" : "off");
        SetChoice(_options, "mfg_unlocker", Sel(MfgUnlockerBox), removeWhen: "auto");
        SetChoice(_options, "low_memory", LowMemoryBox.IsChecked == true ? "on" : "off", removeWhen: "off");
        SetChoice(_options, "launcher_prewarm_tier", Sel(PrewarmBox));
        SetChoice(_options, "shader_replace", Sel(ShaderReplaceBox));

        SetChoice(_options, "cpu_cores", Sel(CpuCoresBox));
        SetChoice(_options, "shadow_forms", ShadowAltBox.IsChecked == true ? "alt" : "");
        SetChoice(_options, "audio_buffer", Sel(AudioBufferBox));
    }

    private static string Sel(ComboBox box) => box.SelectedItem as string ?? "default";

    private static string Pick(ComboBox box, string value, string fallback)
    {
        var items = box.ItemsSource?.Cast<string>().ToList() ?? [];
        return items.FirstOrDefault(i => string.Equals(i, value, StringComparison.OrdinalIgnoreCase)) ?? fallback;
    }

    private static string Get(Dictionary<string, string> map, string key, string fallback = "")
        => map.TryGetValue(key, out var value) ? value : fallback;

    private static void SetChoice(Dictionary<string, string> map, string key, string? value, string? removeWhen = "default")
    {
        var v = (value ?? "").Trim();
        if (v.Length == 0 || (removeWhen is not null && string.Equals(v, removeWhen, StringComparison.OrdinalIgnoreCase)))
            map.Remove(key);
        else
            map[key] = v;
    }

    private static void SetText(Dictionary<string, string> map, string key, string? value)
    {
        var v = (value ?? "").Trim();
        if (v.Length == 0) map.Remove(key);
        else map[key] = v;
    }

    private static void LoadFile(string path, List<string> lines, Dictionary<string, string> map)
    {
        lines.Clear();
        map.Clear();
        if (!File.Exists(path))
            return;
        foreach (var raw in File.ReadAllLines(path))
        {
            lines.Add(raw);
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#') || line.StartsWith(';') || line.StartsWith('['))
                continue;
            var i = raw.IndexOf('=');
            if (i <= 0) continue;
            var key = raw[..i].Trim();
            var value = raw[(i + 1)..].Trim();
            if (key.Length > 0)
                map[key] = value;
        }
    }

    private static string Render(List<string> originalLines, Dictionary<string, string> map)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var output = new List<string>();
        foreach (var raw in originalLines)
        {
            var i = raw.IndexOf('=');
            var key = i > 0 ? raw[..i].Trim() : null;
            if (key is null || key.Length == 0 || raw.TrimStart().StartsWith('#') || raw.TrimStart().StartsWith(';') || raw.TrimStart().StartsWith('['))
            {
                output.Add(raw);
                continue;
            }
            seen.Add(key);
            if (map.TryGetValue(key, out var value))
                output.Add(key + " = " + value);
            // else: removed key, drop line
        }

        var extras = map.Keys.Where(k => !seen.Contains(k)).OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToList();
        if (extras.Count > 0)
        {
            if (output.Count > 0 && output[^1].Trim().Length != 0)
                output.Add("");
            foreach (var key in extras)
                output.Add(key + " = " + map[key]);
        }

        return output.Count == 0 ? "" : string.Join('\n', output) + "\n";
    }

    private async void OnSaveClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            SaveUi();
            Directory.CreateDirectory(_root);
            WriteAtomic(Path.Combine(_root, "options.ini"), Render(_optionLines, _options));
            WriteAtomic(Path.Combine(_root, "env.ini"), Render(_envLines, _env));
            Log.Info($"Saved larp launcher settings in {_root}.");
            Close(true);
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Save failed: {ex.Message}";
            Log.Warn($"Failed to save larp settings: {ex}");
        }
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close(false);

    private static string ResolveRoot(string runnerDirectory)
    {
        var full = Path.GetFullPath(runnerDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (File.Exists(Path.Combine(full, "options.ini")) || File.Exists(Path.Combine(full, "larp-launcher.exe")))
            return full;
        var parent = Path.GetDirectoryName(full);
        if (!string.IsNullOrEmpty(parent) && (File.Exists(Path.Combine(parent, "options.ini")) || File.Exists(Path.Combine(parent, "larp-launcher.exe"))))
            return parent;
        return full;
    }

    private static void WriteAtomic(string path, string content)
    {
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, content);
        File.Move(tmp, path, overwrite: true);
    }

    private static double ParseInt(string value, double fallback, double min, double max)
    {
        if (!int.TryParse(value?.Trim(), out var n)) return fallback;
        return Math.Clamp(n, min, max);
    }

    private static string FrameRateLabel(double value)
    {
        var n = (int)Math.Round(value);
        return n <= 0 ? "default" : n + " fps";
    }

    private static string MonitorLabel(double value)
    {
        var n = (int)Math.Round(value);
        return n <= 0 ? "default" : n.ToString();
    }
}
