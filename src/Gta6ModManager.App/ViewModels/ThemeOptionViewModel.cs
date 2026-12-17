using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Gta6ModManager.App.ViewModels;

// A theme swatch in Settings: a small preview of the real window (gradient, card, accent buttons, text).
public sealed partial class ThemeOptionViewModel : ObservableObject
{
    public ThemeOptionViewModel(ThemeDefinition definition)
    {
        Id = definition.Id;
        Name = definition.Name;
        IsLight = definition.IsLight;
        WindowBrush = ThemeService.WindowBrush(definition);
        CardBrush = ThemeService.CardBrush(definition);
        AccentBrush = new SolidColorBrush(Color.Parse(definition.AccentColor));
        AltBrush = new SolidColorBrush(Color.Parse(definition.AccentAltColor));
        TextBrush = new SolidColorBrush(Color.Parse(definition.TextColor));
        MutedBrush = new SolidColorBrush(Color.Parse(definition.TextMutedColor));
    }

    public string Id { get; }
    public string Name { get; }
    public bool IsLight { get; }
    public IBrush WindowBrush { get; }
    public IBrush CardBrush { get; }
    public IBrush AccentBrush { get; }
    public IBrush AltBrush { get; }
    public IBrush TextBrush { get; }
    public IBrush MutedBrush { get; }

    [ObservableProperty]
    private bool _isSelected;
}
