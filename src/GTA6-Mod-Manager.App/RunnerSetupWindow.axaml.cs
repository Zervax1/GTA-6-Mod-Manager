using Avalonia.Controls;
using Gta6ModManager.App.ViewModels;

namespace Gta6ModManager.App;

// The Add Runner dialogue (and first-start setup): a window around RunnerSetupView.
public partial class RunnerSetupWindow : Window
{
    private readonly RunnerSetupView _view;

    public RunnerSetupWindow() : this(new MainWindowViewModel())
    {
    }

    public RunnerSetupWindow(MainWindowViewModel vm, RunnerItemViewModel? existing = null, bool guided = false)
    {
        InitializeComponent();
        _view = new RunnerSetupView(vm, existing, guided);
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
