using System.Collections.ObjectModel;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Gta6ModManager.App.ViewModels;
using Gta6ModManager.Core.Services;

namespace Gta6ModManager.App;

// Lists a linked mod's releases so it can be moved to any version, older or newer.
public partial class SelectVersionWindow : Window
{
    private readonly List<ReleaseItemViewModel> _all = new();
    private readonly ObservableCollection<ReleaseItemViewModel> _visible = new();

    public SelectVersionWindow() : this("Mod", Array.Empty<GitHubReleaseInfo>(), null)
    {
    }

    public SelectVersionWindow(string modName, IReadOnlyList<GitHubReleaseInfo> releases, string? installedTag)
    {
        InitializeComponent();
        HeaderText.Text = $"Change version of {modName}";

        var latestStable = releases.FirstOrDefault(r => !r.IsPrerelease);
        foreach (var release in releases)
        {
            _all.Add(new ReleaseItemViewModel(
                release,
                string.Equals(release.Tag, installedTag, StringComparison.OrdinalIgnoreCase),
                ReferenceEquals(release, latestStable)));
        }

        // Pre-releases start hidden unless the installed version is one (or there is nothing else).
        PrereleaseBox.IsChecked = latestStable is null || _all.Any(r => r.IsInstalled && r.IsPrerelease);
        PrereleaseBox.IsVisible = _all.Any(r => r.IsPrerelease);
        ReleasesList.ItemsSource = _visible;
        Fill();
    }

    public GitHubReleaseInfo? Result { get; private set; }

    private void Fill()
    {
        var selected = ReleasesList.SelectedItem as ReleaseItemViewModel;
        _visible.Clear();
        foreach (var item in _all.Where(r => PrereleaseBox.IsChecked == true || !r.IsPrerelease))
            _visible.Add(item);

        ReleasesList.SelectedItem = selected is not null && _visible.Contains(selected)
            ? selected
            : _visible.FirstOrDefault(r => !r.IsInstalled) ?? _visible.FirstOrDefault();
    }

    private void OnPrereleaseChanged(object? sender, RoutedEventArgs e) => Fill();

    private void OnListDoubleTapped(object? sender, Avalonia.Input.TappedEventArgs e) => OnConfirmClick(sender, e);

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close(false);

    private void OnConfirmClick(object? sender, RoutedEventArgs e)
    {
        if (ReleasesList.SelectedItem is not ReleaseItemViewModel selected)
        {
            ShowError("Select a version.");
            return;
        }

        if (selected.HasNoAssets)
        {
            ShowError($"{selected.Tag} has no downloadable files attached.");
            return;
        }

        Result = selected.Release;
        Close(true);
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.IsVisible = true;
    }
}
