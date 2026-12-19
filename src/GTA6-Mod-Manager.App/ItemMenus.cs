using Avalonia.Controls;
using Gta6ModManager.Core.Models;
using Gta6ModManager.App.Services;
using Gta6ModManager.App.ViewModels;
using Gta6ModManager.Core.Infrastructure;

namespace Gta6ModManager.App;

public partial class MainWindow
{
    private void OnLocationMenu(object? sender, ContextRequestedEventArgs e)
    {
        if (sender is not Button { CommandParameter: string name } tab ||
            !Enum.TryParse<ModLocation>(name, out var location)) return;
        if (location == _vm.SelectedLocation)
        {
            OnLibraryMenu(tab, e);
            return;
        }

        var menu = new ActionMenu(tab);
        menu.Add($"Show {name}", () => _vm.SelectTabCommand.Execute(name));
        if (_vm.IsRunnerConfigured)
        {
            var path = _vm.FolderForTab(location);
            menu.Folder($"Open {name} folder", path);
            menu.Copy("Copy folder path", path);
        }
        menu.Show(e);
    }

    private async void OnMenuCheck(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (!_vm.IsBusy && sender is MenuItem { Tag: ModItemViewModel mod } && _vm.CheckModUpdateCommand.CanExecute(mod))
            await _vm.CheckModUpdateCommand.ExecuteAsync(mod);
    }

    private async void OnMenuVersions(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (!_vm.IsBusy && sender is MenuItem { Tag: ModItemViewModel mod })
            await ShowVersionsAsync(mod);
    }

    private async void OnMenuPin(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: ModItemViewModel mod } && _vm.TogglePinCommand.CanExecute(mod))
            await _vm.TogglePinCommand.ExecuteAsync(mod);
    }

    private void OnRunnerMenu(object? sender, ContextRequestedEventArgs e)
    {
        if (sender is not Control target) return;
        var runnerEntry = target.DataContext as RunnerItemViewModel ?? _vm.ActiveRunner;
        if (runnerEntry == null) return;
        var menu = new ActionMenu(target);
        if (!runnerEntry.IsActive)
            menu.Add("Select runner", async () => await SelectRunnerAsync(runnerEntry.Id), "IconArrowUp", !_vm.IsBusy);
        menu.Add("Runner settings…", () => OpenRunner(runnerEntry, false), "IconCog");
        menu.Add("Rename runner…", () => OpenRunner(runnerEntry, true), "IconPencil");
        menu.Folder("Open runner folder", runnerEntry.RunnerDirectory);
        menu.Copy("Copy runner path", runnerEntry.RunnerDirectory);
        if (runnerEntry.IsCustom)
        {
            menu.Separator();
            menu.Add("Delete runner…", async () => await DeleteRunnerAsync(runnerEntry), "IconDelete", !_vm.IsBusy, true);
        }
        menu.Show(e);
    }

    private void OpenRunner(RunnerItemViewModel runnerEntry, bool rename)
    {
        _vm.ShowRunners();
        if (!RunnerOptionsPanel.IsVisible || _panelRunnerId != runnerEntry.Id)
            ShowRunnerForm(new RunnerSetupView(_vm, runnerEntry), runnerEntry.Id);
        if (rename && RunnerSettingsHost.Content is RunnerSetupView form)
            Avalonia.Threading.Dispatcher.UIThread.Post(form.StartRename, Avalonia.Threading.DispatcherPriority.Loaded);
    }

    private void OnFileMenu(object? sender, ContextRequestedEventArgs e)
    {
        if (sender is not Control { DataContext: ModFileItemViewModel file } target) return;
        var menu = new ActionMenu(target);
        if (file.CanEdit) menu.Add("Edit configuration…", async () => await EditConfigAsync(file), "IconPencil");
        if (Path.IsPathFullyQualified(file.InstalledPath))
            menu.Folder("Open containing folder", Path.GetDirectoryName(file.InstalledPath));
        menu.Copy("Copy file name", Path.GetFileName(file.Name));
        menu.Copy("Copy install path", file.InstalledPath);
        menu.Show(e);
    }

    private void OnLibraryMenu(object? sender, ContextRequestedEventArgs e)
    {
        if (sender is not Control target || e.Handled) return;
        var menu = new ActionMenu(target);
        menu.Add("Add mod…", () => OnAddModClick(null, new()), "IconPlus", !_vm.IsBusy);
        menu.Add("Reload runner folders", () => _vm.RefreshCommand.Execute(null), "IconRefresh", !_vm.IsBusy);
        if (_vm.IsRunnerConfigured)
        {
            menu.Add("Open current folder", () => OnOpenCurrentFolderClick(null, new()), "IconFolderOpen");
            menu.Copy("Copy folder path", _vm.CurrentFolder);
        }
        if (_vm.CanToggleAll)
        {
            menu.Separator();
            menu.Add("Enable all in tab", () => _vm.EnableAllCommand.Execute(null), enabled: !_vm.IsBusy && _vm.AllModsEnabled != true);
            menu.Add("Disable all in tab", () => _vm.DisableAllCommand.Execute(null), enabled: !_vm.IsBusy && _vm.AllModsEnabled != false);
        }
        menu.Show(e);
    }

    private void OnStatusMenu(object? sender, ContextRequestedEventArgs e)
    {
        var menu = new ActionMenu(StatusBarGrid);
        menu.Copy("Copy status message", _vm.StatusMessage);
        menu.Copy("Copy app version", AppInstaller.Version);
        menu.Folder("Open logs folder", Log.Directory);
        menu.Show(e);
    }
}

