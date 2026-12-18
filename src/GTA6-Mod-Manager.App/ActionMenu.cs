using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Threading;
using Gta6ModManager.App.Services;
using Gta6ModManager.Core.Infrastructure;

namespace Gta6ModManager.App;

// Build on request so actions always refer to the clicked item, including unselected list rows.
internal sealed class ActionMenu(Control target)
{
    private readonly ContextMenu _menu = new() { MinWidth = 196 };

    public void Add(string label, Action action, string? icon = null, bool enabled = true, bool danger = false)
    {
        var item = new MenuItem { Header = label, IsEnabled = enabled };
        if (icon != null && target.TryFindResource(icon, out var value) && value is Avalonia.Media.Geometry geometry)
            item.Icon = new PathIcon { Data = geometry, Width = 15, Height = 15 };
        if (danger && target.TryFindResource("ErrorText", out var error)) item.Foreground = error as Avalonia.Media.IBrush;
        // Let the popup relinquish focus before opening dialogs or starting inline edits.
        item.Click += (_, _) => Dispatcher.UIThread.Post(action);
        _menu.Items.Add(item);
    }

    public void Separator() => _menu.Items.Add(new Separator());

    public void Copy(string label, string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        Add(label, async () =>
        {
            if (TopLevel.GetTopLevel(target)?.Clipboard is not { } clipboard) return;
            try { await clipboard.SetTextAsync(text); }
            catch (Exception ex) { Log.Warn($"Clipboard unavailable: {ex.Message}"); }
        });
    }

    public void Folder(string label, string? path)
    {
        if (!string.IsNullOrWhiteSpace(path))
            Add(label, () => ShellOpen.Folder(path), "IconFolderOpen", Directory.Exists(path));
    }

    public void Show(ContextRequestedEventArgs e)
    {
        e.Handled = true;
        _menu.Placement = e.TryGetPosition(target, out _) ? PlacementMode.Pointer : PlacementMode.Bottom;
        _menu.Open(target);
    }
}
