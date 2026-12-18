using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace Gta6ModManager.App;

public partial class MainWindow
{
    private readonly List<(string Name, Action Run)> _commands = new();
    private void WirePalette()
    {
        Query.TextChanged += (_, _) => SearchCommands();
        Choices.DoubleTapped += (_, _) => ExecuteChoice();
        Palette.PointerPressed += (_, e) => { if (e.Source == Palette) ClosePalette(); };
    }
    private void SearchCommands()
    {
        _commands.Clear();
        void Add(string name, Action run)
        {
            if (name.Contains(Query.Text ?? "", StringComparison.OrdinalIgnoreCase)) _commands.Add((name, run));
        }
        Add("My Mods", _vm.ShowMyMods);
        Add("Browse", async () => await _vm.ShowBrowseAsync());
        Add("Settings", ShowSettings);
        Add("Runners", _vm.ShowRunners);
        Add("Test animations", Demo);
        if (!_vm.IsBusy)
        {
            Add("Add mod", () => OnAddModClick(null, new()));
            Add("Check all updates", () => OnCheckAllUpdatesClick(null, new()));
            foreach (var p in _vm.Profiles) Add("Runner · " + p.Name, async () => await SelectRunnerAsync(p.Id));
        }
        foreach (var m in _vm.SearchableMods())
            Add("Mod · " + m.Name, () => _vm.FindMod(m.Name, m.Location));
        Choices.ItemsSource = _commands.Select(x => x.Name).ToList();
        Choices.SelectedIndex = _commands.Count > 0 ? 0 : -1;
    }
    private void ClosePalette()
    {
        if (Palette.IsVisible) UiAudio.Play(UiSound.Close);
        Palette.IsVisible = false;
        Pages.Effect = null;
        FocusManager?.ClearFocus();
    }
    private void ExecuteChoice()
    {
        var i = Choices.SelectedIndex;
        if (i < 0 || i >= _commands.Count) return;
        var action = _commands[i].Run;
        ClosePalette();
        action();
    }
    private bool PaletteKey(KeyEventArgs e)
    {
        if (e.Key == Key.K && e.KeyModifiers == KeyModifiers.Control && _glowReady)
        {
            if (Palette.IsVisible) ClosePalette();
            else
            {
                Query.Text = "";
                SearchCommands();
                Palette.IsVisible = true;
                UiAudio.Play(UiSound.Open);
                Pages.Effect = new BlurEffect { Radius = 5 };
                Query.Focus();
            }
        }
        else if (!Palette.IsVisible) return false;
        else if (e.Key == Key.Escape) ClosePalette();
        else if (e.Key == Key.Enter) ExecuteChoice();
        else if (e.Key is Key.Up or Key.Down && _commands.Count > 0)
        {
            Choices.SelectedIndex = Math.Clamp(Choices.SelectedIndex + (e.Key == Key.Up ? -1 : 1), 0, _commands.Count - 1);
            Choices.ScrollIntoView(Choices.SelectedIndex);
        }
        else return true;
        e.Handled = true;
        return true;
    }
}
