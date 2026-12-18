using System.Diagnostics;
using Avalonia.Animation.Easings;
using Avalonia.Threading;

namespace Gta6ModManager.App;

// Drives short animations one frame at a time from a single timer: each tween calls its apply action with the eased
// progress (0 to 1). Used for the runner cards instead of compositor animations, so what is on screen is always exactly
// what the layout says and an interrupted animation can't leave a card stuck half way.
public sealed class Tweener
{
    private sealed record Tween(object Key, long Start, TimeSpan Duration, Func<double, double> Ease, Action<double> Apply, Action? Done);

    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private readonly List<Tween> _running = new();

    public Tweener() => _timer.Tick += (_, _) => Step();

    public static Func<double, double> EaseOf(Easing easing) => easing.Ease;

    // Starts a tween. A new one with the same key replaces the old one where it stands.
    public void Run(object key, TimeSpan duration, Func<double, double> ease, Action<double> apply, Action? done = null)
    {
        _running.RemoveAll(t => Equals(t.Key, key));
        if (!Motion.Enabled || duration <= TimeSpan.Zero)
        {
            apply(1);
            done?.Invoke();
            return;
        }

        apply(0);
        _running.Add(new Tween(key, Stopwatch.GetTimestamp(), duration, ease, apply, done));
        if (!_timer.IsEnabled)
            _timer.Start();
    }

    public void Cancel(object key) => _running.RemoveAll(t => Equals(t.Key, key));

    private void Step()
    {
        foreach (var tween in _running.ToList())
        {
            var t = Math.Clamp(Stopwatch.GetElapsedTime(tween.Start).TotalMilliseconds / tween.Duration.TotalMilliseconds, 0, 1);
            tween.Apply(tween.Ease(t));
            if (t >= 1)
            {
                _running.Remove(tween);
                tween.Done?.Invoke();
            }
        }

        if (_running.Count == 0)
            _timer.Stop();
    }
}
