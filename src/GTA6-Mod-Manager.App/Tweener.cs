using System.Diagnostics;
using Avalonia.Animation.Easings;
using Avalonia.Threading;

namespace Gta6ModManager.App;

// Drives short animations one frame at a time, in step with the screen's own refresh (a frame is asked for only while
// something is moving, and none is asked for when nothing is): each tween calls its apply action with the eased
// progress (0 to 1). Used for the runner cards instead of compositor animations, so what is on screen is always exactly
// what the layout says and an interrupted animation can't leave a card stuck half way.
public sealed class Tweener
{
    private sealed record Tween(object Key, long Start, TimeSpan Duration, Func<double, double> Ease, Action<double> Apply, Action? Done);

    // Used only when there is no window to ask for frames yet.
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private readonly List<Tween> _running = new();
    private readonly List<Tween> _frame = new();
    private bool _framePending;

    public Tweener() => _timer.Tick += (_, _) => Step();

    private static Avalonia.Controls.TopLevel? Window =>
        (Avalonia.Application.Current?.ApplicationLifetime as Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)?.MainWindow;

    private void Schedule()
    {
        if (_framePending || _timer.IsEnabled)
            return;

        if (Window is { } window)
        {
            _framePending = true;
            window.RequestAnimationFrame(_ =>
            {
                _framePending = false;
                Step();
            });
        }
        else
            _timer.Start();
    }

    public static Func<double, double> EaseOf(Easing easing) => easing.Ease;

    // Starts a tween. A new one with the same key replaces the old one where it stands.
    public void Run(object key, TimeSpan duration, Func<double, double> ease, Action<double> apply, Action? done = null)
    {
        duration /= Motion.Rate;
        _running.RemoveAll(t => Equals(t.Key, key));
        if (!Motion.Enabled || duration <= TimeSpan.Zero)
        {
            apply(1);
            done?.Invoke();
            return;
        }

        apply(0);
        _running.Add(new Tween(key, Stopwatch.GetTimestamp(), duration, ease, apply, done));
        Schedule();
    }

    public void Cancel(object key) => _running.RemoveAll(t => Equals(t.Key, key));

    public void FinishAll()
    {
        var pending = _running.ToArray();
        _running.Clear();
        foreach (var tween in pending)
        {
            tween.Apply(1);
            tween.Done?.Invoke();
        }
    }

    private void Step()
    {
        _frame.AddRange(_running);
        foreach (var tween in _frame)
        {
            var t = !Motion.Enabled ? 1 : Math.Clamp(Stopwatch.GetElapsedTime(tween.Start).TotalMilliseconds / tween.Duration.TotalMilliseconds, 0, 1);
            tween.Apply(tween.Ease(t));
            if (t >= 1)
            {
                _running.Remove(tween);
                tween.Done?.Invoke();
            }
        }

        _frame.Clear();
        if (_running.Count == 0)
            _timer.Stop();
        else
            Schedule();
    }
}
