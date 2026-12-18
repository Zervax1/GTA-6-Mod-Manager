using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Gta6ModManager.App.ViewModels;

namespace Gta6ModManager.App;

public partial class MainWindow
{
    private readonly DispatcherTimer _frames = new() { Interval = TimeSpan.FromMilliseconds(33) };
    private readonly TranslateTransform _drift = new();
    private readonly RotateTransform _sway = new();
    private Control? _hover;
    private double _lastTrail;
    private Rect Area(Control control) => new(control.TranslatePoint(default, Fx) ?? default, control.Bounds.Size);
    private static Rect At(Point p) => new(p, new Size(1, 1));

    private void StartEffects()
    {
        SettingsPage.BuildEffects();
        Sky.BackgroundLayer = true;
        Palm.RenderTransformOrigin = new RelativePoint(.5, 1, RelativeUnit.Relative);
        Palm.RenderTransform = new TransformGroup { Children = { _sway, _drift } };
        _frames.Tick += (_, _) =>
        {
            if (!IsVisible || WindowState == WindowState.Minimized) return;
            var dt = .033 * Motion.Rate;
            Fx.Tick(dt);
            var ambient = Motion.Enabled && Motion.Options.Background;
            if (ambient || _sway.Angle != 0 || _drift.X != 0)
            {
                Sky.Tick(dt);
                _sway.Angle = ambient ? 1.8 * Math.Sin(Sky.Time * .8) : 0;
                _drift.X = ambient && Motion.Options.Parallax && Sky.Mouse.X >= 0 ? (Sky.Mouse.X / Math.Max(1, Bounds.Width) - .5) * 26 : 0;
            }
            if (_hover != null && (!_hover.IsPointerOver || !Motion.Enabled || !Motion.Options.Cursor)) ResetHover();
        };
        void UpdateFrames()
        {
            if (IsVisible && WindowState != WindowState.Minimized) _frames.Start();
            else _frames.Stop();
        }
        PropertyChanged += (_, e) =>
        {
            if (e.Property == IsVisibleProperty || e.Property == WindowStateProperty) UpdateFrames();
        };
        UpdateFrames();
        Closed += (_, _) => _frames.Stop();
    }

    private void Trail(Control card)
    {
        if (!Motion.Particles || Fx.Time - _lastTrail < .07) return;
        _lastTrail = Fx.Time;
        Fx.Play("trail", Area(card), .24);
    }

    internal void Wave(Point? origin = null)
    {
        Fx.WaveOrigin = origin ?? (Fx.Mouse.X < 0 ? new Rect(Fx.Bounds.Size).Center : Fx.Mouse);
        // Reuse one animation key when moving between swatches.
        _tweener.Run(Fx, TimeSpan.FromMilliseconds(390), t => t, t =>
        {
            Fx.WaveProgress = t;
            Fx.InvalidateVisual();
        });
    }
    private void Notify(string message, bool error = false)
    {
        Fx.Toast = message;
        Fx.Error = error;
        Fx.ToastEnd = Fx.Time + 3;
        UiAudio.Play(error ? UiSound.Error : UiSound.Success);
    }
    internal void Demo()
    {
        if (!Motion.Enabled) { Notify("Enable Animations to see the preview"); return; }
        var target = At(new Point(Bounds.Width * .5, Bounds.Height * .48));
        Wave(target.Center);
        Fx.Play("scan", new Rect(Bounds.Size), .85, .15);
        Fx.Play("download", target, 1, .35);
        Fx.Play("on", new Rect(0, target.Y, Bounds.Width, 48), .55, .65);
        Fx.Play("burst", target, .8, 1.35);
        Fx.Play("check", target, 1, 1.35);
        Fx.Play("remove", new Rect(80, target.Y, Bounds.Width - 160, 32), .65, 2.15);
        // Effect delays run on the effects clock, which follows Animation speed.
        UiAudio.Play(UiSound.Scan, .15 / Motion.Rate);
        UiAudio.Play(UiSound.On, .65 / Motion.Rate);
        UiAudio.Play(UiSound.Installed, 1.35 / Motion.Rate);
        UiAudio.Play(UiSound.Remove, 2.15 / Motion.Rate);
        Notify(Motion.Particles ? "Effects preview" : "Preview · particles off");
    }

    private Rect? _installOrigin;

