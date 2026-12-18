using System.Collections.Concurrent;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Gta6ModManager.App;

// Plays UI sounds. Sounds are made once per theme and speed (UiSounds), mixed on one thread, and written to
// one stream that stays open, so they can overlap and start within a few milliseconds.
internal static class UiAudio
{
    private const int Rate = UiSounds.Rate;
    private const int Chunk = Rate / 200;    // 5 ms per write
    private const int Lead = Rate * 35 / 1000; // how far ahead of the clock the mixer stays
    private const int MaxVoices = 16;
    private const double MaxGain = .5; // 100% volume: -6 dB, so the top of the slider is not jarring

    private sealed class Voice
    {
        public required float[] Data;
        public double Position, Step;
        public float Gain;
        public int Wait;
    }

    private static readonly object Gate = new();
    private static readonly List<Voice> Voices = new();
    private static readonly AutoResetEvent Wake = new(false);
    private static readonly ConcurrentDictionary<UiSound, float[]> Clips = new();
    private static readonly Dictionary<UiSound, long> Last = new();
    private static readonly Random Jitter = new();
    private static string _clipKey = "";
    private static Thread? _thread;
    private static int _failures;

    // Minimum gap between two plays of a sound, so fast clicking stays tidy.
    private static double Cooldown(UiSound s) => s == UiSound.Hover ? .045 : .035;

    // Plays sound after delay seconds. pitch shifts it (1 = as made).
    public static void Play(UiSound sound, double delay = 0, double pitch = 1)
    {
        var o = Motion.Options;
        if (!o.Sound || o.Volume <= 0) return;
        // Hovering over a window in the background makes no sound.
        if (sound == UiSound.Hover && !AppFocused()) return;
        var data = Clip(sound);
        if (data.Length == 0) return;
        var now = Stopwatch.GetTimestamp() + (long)(delay * Stopwatch.Frequency);
        lock (Gate)
        {
            if (Last.TryGetValue(sound, out var last) && Math.Abs(now - last) < Cooldown(sound) * Stopwatch.Frequency) return;
            Last[sound] = now;
            if (Voices.Count >= MaxVoices) Voices.RemoveAt(0);
            // A little variation in pitch and level so repeated sounds never sound mechanical.
            const double spread = .03;
            var volume = Math.Clamp(o.Volume, 0, 100) / 100d;
            Voices.Add(new Voice
            {
                Data = data,
                Step = pitch * (1 + (Jitter.NextDouble() * 2 - 1) * spread),
                Gain = (float)(MaxGain * volume * volume * (1 + (Jitter.NextDouble() * 2 - 1) * .06)),
                Wait = (int)(Math.Max(0, delay) * Rate)
            });
        }
        if (_thread == null)
        {
            _thread = new Thread(Run) { IsBackground = true, Name = "UI sounds", Priority = ThreadPriority.AboveNormal };
            _thread.Start();
        }
        Wake.Set();
    }

    private static Control? _hovered;

    // Things that can be clicked. Runner cards are plain borders that react to taps.
    private static bool Clickable(Control c) =>
        c is Button or ComboBox or ComboBoxItem or ListBoxItem or MenuItem or TabItem || c.Classes.Contains("runner-card");

