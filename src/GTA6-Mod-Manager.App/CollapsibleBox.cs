using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;

namespace Gta6ModManager.App;

// A heading that opens and closes the content under it. Open by default. One template is shared by every box (built
// once per box from plain controls, no styles or animation), so it is cheap to put several on a page:
//   <local:CollapsibleBox Header="PROTON SETTINGS"> ...content... </local:CollapsibleBox>
public sealed class CollapsibleBox : ContentControl
{
    public static readonly StyledProperty<string?> HeaderProperty =
        AvaloniaProperty.Register<CollapsibleBox, string?>(nameof(Header));

    public static readonly StyledProperty<bool> IsExpandedProperty =
        AvaloniaProperty.Register<CollapsibleBox, bool>(nameof(IsExpanded), defaultValue: true);

    public string? Header
    {
        get => GetValue(HeaderProperty);
        set => SetValue(HeaderProperty, value);
    }

    public bool IsExpanded
    {
        get => GetValue(IsExpandedProperty);
        set => SetValue(IsExpandedProperty, value);
    }

    public CollapsibleBox()
    {
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        Template = new FuncControlTemplate<CollapsibleBox>(Build);
    }

    private static Control Build(CollapsibleBox box, INameScope scope)
    {
        var title = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        title.Classes.Add("section");
        title.Text = box.Header;

        var chevron = new PathIcon { Width = 14, Height = 14, HorizontalAlignment = HorizontalAlignment.Right };
        if (Application.Current?.TryFindResource("IconChevronDown", out var geometry) == true && geometry is Geometry g)
            chevron.Data = g;
        void ShowState() => chevron.RenderTransform = box.IsExpanded ? null : new RotateTransform(-90);

        // Arrow at the top left, then the heading.
        chevron.HorizontalAlignment = HorizontalAlignment.Left;
        var headerRow = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 8, Background = Brushes.Transparent };
        headerRow.Children.Add(chevron);
        Grid.SetColumn(title, 1);
        headerRow.Children.Add(title);

        var header = new Button
        { Classes = { "button" },
            Content = headerRow,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand)
        };
        header.Click += (_, _) => box.IsExpanded = !box.IsExpanded;

        var content = new ContentPresenter { Name = "PART_ContentPresenter", Margin = new Thickness(0, 10, 0, 0) };
        content.Content = box.Content;
        content.IsVisible = box.IsExpanded;
        ShowState();

        box.PropertyChanged += (_, e) =>
        {
            if (e.Property == IsExpandedProperty)
            {
                content.IsVisible = box.IsExpanded;
                ShowState();
            }
            else if (e.Property == HeaderProperty)
                title.Text = box.Header;
            else if (e.Property == ContentProperty)
                content.Content = box.Content;
        };

        var root = new StackPanel();
        root.Children.Add(header);
        root.Children.Add(content);
        var frame = new Border { Child = root };
        frame.Classes.Add("box-frame");
        return frame;
    }
}
