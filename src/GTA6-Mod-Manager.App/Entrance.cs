using Avalonia;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Gta6ModManager.App;

// The "cards coming in" effect, as two switches that can be put on any panel or item list in XAML:
//   local:Entrance.Stagger="True"     the children fade in and slide up from the bottom, row by row, the first time the panel
//                                     becomes visible (a tab being opened, a form being shown)
//   local:Entrance.StaggerNew="True"  (item lists) items that are added later come in the same way
// Everything shares one queue and one timer, so adding the effect to another panel costs nothing but the attribute.
// An item whose list is rebuilt now and then (the mod list is cleared and refilled on every refresh) names itself, so an
// item that was already shown is not brought in again just because its row was recreated.
public interface IEntranceKey
{
    string EntranceKey { get; }
}

public static class Entrance
{
    public static readonly AttachedProperty<bool> StaggerProperty =
        AvaloniaProperty.RegisterAttached<Control, Control, bool>("Stagger");

    public static readonly AttachedProperty<bool> StaggerNewProperty =
        AvaloniaProperty.RegisterAttached<Control, Control, bool>("StaggerNew");

    public static bool GetStagger(Control c) => c.GetValue(StaggerProperty);
    public static void SetStagger(Control c, bool value) => c.SetValue(StaggerProperty, value);
    public static bool GetStaggerNew(Control c) => c.GetValue(StaggerNewProperty);
    public static void SetStaggerNew(Control c, bool value) => c.SetValue(StaggerNewProperty, value);

    // Lets the app keep an item out of the effect (a card that has its own entrance).
    public static Func<Control, bool>? Skip { get; set; }

    // While a page is swiping in, its items wait for the swipe to finish before they begin to come in.
    // Replacing an interrupted tween reuses its key, so only its final completion releases the queue.
    private static readonly HashSet<Control> Swipes = new();

    public static void BeginSwipe(Control target)
    {
        Swipes.Add(target);
        Tweener.FinishAll();
    }

    public static void EndSwipe(Control target)
    {
        Swipes.Remove(target);
        Schedule();
    }

    // Remember controls across tab switches and item IDs across list rebuilds.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Control, object> Entered = new();

    private static readonly HashSet<string> EnteredKeys = new();

    private static readonly Tweener Tweener = new();
    private static readonly Dictionary<Control, string?> Queue = new();
    private static bool _scheduled;

    private static readonly TimeSpan Duration = TimeSpan.FromMilliseconds(360);
    private static readonly TimeSpan RowGap = TimeSpan.FromMilliseconds(95);
    private const double Rise = 16;

    static Entrance()
    {
        StaggerProperty.Changed.AddClassHandler<Control>((c, e) =>
        {
            c.AttachedToVisualTree -= OnAttached;
            c.DetachedFromVisualTree -= OnDetached;
            Unwatch(c);
            if (e.NewValue is not true)
                return;

            c.AttachedToVisualTree += OnAttached;
            c.DetachedFromVisualTree += OnDetached;
            if (c.IsAttachedToVisualTree())
                Watch(c);
        });

        StaggerNewProperty.Changed.AddClassHandler<ItemsControl>((c, e) =>
        {
            c.ContainerPrepared -= OnContainerPrepared;
            if (e.NewValue is true)
                c.ContainerPrepared += OnContainerPrepared;
        });
    }

    // A control has no "became visible" event of its own, so the control and every control above it are watched for their
    // IsVisible changing (a tab being shown, a panel opening). Dropped again when the control leaves the window.
    private sealed class Watcher
    {
        public readonly List<(Visual Owner, EventHandler<AvaloniaPropertyChangedEventArgs> Handler)> Hooks = new();
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Control, Watcher> Watchers = new();

    private static void OnAttached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (sender is Control c)
            Watch(c);
    }

