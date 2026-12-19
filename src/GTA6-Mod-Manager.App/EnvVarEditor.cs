using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;

namespace Gta6ModManager.App;

// Environment variables in one box: a row per variable, a name field, a fixed "=", and a value field. Nothing wraps; a
// long value scrolls inside its field. A blank row is always kept at the end for the next variable. Text reads and writes
// the variables as KEY=VALUE lines, so the stored form stays plain text.
public sealed class EnvVarEditor : Border
{
    private const double NameWidth = 170;

    private readonly StackPanel _rows = new();

    public event EventHandler? Committed;

    public EnvVarEditor()
    {
        Classes.Add("env-box");
        MinHeight = 64;
        MaxHeight = 180;
        Child = new ScrollViewer { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, Content = _rows };
        AddRow(string.Empty, string.Empty);
    }

    public string Text
    {
        get => string.Join('\n', Rows().Where(r => Key(r).Trim().Length > 0).Select(r => Key(r).Trim() + "=" + Value(r)));
        set
        {
            _rows.Children.Clear();
            foreach (var line in (value ?? string.Empty).Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Trim().Length > 0))
            {
                var eq = line.IndexOf('=');
                AddRow(eq < 0 ? line : line[..eq], eq < 0 ? string.Empty : line[(eq + 1)..]);
            }
            AddRow(string.Empty, string.Empty);
        }
    }

    private IEnumerable<Grid> Rows() => _rows.Children.OfType<Grid>();
    private static string Key(Grid row) => ((TextBox)row.Children[0]).Text ?? string.Empty;
    private static string Value(Grid row) => ((TextBox)row.Children[2]).Text ?? string.Empty;
    private static bool IsBlank(Grid row) => Key(row).Length == 0 && Value(row).Length == 0;

    private void AddRow(string key, string value)
    {
        var name = new TextBox { Classes = { "input" }, Text = key, Width = NameWidth, Watermark = "NAME", AcceptsReturn = false, TextWrapping = Avalonia.Media.TextWrapping.NoWrap };
        var equals = new TextBlock { Text = "=", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0), IsHitTestVisible = false };
        equals.Classes.Add("subtle");
        var val = new TextBox { Classes = { "input" }, Text = value, Watermark = "value", AcceptsReturn = false, TextWrapping = Avalonia.Media.TextWrapping.NoWrap };
        foreach (var box in new[] { name, val })
        {
            box.TextChanged += (_, _) => EnsureTrailingBlank();
            box.LostFocus += (_, _) => OnRowLostFocus();
        }

        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*"), Margin = new Thickness(0, 0, 0, 6) };
        row.Children.Add(name);
        Grid.SetColumn(equals, 1);
        row.Children.Add(equals);
        Grid.SetColumn(val, 2);
        row.Children.Add(val);
        _rows.Children.Add(row);
    }

    private void EnsureTrailingBlank()
    {
        if (_rows.Children.Count == 0 || !IsBlank((Grid)_rows.Children[^1]))
            AddRow(string.Empty, string.Empty);
    }

    // Blank rows in the middle go once the pointer has left them, and the change is reported.
    private void OnRowLostFocus()
    {
        Dispatcher.UIThread.Post(() =>
        {
            foreach (var row in Rows().SkipLast(1).Where(r => IsBlank(r) && !r.IsKeyboardFocusWithin).ToList())
                _rows.Children.Remove(row);
            Committed?.Invoke(this, EventArgs.Empty);
        }, DispatcherPriority.Background);
    }
}
