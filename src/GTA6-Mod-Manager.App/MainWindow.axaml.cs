using Gta6ModManager.App.Services;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Gta6ModManager.App.ViewModels;
using Gta6ModManager.Core.Models;
using Gta6ModManager.Core.Services;

namespace Gta6ModManager.App;

public partial class MainWindow : Window
{
    private readonly MainWindowViewModel _vm = new();

    public MainWindowViewModel ViewModel => _vm;
    private bool _hintedTray;

    private TextBox ActiveSearchBox => _vm.IsBrowsing ? BrowseSearchBox : LibrarySearchBox;

    private void OnWindowPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Source is TextBox)
            return;

        FocusManager?.ClearFocus();
    }

    private void OnWindowTextInput(object? sender, TextInputEventArgs e)
    {
        // Leave text fields, and plain spaces (they press the focused button), alone.
        if (e.Source is TextBox || string.IsNullOrWhiteSpace(e.Text) || e.Text.Any(char.IsControl))
            return;

        var box = ActiveSearchBox;
        if (!box.IsEffectivelyVisible)
            return;

        box.Text = (box.Text ?? string.Empty) + e.Text;
        box.Focus();
        box.CaretIndex = box.Text.Length;
        e.Handled = true;
    }

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        var box = ActiveSearchBox;
        if (e.Key != Key.Escape || string.IsNullOrEmpty(box.Text))
            return;

        // Esc clears the search, from the box or anywhere else in the window.
        if (e.Source == box || e.Source is not TextBox)
        {
            box.Text = string.Empty;
            FocusManager?.ClearFocus();
            e.Handled = true;
        }
    }

    private void OnMyModsTabClick(object? sender, RoutedEventArgs e) => _vm.ShowMyMods();

    private async void OnBrowseTabClick(object? sender, RoutedEventArgs e) => await _vm.ShowBrowseAsync();

    private void OnOpenCurrentFolderClick(object? sender, RoutedEventArgs e)
    {
        if (!_vm.IsRunnerConfigured)
        {
            _vm.StatusMessage = "Choose a runner folder in profile settings first.";
            return;
        }

        ShellOpen.Folder(_vm.EnsureSelectedTargetDirectory());
    }

    public MainWindow()
    {
        InitializeComponent();
        WindowPlacement.CenterOnPrimary(this);
        DataContext = _vm;
        SettingsPage.Initialize(_vm);

        AddModButton.Click += OnAddModClick;

        // Type to search: typing anywhere outside a text field goes into the visible search box.
        AddHandler(PointerPressedEvent, OnWindowPointerPressed, RoutingStrategies.Tunnel);
        AddHandler(TextInputEvent, OnWindowTextInput, RoutingStrategies.Tunnel);
        AddHandler(KeyDownEvent, OnWindowKeyDown, RoutingStrategies.Tunnel);
        _vm.GitHubLimitWarning += OnGitHubLimitWarning;
        _vm.ScriptFailed += OnScriptFailed;

        // Updating the app: the new installer replaces this copy once it has quit.
        _vm.AppUpdateStarting += () => (Avalonia.Application.Current as App)?.Quit();
        _vm.CanRestartQuietly = () => !IsVisible;

        Opened += async (_, _) =>
        {
            try
            {
                await _vm.InitializeAsync();
                // Windows can activate the window before the active profile has loaded.
                Activated += async (_, _) => await _vm.RecheckViseAsync();

                // First start: profile setup with guide bubbles. "Save" or "Skip for now" finishes it;
                // closing the window with × shows it again next start.
                // Later starts whose profile lost its runner folder go straight to its settings.
                if (_vm.NeedsFirstRunSetup)
                {
                    var result = await new ProfileSetupWindow(_vm, _vm.ActiveProfile, guided: true).ShowDialog<bool?>(this);
                    if (result is not null)
                        await _vm.MarkSetupCompletedAsync();
                }
                else if (!_vm.IsRunnerConfigured)
                    await new ProfileSetupWindow(_vm, _vm.ActiveProfile).ShowDialog<bool>(this);
            }
            catch (Exception ex)
            {
                _vm.ReportFatal(ex);
            }
        };

        Closing += OnClosing;
    }

    // Close to the tray when that setting is on; otherwise closing quits the app.
    private void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (App.IsQuitting)
            return;

        e.Cancel = true;
        if (_vm.CloseToTray)
        {
            Hide();
            if (!_hintedTray)
            {
                _hintedTray = true;
                _vm.StatusMessage = "Still running in the system tray. Use the tray icon (or launch the app again) to reopen it.";
            }
        }
        else
        {
            (Avalonia.Application.Current as App)?.Quit();
        }
    }

    public async void ShowBrowse() => await _vm.ShowBrowseAsync();

    // Hidden scripts (the VISE installer) show nothing while they run, so their output is shown here if they fail.
    private async void OnScriptFailed(string title, ScriptResult result)
    {
        var owner = OwnedWindows.LastOrDefault(w => w.IsVisible) ?? (Window)this;
        var tail = result.Tail();
        var message =
            (string.IsNullOrWhiteSpace(tail) ? "The script printed nothing." : $"Last lines of its output:\n\n{tail}") +
            (string.IsNullOrWhiteSpace(result.LogPath) ? string.Empty : $"\n\nFull log: {result.LogPath}");

        var dialog = new ConfirmWindow(title, message, string.IsNullOrWhiteSpace(result.LogPath) ? "OK" : "Open log", "Close");
        if (await dialog.ShowDialog<bool?>(owner) == true && !string.IsNullOrWhiteSpace(result.LogPath))
        {
            ShellOpen.TextFile(result.LogPath); // the path is shown in the dialog if this fails
        }
    }

    private async void OnGitHubLimitWarning(int calls)
    {
        if (!IsVisible)
            return;

        var dialog = new ConfirmWindow(
            "GitHub limit almost reached",
            $"This app has made {calls} GitHub API calls in the last hour. GitHub allows {GitHubRateTracker.HourlyLimit} per hour " +
            "without signing in, after which update checks and downloads fail until the hour resets.\n\n" +
            "Try to hold off on checking for updates for a while.",
            "OK",
            "Dismiss");
        await dialog.ShowDialog<bool?>(this);
    }

    // With more chips than fit, leave room under them so the scrollbar doesn't cover them.
    private void OnProfilesScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        var overflows = ProfilesScroller.Extent.Width > ProfilesScroller.Viewport.Width + 0.5;
        var margin = new Avalonia.Thickness(0, 0, 0, overflows ? 12 : 0);
        if (ProfileChips.Margin != margin)
            ProfileChips.Margin = margin;
    }

    // The mouse wheel scrolls the profile chips sideways when they don't all fit.
    private void OnProfilesWheel(object? sender, PointerWheelEventArgs e)
    {
        if (ProfilesScroller.Extent.Width <= ProfilesScroller.Viewport.Width || e.Delta.Y == 0)
            return;

        var x = ProfilesScroller.Offset.X - e.Delta.Y * 60;
        ProfilesScroller.Offset = new Avalonia.Vector(Math.Clamp(x, 0, ProfilesScroller.Extent.Width - ProfilesScroller.Viewport.Width), 0);
        e.Handled = true;
    }

    // The checkbox has already toggled: ticked enables every mod in the tab, anything else disables them.
    private async void OnAllModsClick(object? sender, RoutedEventArgs e)
    {
        if (AllModsBox.IsChecked == true)
            await _vm.EnableAllCommand.ExecuteAsync(null);
        else
            await _vm.DisableAllCommand.ExecuteAsync(null);
    }

    private async void OnProfileSelectClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.Tag is not string id)
            return;

        await _vm.SwitchProfileAsync(id);
    }

    private async void OnProfileDeleteClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.Tag is not string id)
            return;

        var profile = _vm.Profiles.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));
        if (profile is null)
            return;

        var confirm = new ConfirmWindow(
            "Delete profile",
            $"Delete '{profile.Name}' and its tracked mod list? Files in the runner folder will not be deleted.",
            "Delete Profile");

        if (!await confirm.ShowDialog<bool>(this))
            return;

        await _vm.DeleteProfileAsync(id);
    }

    private async void OnCreateProfileClick(object? sender, RoutedEventArgs e)
    {
        await new ProfileSetupWindow(_vm).ShowDialog<bool>(this);
    }

    private async void OnActiveProfileSettingsClick(object? sender, RoutedEventArgs e)
    {
        await new ProfileSetupWindow(_vm, _vm.ActiveProfile).ShowDialog<bool>(this);
    }

    private async void OnAddModClick(object? sender, RoutedEventArgs e)
    {
        var dialog = new AddModWindow(AddModDialogMode.Add);
        var accepted = await dialog.ShowDialog<bool>(this);
        if (!accepted || dialog.Result is null)
            return;

        var result = dialog.Result;
        if (result.LocalPaths.Count > 0)
        {
            await InstallLocalAsync(result.LocalPaths);
            return;
        }

        if (!string.IsNullOrWhiteSpace(result.RepoUrl))
            await InstallFromRepoAsync(result.RepoUrl, result.DisplayName);
    }

    private async Task InstallLocalAsync(IReadOnlyList<string> paths)
    {
        var (entries, tempDir) = _vm.PrepareLocalSources(paths);
        var keepTemp = false;
        try
        {
            var defaultName = paths.Count == 1
                ? MainWindowViewModel.StripArchiveExtension(Path.GetFileName(paths[0].TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)))
                : Path.GetFileNameWithoutExtension(paths[0]);
            if (File.Exists(paths[0]) && !MainWindowViewModel.IsArchive(paths[0]))
                defaultName = Path.GetFileNameWithoutExtension(paths[0]);

            switch (await OfferInstallerAsync(entries, isUpdate: false))
            {
                case null:
                    return;
                case { Length: > 0 } installer:
                    // The installer may still be using its files; the temp sweep removes them later.
                    keepTemp = true;
                    await _vm.RunModInstallerAsync(installer, defaultName, preview: null);
                    return;
            }

            var picker = new InstallFilesWindow(new InstallFilesOptions(
                entries,
                _vm.ActiveFileKind,
                ModLocation.Mods,
                _vm.IsViseCoreInstalled,
                defaultName,
                RepoUrl: null,
                IsUpdate: false));

            if (!await picker.ShowDialog<bool>(this) || picker.Result is null)
                return;

            var destinationDialog = new InstallDestinationWindow(picker.Result);
            if (await destinationDialog.ShowDialog<bool>(this) && destinationDialog.Result is not null)
                await _vm.AddLocalFilesAsync(destinationDialog.Result);
        }
        finally
        {
            if (!keepTemp)
                MainWindowViewModel.DiscardTemp(tempDir);
        }
    }

    private async Task InstallFromRepoAsync(string repoUrl, string? displayName)
    {
        // The VISE repo is the runner itself, not a mod: hand it to the VISE installer.
        if (MainWindowViewModel.IsViseUrl(repoUrl))
        {
            if (!_vm.IsRunnerConfigured)
                await new ProfileSetupWindow(_vm, _vm.ActiveProfile).ShowDialog<bool>(this);
            if (_vm.IsRunnerConfigured)
                await _vm.InstallViseCoreAsync();
            return;
        }

        var context = await _vm.FetchReleaseFromUrlAsync(repoUrl, displayName);
        if (context is not null)
            await ShowAssetAndInstallDialogsAsync(context);
    }

    private async void OnCatalogInstallClick(object? sender, RoutedEventArgs e)
    {
        // CanInstall hides the button for launchers; this keeps it that way whatever the UI does.
        if ((sender as Control)?.Tag is not CatalogModViewModel mod || !mod.CanInstall || mod.InstallSource is null)
            return;

        await InstallFromRepoAsync(mod.InstallSource, mod.Name);
    }

    private async void OnCatalogInstallVersionClick(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.Tag is not CatalogModViewModel mod || !mod.CanInstall || mod.InstallSource is null)
            return;

        // VISE is the runner, installed by its own installer: there is no version to pick.
        if (MainWindowViewModel.IsViseUrl(mod.InstallSource))
        {
            await InstallFromRepoAsync(mod.InstallSource, mod.Name);
            return;
        }

        if (await _vm.ListReleasesForUrlAsync(mod.InstallSource) is not { } found)
            return;

        var picker = new SelectVersionWindow(mod.Name, found.Releases, null);
        if (!await picker.ShowDialog<bool>(this) || picker.Result is null)
            return;

        await ShowAssetAndInstallDialogsAsync(
            new ReleaseSelectionContext(found.Owner, found.Repo, mod.Name, picker.Result, null, found.Host));
    }

    private async void OnBrowseProfileChanged(object? sender, SelectionChangedEventArgs e)
    {
        // The list is rebuilt on every refresh; only a pick of another profile switches.
        if (sender is not ComboBox { SelectedItem: ProfileItemViewModel profile } ||
            string.Equals(profile.Id, _vm.ActiveProfileId, StringComparison.OrdinalIgnoreCase))
            return;

        await _vm.SwitchProfileAsync(profile.Id);
    }

    private async void OnUpdateClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.Tag is not ModItemViewModel mod)
            return;

        var context = await _vm.FetchReleaseForModAsync(mod);
        if (context is not null)
            await ShowAssetAndInstallDialogsAsync(context);
    }

    // Every Check All asks first, showing what it costs against GitHub's hourly limit (one call per repository).
    private async void OnCheckAllUpdatesClick(object? sender, RoutedEventArgs e)
    {
        var repos = _vm.CountReposToCheck();
        if (repos == 0)
        {
            await _vm.CheckAllUpdatesAsync(); // reports "no linked mods"
            return;
        }

        var calls = _vm.CountApiCallsNeeded();
        var used = MainWindowViewModel.GitHubCallsThisHour;
        var after = used + calls;
        var cached = repos - calls;
        var message =
            $"This checks {repos} GitHub repo(s)" +
            (cached > 0 ? $"; {cached} were checked in the last {GitHubReleaseService.ApiCacheAge.TotalMinutes:0} minutes and come from the cache, so it uses {calls} API call(s)." : $", one API call each.") +
            $" {used} of GitHub's {GitHubRateTracker.HourlyLimit} hourly calls have been used, so this brings it to {after}.";
        if (after > GitHubRateTracker.HourlyLimit)
            message += "\n\nThat is over the limit: some checks will fail until the hour resets.";
        else if (after >= GitHubRateTracker.WarningThreshold)
            message += $"\n\nThat is past the {GitHubRateTracker.WarningThreshold}-call warning mark, leaving few calls for downloads this hour.";

        var confirm = new ConfirmWindow("Check all mods for updates?", message, "Check all", "Cancel");
        if (await confirm.ShowDialog<bool?>(this) == true)
            await _vm.CheckAllUpdatesAsync();
    }

    // The cog on a mod row: versions, update check, repository page, or linking a repository.
    private async void OnModOptionsClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: ModItemViewModel mod })
            return;

        var options = new ModOptionsWindow(mod);
        if (!await options.ShowDialog<bool>(this))
            return;

        switch (options.Choice)
        {
            case ModOption.Versions:
                await ShowVersionsAsync(mod);
                break;
            case ModOption.CheckForUpdate:
                await _vm.CheckModUpdateCommand.ExecuteAsync(mod);
                break;
            case ModOption.OpenRepository:
                _vm.OpenUrlCommand.Execute(mod.LatestReleaseUrl);
                break;
            case ModOption.LinkRepository:
                await LinkRepositoryAsync(mod);
                break;
        }
    }

    private async Task ShowVersionsAsync(ModItemViewModel mod)
    {
        var releases = await _vm.ListReleasesForModAsync(mod);
        if (releases is null)
            return;

        var picker = new SelectVersionWindow(mod.Name, releases, mod.DownloadedTag);
        if (!await picker.ShowDialog<bool>(this) || picker.Result is null)
            return;

        await ShowAssetAndInstallDialogsAsync(
            new ReleaseSelectionContext(mod.GitHubOwner!, mod.GitHubRepo!, mod.Name, picker.Result, mod.Id, mod.RepoHost));
    }

    private async Task ShowAssetAndInstallDialogsAsync(ReleaseSelectionContext context)
    {
        var assetDialog = new SelectAssetWindow(
            context.Release.Assets,
            context.TargetModId is null
                ? $"Choose an asset from the latest stable release of {context.Owner}/{context.Repo} ({context.Release.Tag})."
                : $"Choose the asset to install from {context.Owner}/{context.Repo} ({context.Release.Tag}).");

        if (!await assetDialog.ShowDialog<bool>(this) || assetDialog.Result is null)
            return;

        var preview = await _vm.DownloadSelectedAssetAsync(context, assetDialog.Result);
        if (preview is not null)
            await ShowInstallDialogAsync(preview);
    }

    // If the files include an installer for this OS, offers to run it.
    // Returns the installer to run, "" to choose files instead, or null if the user closed the prompt.
    // Updating an installed mod prefers its update script (update.sh, update.cmd) over the installer.
    private async Task<string?> OfferInstallerAsync(IReadOnlyList<string> entries, bool isUpdate)
    {
        var installer = isUpdate ? InstallerDetector.FindForUpdate(entries) : InstallerDetector.Find(entries);
        if (installer is null)
        {
            // Only an installer for the other OS (e.g. install.cmd on Linux): say so instead of staying silent.
            if (InstallerDetector.FindForOtherOsOnly(entries) is { } foreign)
            {
                var thisOs = InstallerDetector.OsName(OperatingSystem.IsWindows());
                var otherOs = InstallerDetector.OsName(!OperatingSystem.IsWindows());
                var notice = new ConfirmWindow(
                    "This mod can't be installed automatically",
                    $"It comes with {Path.GetFileName(foreign)}, an installer for {otherOs}, but has no installer for {thisOs}, " +
                    "so it can't be run here.\n\nYou can still choose the files to install yourself; the mod's README " +
                    "usually says which ones it needs.",
                    "Choose files",
                    "Cancel");
                return await notice.ShowDialog<bool?>(this) == true ? string.Empty : null;
            }

            return string.Empty;
        }

        var isUpdater = isUpdate && InstallerDetector.IsUpdateScript(installer);
        var prompt = new ConfirmWindow(
            isUpdater ? "This mod has an update script" : "This mod has an installer",
            $"It includes {Path.GetFileName(installer)}. Run it to {(isUpdater ? "update" : "install")} the mod automatically? It opens in a " +
            (OperatingSystem.IsWindows() ? "Command Prompt" : "terminal") + " window so you can follow along and answer any questions it asks.\n\n" +
            "Only run installers from mods you trust. Choose files instead to pick what gets installed yourself.",
            isUpdater ? "Run update" : "Run installer",
            "Choose files");
        return await prompt.ShowDialog<bool?>(this) switch
        {
            true => installer,
            false => string.Empty,
            null => null
        };
    }

    private async Task ShowInstallDialogAsync(DownloadPreview preview)
    {
        var keepTemp = false;
        try
        {
            switch (await OfferInstallerAsync(preview.Files, preview.TargetModId is not null))
            {
                case null:
                    return;
                case { Length: > 0 } installer:
                    // The installer may still be using its files; the temp sweep removes them later.
                    keepTemp = true;
                    await _vm.RunModInstallerAsync(installer, preview.DisplayName, preview);
                    return;
            }
            var dialog = new InstallFilesWindow(new InstallFilesOptions(
                preview.Files,
                _vm.ActiveFileKind,
                preview.TargetLocation ?? ModLocation.Mods,
                _vm.IsViseCoreInstalled,
                preview.DisplayName,
                GitHubReleaseParser.NormalizeRepositoryUrl(preview.Host, preview.Owner, preview.Repo),
                IsUpdate: preview.TargetModId is not null,
                InstallNotes: preview.InstallNotes));

            var accepted = await dialog.ShowDialog<bool>(this);
            if (accepted && dialog.Result is not null)
            {
                var destinationDialog = new InstallDestinationWindow(dialog.Result);
                if (await destinationDialog.ShowDialog<bool>(this) && destinationDialog.Result is not null)
                    await _vm.InstallDownloadedFilesAsync(preview, destinationDialog.Result);
            }
        }
        finally
        {
            if (!keepTemp)
                MainWindowViewModel.DiscardTemp(preview.TempDir);
        }
    }

    private async Task LinkRepositoryAsync(ModItemViewModel mod)
    {
        var dialog = new AddModWindow(AddModDialogMode.Link);
        var accepted = await dialog.ShowDialog<bool>(this);
        if (!accepted || dialog.Result is null || string.IsNullOrWhiteSpace(dialog.Result.RepoUrl))
            return;

        await _vm.LinkModToGitHubAsync(mod.Id, dialog.Result.RepoUrl, dialog.Result.DownloadedTag);
    }

    private void OnSettingsClick(object? sender, RoutedEventArgs e) => ShowSettings();

    private async void OnAppUpdateClick(object? sender, RoutedEventArgs e) => await _vm.UpdateAppAsync();

    private void OnModRowTapped(object? sender, Avalonia.Input.TappedEventArgs e)
    {
        if (sender is Control { DataContext: ModItemViewModel mod })
        {
            mod.IsExpanded = !mod.IsExpanded;
            e.Handled = true;
        }
    }

    // Also used by the tray menu.
    public void ShowSettings()
    {
        if (!IsVisible)
            Show();
        _vm.ShowSettings();
        SettingsPage.RefreshCacheSize();
        Activate();
    }
}
