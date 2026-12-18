using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace Gta6ModManager.App;

public partial class SettingsWindow
{
    private MainWindow? Host => TopLevel.GetTopLevel(this) as MainWindow;
    private string? _preview;

    private int _hoverVersion;
    private async void PreviewTheme(object? sender, PointerEventArgs e)
    {
        if (sender is Button { Tag: string id } && Motion.Enabled && Motion.Options.Cursor)
        {
            var version = ++_hoverVersion;
            await Task.Delay(135);
            if (version != _hoverVersion || sender is not Button { IsPointerOver: true } ||
                !Motion.Enabled || !Motion.Options.Cursor || id == _vm.Theme) return;
            _preview = id;
            ThemeService.Apply(id);
            Host?.Wave();
        }
    }

    private void RestoreTheme(object? sender, PointerEventArgs e)
    {
        if (sender is Button { Tag: string id } && (_preview == null || _preview == id))
            EndThemePreview();
    }

    private void EndThemePreview()
    {
        ++_hoverVersion;
        if (_preview == null) return;
        _preview = null;
        ThemeService.Apply(_vm.Theme);
    }

    private void TestAnimations(object? sender, RoutedEventArgs e) => Host?.Demo();

    internal void BuildEffects()
    {
        var o = Motion.Options;
        var sync = true;
        var refresh = new List<Action>();
        var save = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        save.Tick += async (_, _) =>
        {
            save.Stop();
            try { await _vm.SaveEffectsAsync(); }
            catch (Exception ex) { _vm.StatusMessage = ex.Message; }
        };
        // Sound settings save without switching the preset to Custom: the preset only sets them.
        void Changed(bool custom = true)
        {
            if (sync) return;
            if (custom) Preset.SelectedIndex = 3;
            save.Stop();
            save.Start();
        }
        void Flag(string name, Func<bool> get, Action<bool> set, UiSound? preview = null)
        {
            var box = new CheckBox { Content = name };
            refresh.Add(() => box.IsChecked = get());
            box.IsCheckedChanged += (_, _) =>
            {
                set(box.IsChecked == true);
                if (preview is { } sound && !sync && box.IsChecked == true) { UiAudio.Prepare(); UiAudio.Play(sound, .05); }
                Changed(preview == null);
            };
            box.Margin = new Avalonia.Thickness(0, 0, 14, 0);
            Flags.Children.Add(box);
        }
        void Range(string name, Func<int> get, Action<int> set, int min = 0, int max = 100, UiSound? preview = null)
        {
            var label = new TextBlock();
            var slider = new Slider { Minimum = min, Maximum = max, TickFrequency = 5, IsSnapToTickEnabled = true };
            refresh.Add(() => { slider.Value = get(); label.Text = $"{name}   {get()}%"; });
            slider.ValueChanged += (_, _) =>
            {
                set((int)slider.Value);
                label.Text = $"{name}   {get()}%";
                if (preview is { } sound && !sync) UiAudio.Play(sound);
                Changed(preview == null);
            };
            EffectsPanel.Children.Add(label);
            EffectsPanel.Children.Add(slider);
        }
        Flag("Background effects", () => o.Background, b => o.Background = b);
        Flag("Interactive cursor", () => o.Cursor, b => o.Cursor = b);
        Flag("Parallax", () => o.Parallax, b => o.Parallax = b);
        Flag("Local time lighting", () => o.Clock, b => o.Clock = b);
        Flag("UI sounds", () => o.Sound, b => o.Sound = b, UiSound.Success);
        Flag("Extra sounds", () => o.ExtraSounds, b => o.ExtraSounds = b, UiSound.Whoosh);
        Range("Particle density", () => o.Density, v => o.Density = v);
        Range("Animation speed", () => o.Speed, v => o.Speed = v, 50, 200);
        Range("Glow intensity", () => o.Glow, v => o.Glow = v);
        Range("Sound volume", () => o.Volume, v => o.Volume = v, preview: UiSound.Tick);
        Preset.ItemsSource = new[] { "Minimal", "Balanced", "Cinematic", "Custom" };
        int Match() => (Motion.Enabled, Motion.ParticlesEnabled, o.Background, o.Cursor, o.Parallax, o.Clock, o.Speed, o.Density, o.Glow) switch
        {
            (true, false, false, false, false, false, 100, 0, 0) => 0,
            (true, true, true, true, true, false, 100, 40, 60) => 1,
            (true, true, true, true, true, true, 100, 100, 100) => 2,
            _ => 3
        };
        foreach (var update in refresh) update();
        Preset.SelectedIndex = Match();
        sync = false;
        Preset.SelectionChanged += (_, _) =>
        {
            var i = Preset.SelectedIndex;
            if (sync || i is < 0 or > 2) return;
            sync = true;
            AnimationsBox.IsChecked = true;
            ParticlesBox.IsChecked = o.Background = o.Cursor = o.Parallax = i > 0;
            o.Clock = i == 2;
            o.Speed = 100;
            o.Density = new[] { 0, 40, 100 }[i];
            o.Glow = new[] { 0, 60, 100 }[i];
            // Minimal is silent, Balanced plays the core sounds, Cinematic plays everything.
            o.Sound = i > 0;
            o.ExtraSounds = i == 2;
            foreach (var update in refresh) update();
            sync = false;
            save.Stop();
            save.Start();
        };
        AnimationsBox.IsCheckedChanged += (_, _) => Changed();
        ParticlesBox.IsCheckedChanged += (_, _) => Changed();
    }
}