public partial class InstallPreviewWindow
{
    private void OnInstallFileMenu(object? sender, ContextRequestedEventArgs e)
    {
        if (sender is not Control { DataContext: InstallFileItemViewModel item } target || item.IsRenaming) return;
        var menu = new ActionMenu(target);
        var rows = SelectedRows;
        if (!rows.Contains(item)) rows = [item];
        var include = rows.Any(row => row.IsChecked != true);
        var label = include ? "Include" : "Exclude";
        menu.Add(rows.Count > 1 ? $"{label} {rows.Count} selected" : label, () =>
        {
            foreach (var row in rows) row.SetChecked(include);
            UpdateSelectAllBox();
        });
        if (item.IsFolder)
            menu.Add(item.IsExpanded ? "Collapse folder" : "Expand folder", () => item.IsExpanded = !item.IsExpanded, "IconFolder");
        if (!item.IsDestinationRoot)
            menu.Add("Rename…", item.BeginRename, "IconPencil");
        menu.Copy("Copy name", item.DisplayName);
        if (!item.IsDestinationRoot) menu.Copy("Copy relative path", item.RelativePath);
        menu.Show(e);
    }
}

public partial class SelectVersionWindow
{
    private void OnReleaseMenu(object? sender, ContextRequestedEventArgs e)
    {
        if (sender is not Control { DataContext: ReleaseItemViewModel row } target) return;
        var menu = new ActionMenu(target);
        menu.Add("Choose files…", () => { ReleasesList.SelectedItem = row; OnConfirmClick(target, new()); }, "IconFile", !row.HasNoAssets);
        if (ShellOpen.IsWebUrl(row.Release.HtmlUrl))
        {
            menu.Add("Open release page", () => ShellOpen.WebUrl(row.Release.HtmlUrl), "IconOpenInNew");
            menu.Copy("Copy release link", row.Release.HtmlUrl);
        }
        menu.Copy("Copy version", row.Tag);
        menu.Show(e);
    }
}

public partial class SelectAssetWindow
{
    private void OnAssetMenu(object? sender, ContextRequestedEventArgs e)
    {
        if (sender is not Control { DataContext: AssetItemViewModel row } target) return;
        var menu = new ActionMenu(target);
        menu.Add("Download", () => { AssetsList.SelectedItem = row; OnConfirmClick(target, new()); }, "IconFile");
        menu.Copy("Copy file name", row.Name);
        menu.Copy("Copy download link", row.Asset.BrowserDownloadUrl);
        menu.Copy("Copy SHA-256", row.Asset.Sha256);
        menu.Show(e);
    }
}

public partial class SettingsWindow
{
    private void OnThemeMenu(object? sender, ContextRequestedEventArgs e)
    {
        if (sender is not Button { DataContext: ThemeOptionViewModel theme } target) return;
        EndThemePreview();
        var menu = new ActionMenu(target);
        var colors = ThemeCatalog.Get(theme.Id);
        menu.Add("Apply theme", () => OnThemeClick(target, new()), enabled: !theme.IsSelected);
        menu.Copy("Copy accent color", colors.AccentColor);
        menu.Copy("Copy background color", colors.BackgroundColor);
        menu.Add("Test animations", () => Host?.Demo(), "IconMagic");
        menu.Show(e);
    }

    private void OnStorageMenu(object? sender, ContextRequestedEventArgs e)
    {
        if (sender is not Control target) return;
        var (path, open) = target.Tag switch
        {
            "cache" => (AppCache.Root, (Action)(() => OnOpenCacheFolderClick(null, new()))),
            "logs" => (Log.Directory, () => OnOpenLogsClick(null, new())),
            _ => (AppData.Root, () => OnOpenDataFolderClick(null, new()))
        };
        var menu = new ActionMenu(target);
        menu.Add("Open folder", open, "IconFolderOpen");
        menu.Copy("Copy folder path", path);
        menu.Show(e);
    }
}
