using Avalonia;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Gta6ModManager.App;

// The "cards coming in" effect, as two switches that can be put on any panel or item list in XAML:
//   local:Entrance.Stagger="True"     the children fade in and slide up from the bottom, row by row, each time the panel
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
    private static DateTime _holdUntil;
    public static void HoldFor(TimeSpan time) => _holdUntil = DateTime.UtcNow + time;

    // Whatever has come in once never does again: switching back to a tab shows it as it is.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Control, object> Entered = new();

    private static readonly HashSet<string> EnteredKeys = new();

    private static readonly Tweener Tweener = new();
    private static readonly List<Control> Queue = new();
    private static bool _scheduled;

    private static readonly TimeSpan Duration = TimeSpan.FromMilliseconds(650);
    private static readonly TimeSpan RowGap = TimeSpan.FromMilliseconds(110);
    private const double Rise = 28;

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
    private static void BringIn(Control target)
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

        foreach (var child in children.OfType<Control>().Where(c => c.IsVisible).ToList())
            Add(child);
    }

    private static void OnContainerPrepared(object? sender, ContainerPreparedEventArgs e)
    {
        if (sender is Control { IsEffectivelyVisible: true } && e.Container is Control container)
            Add(container);
    }

    private static void Add(Control container)
    {
        if (!Motion.Enabled || Skip?.Invoke(container) == true || Queue.Contains(container) || Entered.TryGetValue(container, out _))
            return;

        Entered.Add(container, container);
        if (container.DataContext is IEntranceKey key && !EnteredKeys.Add(key.EntranceKey))
            return;

        container.Opacity = 0;   // hidden at once, so it never shows for a frame before its turn
        Queue.Add(container);
        if (_scheduled)
            return;

        _scheduled = true;
        Dispatcher.UIThread.Post(Run, DispatcherPriority.Loaded);
    }

    // Looks at the vertical position only: a page that is itself being swiped in from the side is still on screen.
    private static bool IsOnScreen(Control c)
    {
        if (c.GetVisualRoot() is not Visual root || c.TranslatePoint(default, root) is not { } at)
            return true;

        return at.Y < root.Bounds.Height && at.Y + c.Bounds.Height > 0;
    }

    private static void Run()
    {
        _scheduled = false;
        var batch = Queue.ToList();
        Queue.Clear();

        // Rows are told apart by where the items ended up after layout.
        // Measured from the top of the window, so items inside a box line up with the boxes around them.
        static double RowOf(Control c) =>
            Math.Round((c.TranslatePoint(default, c.GetVisualRoot() as Visual ?? c)?.Y ?? c.Bounds.Y) / 10) * 10;
        var rows = batch.Select(RowOf).Distinct().OrderBy(y => y).ToList();
        foreach (var container in batch)
        {
            // Only what can be seen is animated; anything below the fold is simply shown, so a long list costs no more
            // than a screenful.
            if (!IsOnScreen(container))
            {
                container.Opacity = 1;
                continue;
            }

            var delay = RowGap * Math.Min(rows.IndexOf(RowOf(container)), 12);
            var hold = _holdUntil - DateTime.UtcNow;
            if (hold > TimeSpan.Zero)
                delay += hold;
            var rise = new TranslateTransform(0, Rise);
            container.RenderTransform = rise;

            void Start() => Tweener.Run((container, "enter"), Duration, Tweener.EaseOf(new CubicEaseOut()),
                t =>
                {
                    rise.Y = Rise * (1 - t);
                    container.Opacity = t;
                },
                () =>
                {
                    container.Opacity = 1;
                    container.RenderTransform = null;
                });

            if (delay > TimeSpan.Zero)
                _ = Task.Delay(delay).ContinueWith(_ => Dispatcher.UIThread.Post(Start));
            else
                Start();
        }
    }
}