    private static void OnDetached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (sender is Control c)
            Unwatch(c);
    }

    private static void Watch(Control target)
    {
        Unwatch(target);
        var watcher = new Watcher();
        Watchers.Add(target, watcher);

        void OnChanged(object? s, AvaloniaPropertyChangedEventArgs e)
        {
            if (e.Property == Visual.IsVisibleProperty && e.NewValue is true && target.IsEffectivelyVisible)
                Dispatcher.UIThread.Post(() => BringIn(target));
        }

        foreach (var owner in target.GetVisualAncestors().Prepend(target))
        {
            owner.PropertyChanged += OnChanged;
            watcher.Hooks.Add((owner, OnChanged));
        }

        // Attached while already on screen (a form that was just opened).
        if (target.IsEffectivelyVisible)
            Dispatcher.UIThread.Post(() => BringIn(target));
    }

    private static void Unwatch(Control target)
    {
        if (!Watchers.TryGetValue(target, out var watcher))
            return;

        foreach (var (owner, handler) in watcher.Hooks)
            owner.PropertyChanged -= handler;
        Watchers.Remove(target);
    }

    // Brings in whatever the panel holds right now.
    internal static void BringIn(Control target)
    {
        if (!target.IsEffectivelyVisible)
            return;

        var children = target switch
        {
            ItemsControl items => items.ItemsPanelRoot?.Children,
            Panel panel => panel.Children,
            _ => null
        };
        if (children is null)
            return;

        foreach (var child in children)
            if (child.IsVisible)
                Add(child, target is ItemsControl);
    }

    private static void OnContainerPrepared(object? sender, ContainerPreparedEventArgs e)
    {
        if (sender is Control { IsEffectivelyVisible: true } && e.Container is Control container)
            Add(container, true);
    }

    private static void Add(Control container, bool item)
    {
        if (!Motion.Enabled || container.Classes.Contains("static-icon") || container.RenderTransform != null || (item && Skip?.Invoke(container) == true) || Entered.TryGetValue(container, out _))
            return;

        var key = item ? (container.DataContext as IEntranceKey)?.EntranceKey : null;
        if ((key != null && EnteredKeys.Contains(key)) || !Queue.TryAdd(container, key))
            return;

        container.Opacity = 0;
        Schedule();
    }

    private static void Schedule()
    {
        if (_scheduled || Swipes.Count != 0 || Queue.Count == 0)
            return;

        _scheduled = true;
        Dispatcher.UIThread.Post(Run, DispatcherPriority.Loaded);
    }

    private static void Run()
    {
        _scheduled = false;
        if (Swipes.Count != 0)
            return;

        var visible = new List<(Control Child, double Y)>();
        foreach (var (child, key) in Queue)
        {
            if (Motion.Enabled && child.IsEffectivelyVisible && child.RenderTransform == null &&
                child.GetVisualRoot() is Visual root && child.TranslatePoint(default, root) is { } at &&
                child.Bounds.Height > 0 && at.Y < root.Bounds.Height && at.Y + child.Bounds.Height > 0 &&
                (key == null || EnteredKeys.Add(key)))
            {
                // Refresh can replace a prepared mod row before its first frame.
                // Only the live, laid-out row consumes its one entrance.
                Entered.GetOrCreateValue(child);
                visible.Add((child, at.Y));
            }
            else
                child.Opacity = 1;
        }
        Queue.Clear();
        visible.Sort((a, b) => a.Y.CompareTo(b.Y));

        if (visible.Count == 0)
            return;

        // Measure before applying transforms. Each row shares a clock, including rows past the sixth.
        var rows = new List<List<Control>>();
        double lastY = double.NegativeInfinity;
        foreach (var (container, y) in visible)
        {
            if (y > lastY + 10)
            {
                rows.Add(new List<Control>());
                lastY = y;
            }
            rows[^1].Add(container);
        }

        var ease = new CubicEaseOut();
        // Keep each row distinct without making tall lists wait seconds to appear.
        var gap = Math.Min(RowGap.TotalMilliseconds, 380.0 / Math.Max(1, rows.Count - 1));
        var total = Duration.TotalMilliseconds + gap * (rows.Count - 1);
        var offsets = rows.Select(_ => new TranslateTransform(0, Rise)).ToArray();
        for (int i = 0; i < rows.Count; i++)
            foreach (var child in rows[i])
                child.RenderTransform = offsets[i];

        int firstActive = 0;
        Tweener.Run(rows, TimeSpan.FromMilliseconds(total), t => t, t =>
        {
            var elapsed = total * t;
            for (int i = firstActive; i < rows.Count; i++)
            {
                var age = elapsed - i * gap;
                if (age < 0)
                    break;
                var progress = t == 1 ? 1 : Math.Min(1, age / Duration.TotalMilliseconds);
                if (progress >= 1)
                    firstActive = i + 1;
                offsets[i].Y = Rise * (1 - ease.Ease(progress));
                foreach (var child in rows[i])
                {
                    if (child.RenderTransform != offsets[i])
                        continue;
                    child.Opacity = Math.Min(1, progress * 1.6);
                    if (progress >= 1)
                        child.RenderTransform = null;
                }
            }
        });
    }
}
