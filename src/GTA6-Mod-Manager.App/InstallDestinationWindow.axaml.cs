using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Gta6ModManager.App.ViewModels;
using Gta6ModManager.Core.Models;

namespace Gta6ModManager.App;

public partial class InstallDestinationWindow : Window
{
    private static readonly IReadOnlyList<InstallDestinationOption> DestinationOptions = new[]
    {
        new InstallDestinationOption(ModLocation.Mods, "Mods"),
        new InstallDestinationOption(ModLocation.Plugins, "Plugins"),
        new InstallDestinationOption(ModLocation.Scripts, "Scripts")
    };

    private readonly InstallRequest _request;
    private readonly IReadOnlyList<InstallDestinationItemViewModel> _roots;

    public InstallDestinationWindow() : this(new InstallRequest(string.Empty, ModLocation.Mods, Array.Empty<InstallSelection>()))
    {
    }

    public InstallDestinationWindow(InstallRequest request)
    {
        InitializeComponent();
        _request = request;
        _roots = InstallDestinationItemViewModel.BuildTree(request.Files, DestinationOptions);
        FilesTree.ItemsSource = _roots;
    }

    public InstallRequest? Result { get; private set; }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close(false);

    // Rename: double-click the name, or F2 on the selected row. Enter keeps the new name, Esc cancels.
    private void OnNameDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (sender is Control { DataContext: InstallDestinationItemViewModel item })
            item.BeginRename();
    }

    private void OnTreeKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.F2 && e.Source is not TextBox && FilesTree.SelectedItem is InstallDestinationItemViewModel item)
        {
            item.BeginRename();
            e.Handled = true;
        }
    }

    private void OnRenameBoxAttached(object? sender, Avalonia.VisualTreeAttachmentEventArgs e)
    {
        if (sender is TextBox box)
        {
            box.PropertyChanged += (_, args) =>
            {
                if (args.Property == IsVisibleProperty && box.IsVisible)
                {
                    box.Focus();
                    Services.RenameSelection.SelectName(box, box.DataContext is ViewModels.InstallDestinationItemViewModel { IsFolder: true });
                }
            };
        }
    }

    private void OnRenameKeyDown(object? sender, KeyEventArgs e)
    {
        if (sender is not TextBox { DataContext: InstallDestinationItemViewModel item })
            return;

        if (e.Key == Key.Enter)
        {
            CommitRename(item);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            item.CancelRename();
            e.Handled = true;
        }
    }

    private void OnRenameLostFocus(object? sender, RoutedEventArgs e)
    {
        if (sender is TextBox { DataContext: InstallDestinationItemViewModel { IsRenaming: true } item })
            CommitRename(item);
    }

    private bool CommitRename(InstallDestinationItemViewModel item)
    {
        var error = item.CommitRename();
        ErrorText.Text = error ?? string.Empty;
        ErrorText.IsVisible = error is not null;
        return error is null;
    }

    private void OnConfirmClick(object? sender, RoutedEventArgs e)
    {
        // A name still being edited counts.
        foreach (var editing in _roots.SelectMany(r => r.SelfAndDescendants).Where(r => r.IsRenaming).ToList())
        {
            if (!CommitRename(editing))
                return;
        }

        // Files keep the order they were picked in, with their (possibly renamed) paths.
        var byPath = _roots.SelectMany(r => r.Files).ToDictionary(f => f.Selection!, f => f);
        var items = _request.Files
            .Select(file => (Selection: file with { InstalledFileName = byPath[file].FullPath },
                             DestinationLocation: byPath[file].SelectedDestination!.Location))
            .ToList();

        var duplicate = items
            .GroupBy(item => (item.DestinationLocation, item.Selection.InstalledFileName), new DestinationPathComparer())
            .FirstOrDefault(group => group.Count() > 1);
        if (duplicate is not null)
        {
            ErrorText.Text = $"More than one file would install as '{duplicate.Key.InstalledFileName}' in {duplicate.Key.DestinationLocation}. Choose another folder or rename a file.";
            ErrorText.IsVisible = true;
            return;
        }

        var files = items.Select(item => item.Selection with { Location = item.DestinationLocation }).ToList();
        Result = _request with { Location = files[0].Location, Files = files };
        Close(true);
    }

    private sealed class DestinationPathComparer : IEqualityComparer<(ModLocation DestinationLocation, string InstalledFileName)>
    {
        public bool Equals((ModLocation DestinationLocation, string InstalledFileName) x,
            (ModLocation DestinationLocation, string InstalledFileName) y) =>
            x.DestinationLocation == y.DestinationLocation &&
            StringComparer.OrdinalIgnoreCase.Equals(x.InstalledFileName, y.InstalledFileName);

        public int GetHashCode((ModLocation DestinationLocation, string InstalledFileName) value) =>
            HashCode.Combine(value.DestinationLocation, StringComparer.OrdinalIgnoreCase.GetHashCode(value.InstalledFileName));
    }
}