    private void WireEffects()
    {
        _vm.Activity += kind =>
        {
            if (kind == "update") UiAudio.Play(UiSound.Update);
            if (kind == "scan") UiAudio.Play(UiSound.Scan);
            if (kind == "installed") UiAudio.Play(UiSound.Installed);
            if (kind == "update") Dispatcher.UIThread.Post(() =>
            {
                foreach (var icon in ModItems.GetVisualDescendants().OfType<Button>().Where(x => x.IsEffectivelyVisible && x.Classes.Contains("update-icon")))
                {
                    Fx.Play("ring", Area(icon));
                    if (icon.Content is Control arrow) Bounce(arrow, 12);
                }
            }, DispatcherPriority.Loaded);
            if (kind == "scan") Fx.Play("scan", new Rect(18, 150, Bounds.Width - 36, Math.Max(1, Bounds.Height - 180)), 1.2);
            if (kind == "download") Fx.Download = true;
            if (kind == "installed")
            {
                var target = _installOrigin ?? Area(AddModButton);
                Fx.Play("burst", target, .9);
                Fx.Play("check", At(new Point(Bounds.Width / 2, Bounds.Height - 33)), .85);
            }
        };
        _vm.Notice += (message, kind) =>
        {
            if (kind is "success" or "error" && IsVisible) Notify(message, kind == "error");
        };
        _vm.RowEffect += (mod, kind) =>
        {
            var row = ModItems.GetVisualDescendants().OfType<Border>().FirstOrDefault(x => x.Classes.Contains("mod-row") && x.DataContext == mod);
            // On and off already sounded on the check box press. Bulk toggles would only stack.
            if (kind == "remove") UiAudio.Play(UiSound.Remove);
            if (row != null) Fx.Play(kind, Area(row), .62);
        };
        _vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == "IsBusy" && !_vm.IsBusy) { Fx.Download = false; Fx.InvalidateVisual(); }
            if (e.PropertyName == "ModsCount") Roll(ModsRoll, _vm.ModsCount);
            if (e.PropertyName == "PluginsCount") Roll(PluginsRoll, _vm.PluginsCount);
            if (e.PropertyName == "ScriptsCount") Roll(ScriptsRoll, _vm.ScriptsCount);
        };
        AddHandler(PointerMovedEvent, HoverEffects, RoutingStrategies.Tunnel);
        PointerExited += (_, _) => { ResetHover(); Sky.Mouse = Fx.Mouse = new(-500, -500); };
        AddHandler(PointerPressedEvent, PressEffects, RoutingStrategies.Tunnel);
        AddHandler(PointerWheelChangedEvent, (_, e) =>
        {
            if (e.Source is not Visual v || v.FindAncestorOfType<ScrollViewer>() is not { Content: Control c } s) return;
            if (s.ScrollBarMaximum.Y > 0 && (e.Delta.Y > 0 && s.Offset.Y <= 0 || e.Delta.Y < 0 && s.Offset.Y >= s.ScrollBarMaximum.Y))
                Bounce(c, Math.Sign(e.Delta.Y) * 8);
        }, RoutingStrategies.Tunnel);
        WirePalette();
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, (_, e) =>
        {
            var drop = Zip(e) != null;
            if (drop && !Fx.Drop) UiAudio.Play(UiSound.Lift);
            Fx.Drop = drop;
            e.DragEffects = Fx.Drop ? DragDropEffects.Copy : DragDropEffects.None;
            Fx.InvalidateVisual();
            e.Handled = true;
        });
        AddHandler(DragDrop.DragLeaveEvent, (_, _) => { Fx.Drop = false; Fx.InvalidateVisual(); });
        AddHandler(DragDrop.DropEvent, async (_, e) =>
        {
            Fx.Drop = false;
            Fx.InvalidateVisual();
            e.Handled = true;
            if (Zip(e) is not { } path) return;
            UiAudio.Play(UiSound.Drop);
            try { await InstallLocalAsync([path]); }
            catch (Exception ex) { Notify(ex.Message, true); }
        });
    }
    private string? Zip(DragEventArgs e)
    {
        if (_vm.IsBusy || !_glowReady || Palette.IsVisible || _vm.ActiveProfile == null) return null;
        var files = e.DataTransfer.TryGetFiles()?.Take(2).ToArray();
        return files is [IStorageFile file] && file.TryGetLocalPath() is { } path &&
            path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ? path : null;
    }

    private void Roll(Grid grid, int count)
    {
        var before = grid.Tag is int value ? value : 0;
        grid.Tag = count;
        if (!_glowReady || !grid.IsEffectivelyVisible) return;
        // A mechanical counter: one tick per step (at most five), rising for up and falling for down.
        var steps = Math.Min(Math.Abs(count - before), 5);
        for (var i = 0; i < steps; i++)
            UiAudio.Play(UiSound.Count, i * .04 / Motion.Rate, Math.Pow(count > before ? 1.06 : .94, i));
        var current = (TextBlock)grid.Children[0];
        var old = (TextBlock)grid.Children[1];
        old.Text = before.ToString();
        old.IsVisible = true;
        var distance = Math.Sign(count - before) * grid.Bounds.Height;
        var incoming = new TranslateTransform(0, distance);
        var outgoing = new TranslateTransform();
        current.RenderTransform = incoming;
        old.RenderTransform = outgoing;
        _tweener.Run(grid, TimeSpan.FromMilliseconds(240), t => 1 - Math.Pow(1 - t, 3),
            t => { incoming.Y = distance * (1 - t); outgoing.Y = -distance * t; },
            () => old.IsVisible = false);
    }

    private void Bounce(Control c, double amount)
    {
        if (!Motion.Enabled || c.RenderTransform != null) return;
        var move = new TranslateTransform();
        c.RenderTransform = move;
        _tweener.Run(move, TimeSpan.FromMilliseconds(260), t => t,
            t => move.Y = amount * Math.Sin(t * Math.PI * 2) * (1 - t), () => { if (c.RenderTransform == move) c.RenderTransform = null; });
    }
    private void PressEffects(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || e.Source is not Visual v) return;
        var button = v as Button ?? v.FindAncestorOfType<Button>();
        var box = v as CheckBox ?? v.FindAncestorOfType<CheckBox>();
        if (button == null && box == null) return;
        if (box != null) UiAudio.Play(box.IsChecked == true ? UiSound.Off : UiSound.On);
        else if (button?.Command == _vm.TogglePinCommand) UiAudio.Play(UiSound.Snap);
        else UiAudio.Play(UiSound.Tick);
        if (box != null)
        {
            Bounce(box, 6);
            Fx.Play("check", At(e.GetPosition(this)), .28);
            if (box != AllModsBox && box.DataContext is not ModItemViewModel)
                Fx.Play("trail", At(e.GetPosition(this)), .28);
        }
        if (button?.Command == _vm.TogglePinCommand && button.Content is Control icon) Bounce(icon, -12);
        if (button == null) return;
        foreach (var name in new[] { "nav-tab", "tab" })
        {
            if (!button.Classes.Contains(name)) continue;
            var old = this.GetVisualDescendants().OfType<Button>().FirstOrDefault(x => x.Classes.Contains(name) && x.Classes.Contains("selected"));
            if (old == null) continue;
            var r = Area(button);
            var start = Area(old).Center.X;
            if (old != button) UiAudio.Play(start < r.Center.X ? UiSound.Whoosh : UiSound.WhooshBack);
            Fx.Play(start < r.Center.X ? "tab" : "back", new Rect(Math.Min(start, r.Center.X), r.Bottom - 3, Math.Abs(r.Center.X - start), 1), .32);
        }
    }
    private void ResetHover()
    {
        if (_hover is { } old && old.RenderTransform is TranslateTransform move)
        {
            var x = move.X;
            var y = move.Y;
            _tweener.Run(move, TimeSpan.FromMilliseconds(150), t => t,
                t => { move.X = x * (1 - t); move.Y = y * (1 - t); },
                () => { if (old.RenderTransform == move) old.RenderTransform = null; });
        }
        else if (_hover?.RenderTransform is Rotate3DTransform) _hover.RenderTransform = null;
        _hover = null;
        Fx.Highlight = default;
        Fx.InvalidateVisual();
    }
    private void HoverEffects(object? sender, PointerEventArgs e)
    {
        if (!Motion.Enabled || e.Source is not Visual v) return;
        Sky.Mouse = Fx.Mouse = e.GetPosition(this);
        if (!Motion.Options.Cursor) return;
        var c = v.GetSelfAndVisualAncestors().OfType<Control>().FirstOrDefault(x => x is Button || x.Classes.Contains("runner-card") || x.Classes.Contains("mod-row"));
        if (c != _hover) ResetHover();
        // The Fluent checkbox highlights its own square. Its hit area also includes padding and the label.
        if (c is CheckBox) return;
        if (c is not null && (c.Classes.Contains("nav-tab") || c.Classes.Contains("tab"))) return;
        if (c == null || c.Bounds.Width < 1 || c.Bounds.Height < 1) return;
        Fx.Highlight = Area(c);
        Fx.InvalidateVisual();
        if (c.Classes.Contains("theme") || c.Classes.Contains("mod-row") || c.RenderTransform != null && c != _hover) return;
        _hover = c;
        var x = (Fx.Mouse.X - Fx.Highlight.Center.X) / c.Bounds.Width;
        var y = (Fx.Mouse.Y - Fx.Highlight.Center.Y) / c.Bounds.Height;
        var card = c.Classes.Contains("runner-card") || c.Classes.Contains("catalog-card");
        c.RenderTransform = card
            ? new Rotate3DTransform { AngleX = -y * 9, AngleY = x * 9, Depth = 900 }
            : new TranslateTransform(x * 4, y * 4);
    }
}