    // Hover sounds for every window and popup (context menus and dropdown lists open in their own top level),
    // and click sounds for dialogs and popups. MainWindow plays its own clicks, with its pin and mod-toggle rules.
    public static void HookWindows()
    {
        InputElement.PointerMovedEvent.AddClassHandler<TopLevel>((_, e) =>
        {
            var target = (e.Source as Visual)?.GetSelfAndVisualAncestors().OfType<Control>().FirstOrDefault(Clickable);
            if (target is { IsEffectivelyEnabled: false }) target = null;
            if (target == _hovered) return;
            _hovered = target;
            if (target != null) Play(UiSound.Hover);
        }, RoutingStrategies.Tunnel, handledEventsToo: true);
        InputElement.PointerExitedEvent.AddClassHandler<TopLevel>((_, _) => _hovered = null);
        InputElement.PointerPressedEvent.AddClassHandler<TopLevel>(PlayClick, RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    private static void PlayClick(TopLevel top, PointerPressedEventArgs e)
    {
        if (top is MainWindow || e.Source is not Visual v) return;
        if (v is CheckBox || v.FindAncestorOfType<CheckBox>() != null || v.GetSelfAndVisualAncestors().OfType<Control>().Any(Clickable))
            Play(UiSound.Tick);
    }

    // Makes every sound for the current theme and speed in the background, so the first play of a long one
    // does not hold up the UI thread. Runs at startup, when sound is turned on, and on the first play after
    // a theme or speed change (not on the change itself: hovering theme swatches changes the theme often).
    public static void Prepare()
    {
        if (!Motion.Options.Sound) return;
        var (key, voice, speed) = Current();
        Task.Run(() =>
        {
            foreach (var sound in Enum.GetValues<UiSound>())
            {
                if (Clips.ContainsKey(sound)) continue;
                var data = UiSounds.Render(sound, voice, speed);
                lock (Clips)
                {
                    if (key != _clipKey) return; // theme changed while rendering
                    Clips.TryAdd(sound, data);
                }
            }
        });
    }

    private static float[] Clip(UiSound sound)
    {
        var key = _clipKey;
        var (_, voice, speed) = Current();
        // First play since a theme or speed change: make the rest in the background before they are needed.
        if (key != _clipKey) Prepare();
        return Clips.GetOrAdd(sound, s => UiSounds.Render(s, voice, speed));
    }

    // Clears the cache when the theme or speed changes.
    private static (string, SoundVoice, double) Current()
    {
        var theme = ThemeService.Current;
        var voice = SoundVoice.For(theme.Id, theme.IsLight);
        var speed = Motion.Rate;
        var key = $"{voice}|{speed}";
        lock (Clips)
        {
            if (key != _clipKey)
            {
                _clipKey = key;
                Clips.Clear();
            }
        }
        return (key, voice, speed);
    }

    private static bool AppFocused()
    {
        if (!Dispatcher.UIThread.CheckAccess()) return true;
        return Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop ||
               desktop.Windows.Any(w => w.IsActive);
    }

    private static void Run()
    {
        AudioOutput? output = null;
        var buffer = new short[Chunk * 2];
        var mix = new float[Chunk * 2];
        while (true)
        {
            lock (Gate)
                if (Voices.Count == 0) Wake.Reset();
            Wake.WaitOne();
            if (output == null)
            {
                output = _failures < 3 ? AudioOutput.Open() : null;
                if (output == null)
                {
                    _failures++;
                    lock (Gate) Voices.Clear();
                    continue;
                }
            }
            // Keep Lead samples ahead of the clock while anything plays, then stop and let the stream go quiet.
            // Starting fresh each time keeps latency low, and clock drift never builds up.
            var clock = Stopwatch.StartNew();
            long written = 0;
            var silent = 0;
            try
            {
                while (silent < Rate / 10)
                {
                    var target = (long)(clock.Elapsed.TotalSeconds * Rate) + Lead;
                    while (written < target)
                    {
                        silent = Mix(mix) ? 0 : silent + Chunk;
                        for (var i = 0; i < mix.Length; i++)
                        {
                            // Soft limit, so stacked sounds round off instead of clipping.
                            var x = mix[i];
                            var a = Math.Abs(x);
                            if (a > .8f) x = Math.Sign(x) * (.8f + .2f * MathF.Tanh((a - .8f) / .2f));
                            buffer[i] = (short)(x * 32767);
                        }
                        output.Write(buffer);
                        written += Chunk;
                    }
                    Thread.Sleep(2);
                }
            }
            catch (Exception ex)
            {
                // The player quit (sound server restarted, device gone). Open a new one next time.
                Debug.WriteLine(ex.Message);
                output.Dispose();
                output = null;
                _failures++;
                lock (Gate) Voices.Clear();
            }
        }
    }

    // Adds one chunk of every active voice into mix. Returns false when nothing is playing or waiting.
    private static bool Mix(float[] mix)
    {
        Array.Clear(mix);
        lock (Gate)
        {
            for (var v = Voices.Count - 1; v >= 0; v--)
            {
                var voice = Voices[v];
                var frames = voice.Data.Length / 2;
                for (var i = 0; i < Chunk; i++)
                {
                    if (voice.Wait > 0) { voice.Wait--; continue; }
                    var index = (int)voice.Position;
                    if (index + 1 >= frames) { Voices.RemoveAt(v); break; }
                    var frac = (float)(voice.Position - index);
                    var d = voice.Data;
                    mix[2 * i] += voice.Gain * (d[2 * index] + (d[2 * index + 2] - d[2 * index]) * frac);
                    mix[2 * i + 1] += voice.Gain * (d[2 * index + 1] + (d[2 * index + 3] - d[2 * index + 1]) * frac);
                    voice.Position += voice.Step;
                }
            }
            return Voices.Count > 0;
        }
    }
}
