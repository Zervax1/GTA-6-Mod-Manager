using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Gta6ModManager.App.ViewModels;

namespace Gta6ModManager.App;

public partial class MainWindow : Window
{
    private readonly MainWindowViewModel _vm = new();

    public MainWindow()
    {
        InitializeComponent();
        DataContext = _vm;

        AddModsButton.Click += OnAddModsClick;
        EmptyAddModsButton.Click += OnAddModsClick;
        BrowseGameButton.Click += OnBrowseGameClick;

        Opened += async (_, _) => await _vm.InitializeAsync();
    }

    private async void OnBrowseGameClick(object? sender, RoutedEventArgs e)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Select GTA 6 game directory",
            AllowMultiple = false
        });

        var folder = folders.FirstOrDefault();
        var path = folder?.TryGetLocalPath();
        if (!string.IsNullOrWhiteSpace(path))
        {
            await _vm.SetGameDirectoryAsync(path);
        }
    }

    private async void OnAddModsClick(object? sender, RoutedEventArgs e)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Select mod files",
            AllowMultiple = true,
            FileTypeFilter = new[]
            {
                new FilePickerFileType("Supported mods") { Patterns = new[] { "*.asi", "*.dll", "*.lua", "*.cs", "*.js", "*.ts", "*.xml", "*.ini" } },
                new FilePickerFileType("ASI plugins") { Patterns = new[] { "*.asi" } },
                new FilePickerFileType("DLL mods") { Patterns = new[] { "*.dll" } },
                new FilePickerFileType("Script/config files") { Patterns = new[] { "*.lua", "*.cs", "*.js", "*.ts", "*.xml", "*.ini" } },
                new FilePickerFileType("All files") { Patterns = new[] { "*" } }
            }
        });

        var paths = files
            .Select(f => f.TryGetLocalPath())
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Cast<string>()
            .ToList();

        if (paths.Count > 0)
        {
            await _vm.AddModsAsync(paths);
        }
    }
}
