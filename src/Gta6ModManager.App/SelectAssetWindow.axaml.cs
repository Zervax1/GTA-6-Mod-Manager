using System.Collections.ObjectModel;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Gta6ModManager.App.ViewModels;
using Gta6ModManager.Core.Services;

namespace Gta6ModManager.App;

public partial class SelectAssetWindow : Window
{
    private readonly ObservableCollection<AssetItemViewModel> _assets = new();

    public SelectAssetWindow() : this(Array.Empty<GitHubReleaseAsset>())
    {
    }

    public SelectAssetWindow(IReadOnlyList<GitHubReleaseAsset> assets, string? subtitle = null)
    {
        InitializeComponent();

        var recommended = MainWindowViewModel.RecommendedAsset(assets);
        foreach (var asset in assets)
            _assets.Add(new AssetItemViewModel(asset, ReferenceEquals(asset, recommended)));

        AssetsList.ItemsSource = _assets;
        if (recommended is not null)
            AssetsList.SelectedItem = _assets.First(a => ReferenceEquals(a.Asset, recommended));

        if (!string.IsNullOrWhiteSpace(subtitle))
            SubtitleText.Text = subtitle;
    }

    public GitHubReleaseAsset? Result { get; private set; }

    private void OnCancelClick(object? sender, RoutedEventArgs e)
    {
        Close(false);
    }

    private void OnConfirmClick(object? sender, RoutedEventArgs e)
    {
        if (AssetsList.SelectedItem is not AssetItemViewModel selected)
        {
            ErrorText.Text = "Select an asset to download.";
            ErrorText.IsVisible = true;
            return;
        }

        Result = selected.Asset;
        Close(true);
    }
}
