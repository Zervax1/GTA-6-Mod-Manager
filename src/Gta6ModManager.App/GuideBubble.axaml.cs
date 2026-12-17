using Avalonia.Controls;
using Avalonia.Media;

namespace Gta6ModManager.App;

// A setup-instructions bubble shown beside a form field in guided profile setup.
// The current step is highlighted; finished steps fade and show a tick.
public partial class GuideBubble : UserControl
{
    public GuideBubble()
    {
        InitializeComponent();
    }

    public string Step
    {
        get => StepText.Text ?? "";
        set => StepText.Text = value.ToUpperInvariant();
    }

    public string Title
    {
        get => TitleText.Text ?? "";
        set => TitleText.Text = value;
    }

    public string Body
    {
        get => BodyText.Text ?? "";
        set => BodyText.Text = value;
    }


    public void SetState(bool current, bool done)
    {
        var accent = this.FindResource("Accent") as IBrush;
        var border = this.FindResource("BorderBrushColor") as IBrush;
        Bubble.BorderBrush = current ? accent : border;
        Tail.Fill = current ? accent : border;
        DoneText.IsVisible = done && !current;
        Opacity = current ? 1 : done ? 0.55 : 0.8;
    }
}
