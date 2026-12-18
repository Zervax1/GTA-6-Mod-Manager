using Avalonia.Controls;
using Gta6ModManager.App.ViewModels;

namespace Gta6ModManager.App;

// The Add Runner dialogue (and first-start setup): a window around ProfileSetupView.
public partial class ProfileSetupWindow : Window
{
    private readonly ProfileSetupView _view;

    public ProfileSetupWindow() : this(new MainWindowViewModel())
    {
    }

    public ProfileSetupWindow(MainWindowViewModel vm, ProfileItemViewModel? existing = null, bool guided = false)
    {
        InitializeComponent();
        _view = new ProfileSetupView(vm, existing, guided);
        if (_view.SuggestedTitle is { } title)
            Title = title;
        _view.Completed += saved => Close(saved);
        Content = _view;

        // The VISE installer runs in an external terminal, so recheck when the user comes back.
        Activated += (_, _) => _view.RefreshViseUi();
    }

    private void OnSetupKeyDown(object? sender, Avalonia.Input.KeyEventArgs e)
    {
        if (e.Key == Avalonia.Input.Key.Escape) Close(false);
    }
}
