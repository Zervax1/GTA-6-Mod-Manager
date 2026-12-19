using Gta6ModManager.Core.Infrastructure;
using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Gta6ModManager.App.Services;
using Gta6ModManager.Core.Models;
using Gta6ModManager.Core.Services;

namespace Gta6ModManager.App.ViewModels;

public sealed record DownloadPreview(
    string Owner,
    string Repo,
    string Tag,
    string AssetName,
    string DisplayName,
    IReadOnlyList<string> Files,
    string? TargetModId,
    ModLocation? TargetLocation,
    string? Host = null,
    string? TempDir = null,
    ReadmeInstallSection? InstallNotes = null)
{
    public string RepoLabel => RepoHosts.Label(Host, Owner, Repo);
    public string RepoKey => RepoHosts.Key(Host, Owner, Repo);
}

public sealed record ReleaseSelectionContext(
    string Owner,
    string Repo,
    string DisplayName,
    GitHubReleaseInfo Release,
    string? TargetModId,
    string? Host = null)
{
    public string RepoLabel => RepoHosts.Label(Host, Owner, Repo);
    public string RepoKey => RepoHosts.Key(Host, Owner, Repo);
}

public partial class MainWindowViewModel : ObservableObject
{
    private readonly ModManager _manager = new();
    private readonly GitHubReleaseService _gitHub = new();
    private readonly ReadmeService _readmes = new();
    private readonly ViseInstaller _viseInstaller;
    private readonly AppUpdater _appUpdater;
    private readonly Dictionary<string, GitHubReleaseInfo> _releaseCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _expandedModIds = new(StringComparer.OrdinalIgnoreCase);
    private bool _gitHubWarningShown;

    public ObservableCollection<ModItemViewModel> Mods { get; } = new();
    public ObservableCollection<RunnerItemViewModel> Runners { get; } = new();
    public ObservableCollection<ThemeOptionViewModel> Themes { get; } = new();
    public BrowseViewModel Browse { get; }

    [ObservableProperty]
    private string _runnerDirectory = "Not configured";

    [ObservableProperty]
    private string _installDirectory = "Not configured";

    [ObservableProperty]
    private string _currentFolder = "Not configured";

    [ObservableProperty]
    private string _activeRunnerName = "Default";

    // The active runner's version (v0.6.3), or empty when it can't be told.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasActiveRunnerVersion))]
    private string _activeRunnerVersion = string.Empty;

    public bool HasActiveRunnerVersion => ActiveRunnerVersion.Length > 0;

    public string? GetRunnerVersion(string runnerId) =>
        _manager.Config.Runners.FirstOrDefault(r => string.Equals(r.Id, runnerId, StringComparison.OrdinalIgnoreCase)) is { } runner
            ? RunnerVersion.Of(runner)
            : null;

    [ObservableProperty]
    private string _activeRunnerId = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowViseTabs))]
    private bool _isViseCoreInstalled;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCustomThemeSelected))]
    private string _theme = ThemeCatalog.DefaultId;

    public bool IsCustomThemeSelected => string.Equals(Theme, ThemeCatalog.CustomId, StringComparison.OrdinalIgnoreCase);

    [ObservableProperty]
    private bool _closeToTray = true;

    [ObservableProperty]
    private string _statusMessage = "Ready.";

    [ObservableProperty]
    private string _statusKind = "info";

    [ObservableProperty]
    private int _modsCount;

    [ObservableProperty]
    private int _pluginsCount;

    [ObservableProperty]
    private int _scriptsCount;

    [ObservableProperty]
    private int _modsWithUpdates;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsModsTab))]
    [NotifyPropertyChangedFor(nameof(IsPluginsTab))]
    [NotifyPropertyChangedFor(nameof(IsScriptsTab))]
    [NotifyPropertyChangedFor(nameof(EmptyTitle))]
    [NotifyPropertyChangedFor(nameof(EmptyText))]
    private ModLocation _selectedLocation = ModLocation.Mods;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLibraryVisible))]
    [NotifyPropertyChangedFor(nameof(IsSettingsVisible))]
    [NotifyPropertyChangedFor(nameof(IsMyModsVisible))]
    [NotifyPropertyChangedFor(nameof(LibraryOpacity))]
    [NotifyPropertyChangedFor(nameof(BrowseOpacity))]
    [NotifyPropertyChangedFor(nameof(SettingsOpacity))]
    [NotifyPropertyChangedFor(nameof(IsRunnersVisible))]
    [NotifyPropertyChangedFor(nameof(RunnersOpacity))]
    [NotifyPropertyChangedFor(nameof(IsLogsVisible))]
    private bool _isBrowsing;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLibraryVisible))]
    [NotifyPropertyChangedFor(nameof(IsSettingsVisible))]
    [NotifyPropertyChangedFor(nameof(IsMyModsVisible))]
    [NotifyPropertyChangedFor(nameof(LibraryOpacity))]
    [NotifyPropertyChangedFor(nameof(BrowseOpacity))]
    [NotifyPropertyChangedFor(nameof(SettingsOpacity))]
    [NotifyPropertyChangedFor(nameof(IsRunnersVisible))]
    [NotifyPropertyChangedFor(nameof(RunnersOpacity))]
    [NotifyPropertyChangedFor(nameof(IsLogsVisible))]
    private bool _isSettings;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLibraryVisible))]
    [NotifyPropertyChangedFor(nameof(IsSettingsVisible))]
    [NotifyPropertyChangedFor(nameof(IsMyModsVisible))]
    [NotifyPropertyChangedFor(nameof(IsRunnersVisible))]
    [NotifyPropertyChangedFor(nameof(LibraryOpacity))]
    [NotifyPropertyChangedFor(nameof(BrowseOpacity))]
    [NotifyPropertyChangedFor(nameof(SettingsOpacity))]
    [NotifyPropertyChangedFor(nameof(RunnersOpacity))]
    [NotifyPropertyChangedFor(nameof(IsLogsVisible))]
    private bool _isRunners;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLibraryVisible))]
    [NotifyPropertyChangedFor(nameof(IsMyModsVisible))]
    [NotifyPropertyChangedFor(nameof(IsRunnersVisible))]
    [NotifyPropertyChangedFor(nameof(IsLogsVisible))]
    [NotifyPropertyChangedFor(nameof(LibraryOpacity))]
    [NotifyPropertyChangedFor(nameof(RunnersOpacity))]
    private bool _isLogs;

    // The Logs tab: the manager's log and every runner session.
    // Made on first use, so the designer-only view models don't start its timer.
    public LogsViewModel Logs => _logs ??= new();
    private LogsViewModel? _logs;
    public bool IsLogsVisible => IsLogs && !IsBrowsing && !IsSettings;

    public MainWindowViewModel()
    {
        foreach (var definition in ThemeCatalog.Themes)
            Themes.Add(new ThemeOptionViewModel(definition));
        Themes.Add(new ThemeOptionViewModel(ThemeCatalog.Custom));

        _viseInstaller = new ViseInstaller(_gitHub);
        _appUpdater = new AppUpdater(_gitHub);
        Browse = new BrowseViewModel(() => _manager.Config.CatalogRefreshMinutes, repo => InstalledCatalogMod(repo) != null);

        GitHubRateTracker.Shared.CallRecorded += OnGitHubCallRecorded;
    }

    // Raised (on the UI thread) the first time the hourly GitHub API count reaches the warning threshold.
    public event Action<int>? GitHubLimitWarning;

    public void ReportFatal(Exception ex) => SetStatus($"Startup error: {ex.Message}", "error");
    public void ReportFileError(Exception ex) => SetStatus(ex.Message, "error");

    public string ConfigPath => _manager.ConfigPath;
    public string FolderForTab(ModLocation location) => _manager.TargetDirectoryDisplay(location);
    public string EnsureSelectedTargetDirectory() => _manager.GetTargetDirectory(SelectedLocation);
    public bool IsRunnerConfigured => _manager.IsRunnerConfigured;
    public ModFileKind ActiveFileKind => _manager.ActiveRunner.FileKind;

    public RunnerItemViewModel? ActiveRunner =>
        Runners.FirstOrDefault(p => string.Equals(p.Id, ActiveRunnerId, StringComparison.OrdinalIgnoreCase));

    // Plugins/Scripts tabs show with VISE, or whenever something has been installed there.
    public bool ShowViseTabs => IsViseCoreInstalled || PluginsCount > 0 || ScriptsCount > 0;
    public bool IsModsTab => SelectedLocation == ModLocation.Mods;
    public bool IsPluginsTab => SelectedLocation == ModLocation.Plugins;
    public bool IsScriptsTab => SelectedLocation == ModLocation.Scripts;
    public bool IsLibraryVisible => !IsBrowsing && !IsSettings && !IsRunners && !IsLogs;
    public bool IsRunnersVisible => IsRunners && !IsBrowsing && !IsSettings && !IsLogs;
    public double RunnersOpacity => IsRunnersVisible ? 1 : 0;

    // The runner that is selected: the one every tab shows and works on. Changing it anywhere (the chips on My Mods, the box on
    // Browse, a card on Runners) goes through SwitchRunnerAsync, and Refresh() then updates every tab from ActiveRunnerId.
    // The saved path of the runner's exe, by runner id (each runner keeps its own).
    public string GetRunnerExePath(string id) => _manager.GetRunner(id).RunnerExePath ?? string.Empty;


    public bool GetRunnerExeCustom(string id) => _manager.GetRunner(id).RunnerExeCustom;
    public bool GetUseLauncher(string id) => _manager.GetRunner(id).UseLauncher;

    // Known runners: start their launcher, or the game exe. The exe (and a Proton command still written for the old exe)
    // follows unless the user set their own.
    public async Task SetUseLauncherAsync(string id, bool useLauncher)
    {
        _manager.SetUseLauncher(id, useLauncher);
        await _manager.SaveAsync();
        SyncRunnerCards();
        NotifyActiveRunnerErrors();
    }

    public async Task SetRunnerExePathAsync(string id, string? path)
    {
        _manager.SetRunnerExePath(id, path);
        RememberCustomRunnerDefinition(id);
        await _manager.SaveAsync();
        SyncRunnerCards();
        NotifyActiveRunnerErrors();
    }

    // What the selected runner is missing (shown as a red exclamation by its name on My Mods and on its card).
    public string? ActiveRunnerErrorText => RunnerRequirements.ErrorText(_manager.ActiveRunner);
    public bool ActiveRunnerHasErrors => ActiveRunnerErrorText is not null;

    // Something outside the config changed whether Play can start (a file installed into the runner folder).
    public void RefreshPlayState() => NotifyActiveRunnerErrors();

    private void NotifyActiveRunnerErrors()
    {
        OnPropertyChanged(nameof(ActiveRunnerErrorText));
        OnPropertyChanged(nameof(ActiveRunnerHasErrors));
        OnPropertyChanged(nameof(PlayTip));
        OnPropertyChanged(nameof(PlayProblem));
        OnPropertyChanged(nameof(HasPlayProblem));
        OnPropertyChanged(nameof(CanPressPlay));
    }

    // Why the selected runner can't be played (a required setting missing, the exe gone...), or null. The Play button is
    // then greyed out with a red exclamation beside it that says why. A running game can always be stopped.
    public string? PlayProblem => IsGameRunning ? null : RunnerLauncher.Problem(_manager.ActiveRunner);
    public bool HasPlayProblem => PlayProblem is not null;
    public bool CanPressPlay => !IsStoppingGame && !HasPlayProblem;

    // The Play button: starts the selected runner (its exe on Windows, its Proton command on Linux). When the runner can't
    // be started the button stays clickable and says why, in its tooltip and in the status bar.
    public string PlayTip => IsGameRunning
        ? $"Stop {_manager.ActiveRunner.Name}"
        : RunnerLauncher.Problem(_manager.ActiveRunner) ?? $"Play {_manager.ActiveRunner.Name}";

    public string PlayLabel => IsGameRunning ? "STOP" : "PLAY";

    // Whether the selected runner's game is running (a session Play started, or its exe found among the processes):
    // the Play button then stops it.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PlayTip))]
    [NotifyPropertyChangedFor(nameof(PlayLabel))]
    [NotifyPropertyChangedFor(nameof(PlayProblem))]
    [NotifyPropertyChangedFor(nameof(HasPlayProblem))]
    [NotifyPropertyChangedFor(nameof(CanPressPlay))]
    private bool _isGameRunning;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanPressPlay))]
    private bool _isStoppingGame;

    private readonly DispatcherTimer _gameWatch = new() { Interval = TimeSpan.FromSeconds(2) };
    private bool _checkingGame;

    // Called once by the main window: looks every 2 seconds, and at once when a session starts or ends.
    public void StartGameWatch()
    {
        _gameWatch.Tick += (_, _) => CheckGameRunning();
        _gameWatch.Start();
        RunnerSessions.Started += _ => Dispatcher.UIThread.Post(CheckGameRunning);
        RunnerSessions.Ended += session => Dispatcher.UIThread.Post(() =>
        {
            CheckGameRunning();
            // A non-zero exit nobody asked for (closing the game normally, Alt+F4 included, exits with 0; Stop is marked).
            if (session.State != RunnerSessionState.Failed)
                return;
            var code = session.Info.ExitCode is { } c ? RunnerSessions.DescribeExitCode(c) : "unknown";
            SetStatus($"{session.Info.RunnerName} stopped with an error (exit code {code}). Its output is on the Logs tab.", "error");
            GameCrashed?.Invoke(session);
        });
        CheckGameRunning();
    }

    // Raised on the UI thread when a game ends with an error code it wasn't stopped with.
    public event Action<RunnerSession>? GameCrashed;

    // Looking through the processes is done off the UI thread.
    private async void CheckGameRunning()
    {
        if (_checkingGame)
            return;
        _checkingGame = true;
        try
        {
            var runnerEntry = _manager.ActiveRunner;
            var running = await Task.Run(() => RunnerProcesses.IsRunning(runnerEntry));
            if (ReferenceEquals(runnerEntry, _manager.ActiveRunner) && !IsStoppingGame)
                IsGameRunning = running;
            NotifyActiveRunnerErrors();
        }
        catch (Exception ex)
        {
            Log.Debug($"Could not check whether the game is running: {ex.Message}");
        }
        finally
        {
            _checkingGame = false;
        }
    }

    partial void OnActiveRunnerIdChanged(string value)
    {
        IsGameRunning = false;
        NotifyActiveRunnerErrors();
        CheckGameRunning();
    }

    // Asks the selected runner's game to close, and kills it if it hasn't after a few seconds.
    public async Task StopGameAsync()
    {
        var runnerEntry = _manager.ActiveRunner;
        IsStoppingGame = true;
        SetStatus($"Stopping {runnerEntry.Name}.", "info", toast: false);
        try
        {
            var killed = await RunnerProcesses.StopAsync(runnerEntry);
            SetStatus(killed > 0 ? $"{runnerEntry.Name} didn't close by itself, so it was ended." : $"{runnerEntry.Name} closed.", killed > 0 ? "warning" : "success");
        }
        catch (Exception ex)
        {
            SetStatus($"Could not stop {runnerEntry.Name}: {ex.Message}", "error");
        }
        finally
        {
            IsStoppingGame = false;
            CheckGameRunning();
        }
    }

    [RelayCommand]
    private void Play()
    {
        var runnerEntry = _manager.ActiveRunner;
        try
        {
            RunnerSessions.Start(runnerEntry);
            IsGameRunning = true;
            SetStatus($"Starting {runnerEntry.Name}. Its output is on the Logs tab.", "success");
        }
        catch (Exception ex)
        {
            SetStatus($"Could not start {runnerEntry.Name}: {ex.Message}", "error");
        }
    }

    // The Runners tab: one card per runner in the order they were made, then the "+" card. The cards are kept between
    // refreshes (only added, removed or replaced) so a new one can pop in and the "+" card can slide over.
    public ObservableCollection<object> RunnerCards { get; } = new();
    private readonly AddRunnerCardItem _addRunnerCard = new();

    // Set when a runner was just created, so its card plays the pop-in animation once.
    public string? LastCreatedRunnerId { get; set; }

    public void RefreshRunnerCardsPublic() => SyncRunnerCards();

    public RunnerDefinition? TryGetCatalogRunner(string cardId)
    {
        const string prefix = "catalog:";
        if (!cardId.StartsWith(prefix, StringComparison.Ordinal))
            return null;
        return RunnerCatalog.FindById(cardId[prefix.Length..]);
    }

    // A custom definition that only repeats a bundled runner (same game exe) would show as a second card, and one that
    // no runner uses and that has no repository is a stray card. Runners using such a definition move to the bundled one.
    private void CleanCustomDefinitions()
    {
        try
        {
            var bundled = RunnerCatalog.LoadAuthoritative();
            foreach (var custom in RunnerCatalog.LoadCustom())
            {
                var users = _manager.Config.Runners
                    .Where(r => string.Equals(r.CatalogId, custom.Id, StringComparison.OrdinalIgnoreCase)).ToList();
                var duplicate = bundled.FirstOrDefault(b => string.Equals(b.GameExe, custom.GameExe, StringComparison.OrdinalIgnoreCase));
                if (duplicate is not null)
                {
                    foreach (var user in users)
                        user.CatalogId = duplicate.Id;
                    RunnerCatalog.RemoveCustom(custom.Id);
                }
                else if (users.Count == 0 && !custom.HasRepo)
                    RunnerCatalog.RemoveCustom(custom.Id);
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"Could not clean the custom runner definitions: {ex.Message}");
        }
    }

    private void SyncRunnerCards()
    {
        CleanCustomDefinitions();
        // Give legacy/local installations their own persisted catalog identity.
        foreach (var runner in _manager.Config.Runners.Where(r => string.IsNullOrWhiteSpace(r.CatalogId)))
            RememberCustomRunnerDefinition(runner.Id);
        var definitions = RunnerCatalog.LoadAll();
        var wanted = new List<RunnerItemViewModel>();
        RunnerItemViewModel Card(ModRunner runnerEntry, RunnerDefinition? definition) =>
            new(runnerEntry.Id, runnerEntry.Name, runnerEntry.RunnerDirectory,
                runnerEntry.Platform, runnerEntry.FileKind,
                string.Equals(runnerEntry.Id, _manager.ActiveRunner.Id, StringComparison.OrdinalIgnoreCase),
                runnerEntry.IsCustom, RunnerRequirements.ErrorText(runnerEntry), isInstalled: true, definition: definition);

        // One card per runner: two installs of the same runner (two VODKA folders) are two cards. A catalog runner
        // that isn't installed yet gets one "Not installed" card.
        foreach (var definition in definitions)
        {
            var installed = _manager.Config.Runners
                .Where(r => string.Equals(r.CatalogId, definition.Id, StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (installed.Count == 0)
                wanted.Add(new RunnerItemViewModel("catalog:" + definition.Id, definition.Name, null,
                    RunnerPlatform.Windows, ModFileKind.Windows, isActive: false,
                    isCustom: false, errorText: null, isInstalled: false, definition: definition));
            else
                wanted.AddRange(installed.Select(r => Card(r, definition)));
        }

        // A runner with no definition (none could be made, e.g. no exe yet) still gets its card.
        foreach (var runnerEntry in _manager.Config.Runners.Where(r => wanted.All(w => w.Id != r.Id)))
            wanted.Add(Card(runnerEntry, null));

        for (var i = RunnerCards.Count - 1; i >= 0; i--)
            if (RunnerCards[i] is RunnerItemViewModel card && wanted.All(w => w.Id != card.Id))
                RunnerCards.RemoveAt(i);

        if (!RunnerCards.Contains(_addRunnerCard))
            RunnerCards.Add(_addRunnerCard);

        for (var i = 0; i < wanted.Count; i++)
        {
            var w = wanted[i];
            var at = -1;
            for (var k = 0; k < RunnerCards.Count; k++)
                if (RunnerCards[k] is RunnerItemViewModel c && c.Id == w.Id) { at = k; break; }

            if (at < 0)
                RunnerCards.Insert(i, w);
            else
            {
                // Replace the snapshot so JSON edits also refresh repository and installation metadata.
                RunnerCards[at] = w;
                if (at != i)
                    RunnerCards.Move(at, i);
            }
        }
    }

    public (string? ProtonPath, string? Command, string? Environment) GetProton(string id)
    {
        var p = _manager.Config.Runners.First(x => x.Id == id);
        return (p.ProtonPath, p.ProtonCommand, p.ProtonEnvironment);
    }

    public bool GetProtonDebugLog(string id) => _manager.GetRunner(id).ProtonDebugLog;

    public async Task SetProtonDebugLogAsync(string id, bool on)
    {
        _manager.SetProtonDebugLog(id, on);
        await _manager.SaveAsync();
    }

    public async Task SetProtonAsync(string id, string? protonPath, string? command, string? environment)
    {
        _manager.SetProton(id, protonPath, command, environment);
        await _manager.SaveAsync();
        SyncRunnerCards();
        NotifyActiveRunnerErrors();
    }
    public bool IsMyModsVisible => IsLibraryVisible;
    public bool IsSettingsVisible => IsSettings;
    public double LibraryOpacity => IsLibraryVisible ? 1 : 0;
    public double BrowseOpacity => IsBrowsing ? 1 : 0;
    public double SettingsOpacity => IsSettings ? 1 : 0;
    public bool HasNoMods => Mods.Count == 0;
    public bool HasMods => Mods.Count > 0;

    // Filters the installed list (name, repository, file names). Typing anywhere in the window lands here.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EmptyTitle))]
    [NotifyPropertyChangedFor(nameof(EmptyText))]
    [NotifyPropertyChangedFor(nameof(IsSearchingLibrary))]
    private string _librarySearchText = string.Empty;

    public bool IsSearchingLibrary => !string.IsNullOrWhiteSpace(LibrarySearchText);

    partial void OnLibrarySearchTextChanged(string value) => RebuildModList(_manager.ListMods());

    public string EmptyTitle => IsSearchingLibrary ? "No matches" : SelectedLocation switch
    {
        ModLocation.Plugins => "No VISE plugins yet",
        ModLocation.Scripts => "No VISE scripts yet",
        _ => "No mods yet"
    };

    public string EmptyText => IsSearchingLibrary ? $"Nothing in this tab matches \"{LibrarySearchText.Trim()}\". Press Esc to clear the search." : SelectedLocation switch
    {
        ModLocation.Plugins => "Plugins (.asi on Windows, .so on Linux) in the runner's plugins folder show up here.",
        ModLocation.Scripts => "Luau scripts (.luau) in the runner's scripts folder show up here.",
        _ => "Add a GitHub release, browse the catalogue, or import local files.\nEverything is tracked in one place."
    };

    public async Task InitializeAsync()
    {
        // Keep the download cache and leftover temp folders within their limits.
        _ = Task.Run(AppCache.Trim);
        await _manager.LoadAsync();
        RunCacheAutoClear(); // after the load: the age comes from the saved settings

        // Configs from before the setup chat existed: anyone with a runner folder is already set up.
        if (!_manager.Config.SetupCompleted && _manager.ListRunners().Any(p => !string.IsNullOrWhiteSpace(p.RunnerDirectory)))
        {
            _manager.Config.SetupCompleted = true;
            await _manager.SaveAsync();
        }

        ThemeCatalog.SetCustom(_manager.Config.CustomTheme);
        RefreshCustomThemeOption();
        Theme = ThemeCatalog.Normalize(_manager.Config.Theme);
        CloseToTray = _manager.Config.CloseToTray;
        AutoUpdate = _manager.Config.AutoUpdate;
        Motion.Enabled = _manager.Config.AnimationsEnabled;
        Motion.Options = _manager.Config.Effects ??= new();
        Motion.ParticlesEnabled = _manager.Config.ParticlesEnabled;
        ThemeService.Apply(Theme);
        RefreshThemeSelection();

        // Pick up anything dropped into mods/, plugins/ or scripts/ while the app was closed.
        if (SafeScan() > 0)
            await _manager.SaveAsync();

        Refresh();
        SetStatus(IsRunnerConfigured ? "Loaded mod library." : "Choose a game folder for this runner to get started.", "info");
        StartHourlyUpdateChecks();
        _ = CheckForAppUpdateAsync(manual: false, atStartup: true);
    }

    private int SafeScan()
    {
        try
        {
            return _manager.ScanAllRunners();
        }
        catch (Exception ex)
        {
            SetStatus($"Could not scan the runner folders: {ex.Message}", "error");
            return 0;
        }
    }

    // Called when the main window regains focus: VISE may have been installed or removed outside the app.
    public async Task RecheckViseAsync()
    {
        var installed = _manager.HasViseCore;
        if (installed == IsViseCoreInstalled)
            return;

        if (installed && SafeScan() > 0)
            await _manager.SaveAsync();
        Refresh();
    }

    public bool NeedsFirstRunSetup => !_manager.Config.SetupCompleted;

    public async Task MarkSetupCompletedAsync()
    {
        _manager.Config.SetupCompleted = true;
        await _manager.SaveAsync();
    }

    public async Task SetThemeAsync(string theme)
    {
        _manager.SetTheme(ThemeCatalog.Normalize(theme));
        Theme = ThemeCatalog.Normalize(_manager.Config.Theme);
        ThemeService.Apply(Theme);
        RefreshThemeSelection();
        await _manager.SaveAsync();

        SetStatus($"Theme set to {ThemeCatalog.Get(Theme).Name}.", "success");
    }

    // ---- Custom theme ----

    public CustomThemeColors CustomThemeColors => ThemeCatalog.ToColors(ThemeCatalog.Custom);

    // Saves the custom palette and, when the custom theme is in use (or makeActive), applies it right away.
    public async Task SetCustomThemeAsync(CustomThemeColors colors, bool makeActive)
    {
        _manager.Config.CustomTheme = colors;
        ThemeCatalog.SetCustom(colors);
        RefreshCustomThemeOption();

        if (makeActive)
            _manager.SetTheme(ThemeCatalog.CustomId);
        Theme = ThemeCatalog.Normalize(_manager.Config.Theme);
        if (Theme == ThemeCatalog.CustomId)
            ThemeService.Apply(Theme);
        RefreshThemeSelection();
        await _manager.SaveAsync();
    }

    private void RefreshCustomThemeOption()
    {
        var index = Themes.ToList().FindIndex(t => t.Id == ThemeCatalog.CustomId);
        var option = new ThemeOptionViewModel(ThemeCatalog.Custom)
        {
            IsSelected = string.Equals(Theme, ThemeCatalog.CustomId, StringComparison.OrdinalIgnoreCase)
        };
        if (index >= 0)
            Themes[index] = option;
        else
            Themes.Add(option);
    }

    // ---- App updates (from the GitHub repository's releases) ----

    [ObservableProperty]
    private bool _autoUpdate;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAppUpdateAvailable))]
    [NotifyPropertyChangedFor(nameof(AppUpdateButtonText))]
    private AppUpdateInfo? _availableAppUpdate;

    [ObservableProperty]
    private string _appUpdateStatus = "Not checked yet.";

    public bool IsAppUpdateAvailable => AvailableAppUpdate is not null;
    public string AppUpdateButtonText => AvailableAppUpdate is { } u ? $"Update to {u.Version}" : "Update";
    public string AppVersionText => $"Version {AppInstaller.Version}";

    // Raised once the new installer has started: the app must quit so it can be replaced.
    public event Action? AppUpdateStarting;

    // Set by the main window: true when an automatic update may restart the app without interrupting
    // anyone (the window is hidden in the tray).
    public Func<bool>? CanRestartQuietly { get; set; }

    // manual: the Settings button (always asks GitHub, reports errors). Otherwise a quiet check at startup
    // or hourly, which installs the update on its own when automatic updates are on.
    public async Task CheckForAppUpdateAsync(bool manual, bool atStartup = false)
    {
        if (OperatingSystem.IsMacOS())
        {
            AppUpdateStatus = "Install macOS updates from the Releases page.";
            if (manual)
                ShellOpen.WebUrl(AppUpdater.ReleasesUrl);
            return;
        }
        if (!manual && GitHubCallsThisHour >= GitHubRateTracker.WarningThreshold)
            return;

        try
        {
            AppUpdateStatus = "Checking for updates…";
            var update = await _appUpdater.CheckAsync(bypassCache: manual);
            AvailableAppUpdate = update;
            AppUpdateStatus = update is null
                ? $"You're on the latest version ({AppInstaller.Version}). Checked {DateTime.Now:t}."
                : $"Version {update.Version} is available (you have {AppInstaller.Version}).";

            if (update is null || manual)
                return;

            var quietRestart = atStartup || CanRestartQuietly?.Invoke() == true;
            if (AutoUpdate && quietRestart && !IsBusy && !NeedsFirstRunSetup)
                await UpdateAppAsync();
            else
                SetStatus($"GTA 6 Mod Manager {update.Version} is available. Use the Update button at the top to install it.", "info");
        }
        catch (Exception ex)
        {
            AppUpdateStatus = $"Couldn't check for updates: {ex.Message}";
            if (manual)
                SetStatus(AppUpdateStatus, "error");
        }
    }

    public async Task UpdateAppAsync()
    {
        if (AvailableAppUpdate is not { } update)
            return;

        IsBusy = true;
        try
        {
            await _appUpdater.StartUpdateAsync(update, message =>
            {
                AppUpdateStatus = message;
                SetStatus(message, "info");
            });
            AppUpdateStarting?.Invoke();
        }
        catch (Exception ex)
        {
            AppUpdateStatus = $"Update failed: {ex.Message}";
            SetStatus(AppUpdateStatus, "error");
        }
        finally
        {
            IsBusy = false;
        }
    }

    public bool AnimationsEnabled => _manager.Config.AnimationsEnabled;

    public Task SaveEffectsAsync() => _manager.SaveAsync();
    public event Action<string,string>? Notice;
    public event Action<ModItemViewModel,string>? RowEffect;
    public event Action<string>? Activity;

    public bool ParticlesEnabled => _manager.Config.ParticlesEnabled;

    public async Task SetParticlesEnabledAsync(bool enabled)
    {
        _manager.Config.ParticlesEnabled = enabled;
        Motion.ParticlesEnabled = enabled;
        await _manager.SaveAsync();
    }

    public async Task SetAnimationsEnabledAsync(bool enabled)
    {
        _manager.Config.AnimationsEnabled = enabled;
        Motion.Enabled = enabled;
        OnPropertyChanged(nameof(AnimationsEnabled));
        await _manager.SaveAsync();
    }

    public async Task SetAutoUpdateAsync(bool enabled)
    {
        _manager.Config.AutoUpdate = enabled;
        AutoUpdate = enabled;
        await _manager.SaveAsync();
        if (enabled && AvailableAppUpdate is null)
            await CheckForAppUpdateAsync(manual: false);
    }

    public int CacheClearDays => _manager.Config.CacheClearDays;

    public int CatalogRefreshMinutes => _manager.Config.CatalogRefreshMinutes;

    public async Task SetCatalogRefreshMinutesAsync(int minutes)
    {
        _manager.SetCatalogRefreshMinutes(minutes);
        await _manager.SaveAsync();
        Browse.RestartRefreshTimer();
    }

    public async Task SetCacheClearDaysAsync(int days)
    {
        _manager.SetCacheClearDays(days);
        await _manager.SaveAsync();
        RunCacheAutoClear();
        SetStatus(days <= 0
            ? "The cache is no longer cleared automatically."
            : $"Cache files not used for {days} day(s) are now deleted automatically.", "success");
    }

    // Deletes cache files past the chosen age. Runs at startup, hourly, and when the setting changes.
    private void RunCacheAutoClear()
    {
        var days = _manager.Config.CacheClearDays;
        if (days > 0)
            _ = Task.Run(() => AppCache.ClearExpired(TimeSpan.FromDays(days)));
    }

    public bool KeepDownloads => _manager.Config.KeepDownloads;

    public async Task SetKeepDownloadsAsync(bool keep)
    {
        _manager.SetKeepDownloads(keep);
        await _manager.SaveAsync();
        SetStatus(keep
            ? "Downloaded mods are now kept in storage after they're extracted."
            : "Downloaded mods are now deleted as soon as they're extracted.", "success");
    }

    // <cache>/downloads/<repository>/<release tag>/ : where a kept download lives.
    private static string StoredDownloadDir(ReleaseSelectionContext context)
    {
        static string Safe(string text)
        {
            var bad = Path.GetInvalidFileNameChars();
            var clean = new string(text.Select(c => bad.Contains(c) ? '_' : c).ToArray()).Trim('.', ' ');
            return clean.Length == 0 ? "_" : clean;
        }

        return Path.Combine(AppCache.Directory("downloads"), Safe(context.RepoKey), Safe(context.Release.Tag));
    }

    public async Task SetCloseToTrayAsync(bool closeToTray)
    {
        _manager.SetCloseToTray(closeToTray);
        await _manager.SaveAsync();
        CloseToTray = closeToTray;
        SetStatus(closeToTray
            ? "Closing the window now keeps the app running in the system tray."
            : "Closing the window now quits the app.", "success");
    }

    private void RefreshThemeSelection()
    {
        foreach (var option in Themes)
            option.IsSelected = string.Equals(option.Id, Theme, StringComparison.OrdinalIgnoreCase);
    }

    private void OnGitHubCallRecorded(int callsInLastHour)
    {
        if (callsInLastHour < GitHubRateTracker.WarningThreshold)
        {
            _gitHubWarningShown = false;
            return;
        }

        if (_gitHubWarningShown)
            return;

        _gitHubWarningShown = true;
        SetStatus($"Warning: {callsInLastHour} GitHub API calls in the last hour. GitHub allows {GitHubRateTracker.HourlyLimit} per hour without signing in.", "error");
        GitHubLimitWarning?.Invoke(callsInLastHour);
    }

    public async Task<bool> CreateRunnerAsync(
        string name,
        RunnerPlatform platform,
        ModFileKind fileKind,
        string runnerDirectory)
    {
        try
        {
            var runnerEntry = _manager.CreateRunner(name, platform, fileKind);
            int adopted;
            try
            {
                adopted = _manager.SetRunnerDirectory(runnerDirectory, runnerEntry.Id);
            }
            catch
            {
                // Don't leave a half-created runner behind if the runner folder is unusable.
                _manager.DeleteRunner(runnerEntry.Id);
                throw;
            }

            SelectedLocation = ModLocation.Mods;
            LastCreatedRunnerId = runnerEntry.Id;
            Refresh();   // the card appears (and the slide starts) before the config is written to disk
            RememberCustomRunnerDefinition(runnerEntry.Id);
            await _manager.SaveAsync();
            RefreshRunnerCardsPublic();
            SetStatus(adopted > 0
                ? $"Created runner '{runnerEntry.Name}' and tracked {adopted} existing mod(s)."
                : $"Created runner '{runnerEntry.Name}' ({RunnerPlatformLabel(runnerEntry.Platform)}).", "success");
            return true;
        }
        catch (Exception ex)
        {
            SetStatus(ex.Message, "error");
            return false;
        }
    }

    // Only the name: the runner's platform and game folder stay as saved.
    public async Task<bool> RenameRunnerAsync(string id, string name)
    {
        try
        {
            var runnerEntry = _manager.GetRunner(id);
            _manager.UpdateRunner(id, name, runnerEntry.Platform, runnerEntry.FileKind);
            RememberCustomRunnerDefinition(id);
            await _manager.SaveAsync();
            Refresh();
            SetStatus($"Renamed the runner to '{runnerEntry.Name}'.", "success");
            return true;
        }
        catch (Exception ex)
        {
            SetStatus(ex.Message, "error");
            return false;
        }
    }

    public async Task<bool> UpdateRunnerAsync(
        string id,
        string name,
        RunnerPlatform platform,
        ModFileKind fileKind,
        string runnerDirectory)
    {
        try
        {
            var runnerEntry = _manager.UpdateRunner(id, name, platform, fileKind);
            var adopted = 0;
            if (!string.Equals(runnerEntry.RunnerDirectory, Path.GetFullPath(runnerDirectory), StringComparison.Ordinal))
                adopted = _manager.SetRunnerDirectory(runnerDirectory, id);

            RememberCustomRunnerDefinition(id);
            await _manager.SaveAsync();
            Refresh();
            SetStatus(adopted > 0
                ? $"Updated runner '{runnerEntry.Name}' and tracked {adopted} existing mod(s)."
                : $"Updated runner '{runnerEntry.Name}'.", "success");
            return true;
        }
        catch (Exception ex)
        {
            SetStatus(ex.Message, "error");
            return false;
        }
    }

    // Persist a manually-added/edited runner into the custom runners definition file so it can be
    // recognized/reinstalled later. Skips authoritative catalog runners.
    private void RememberCustomRunnerDefinition(string runnerId)
    {
        try
        {
            var runnerEntry = _manager.Config.Runners.FirstOrDefault(p => string.Equals(p.Id, runnerId, StringComparison.OrdinalIgnoreCase));
            if (runnerEntry is null)
                return;

            // Only an explicit identity ties an installation to an authoritative card.
            // Executable detection is for launch settings, not card ownership.
            if (runnerEntry.CatalogId is { } catalogId && RunnerCatalog.FindById(catalogId) is { } linked)
            {
                if (linked.IsAuthoritative) return;
            }

            // A runner whose folder holds a bundled runner's exe is that runner: no second definition.
            if (runnerEntry.CatalogId is null && KnownRunners.Detect(runnerEntry.RunnerDirectory) is { Definition.IsAuthoritative: true } bundled)
            {
                runnerEntry.CatalogId = bundled.Definition.Id;
                return;
            }

            // Need at least an exe name to make a usable definition.
            var exePath = runnerEntry.RunnerExePath;
            if (string.IsNullOrWhiteSpace(exePath))
            {
                // Try to detect from folder (may fill nothing for unknown runners).
                var det = KnownRunners.Detect(runnerEntry.RunnerDirectory);
                exePath = det?.GameExe;
            }
            var gameExe = Path.GetFileName(exePath) ?? string.Empty;

            string? launcherExe = null;
            // If detected, carry launcher name.
            var det2 = KnownRunners.Detect(runnerEntry.RunnerDirectory);
            if (det2?.LauncherExe is { } le)
                launcherExe = Path.GetFileName(le);

            var existing = RunnerCatalog.FindById(runnerEntry.CatalogId ?? "custom-" + runnerEntry.Id);
            var def = new RunnerDefinition
            {
                Id = runnerEntry.CatalogId ?? "custom-" + runnerEntry.Id,
                Name = runnerEntry.Name,
                GameExe = gameExe,
                LauncherExe = string.IsNullOrWhiteSpace(launcherExe) ? null : launcherExe,
                RepoHost = existing?.RepoHost,
                RepoOwner = existing?.RepoOwner,
                RepoName = existing?.RepoName,
                IsAuthoritative = false
            };

            RunnerCatalog.AddCustom(def);
            runnerEntry.CatalogId = def.Id;
            Log.Info($"Saved custom runner definition for '{runnerEntry.Name}' ({def.Id}).");
        }
        catch (Exception ex)
        {
            Log.Warn($"Could not save custom runner definition: {ex.Message}");
        }
    }

    // Installs VISE into the active runner's runner.
    public async Task<bool> InstallViseCoreAsync()
    {
        if (!IsRunnerConfigured)
        {
            SetStatus("Choose a game folder for this runner before installing VISE.", "error");
            return false;
        }

        return await RunViseAsync(ViseAction.Install, _manager.ActiveRunner.Platform, _manager.ActiveRunner.RunnerDirectory!);
    }

    // Runs the VISE script hidden and waits for it, then rescans plugins/scripts and refreshes the tabs.
    public async Task<bool> RunViseAsync(ViseAction action, RunnerPlatform platform, string runnerDirectory)
    {
        var what = action == ViseAction.Install ? "installer" : "uninstaller";
        IsBusy = true;
        try
        {
            var result = await _viseInstaller.RunAsync(action, platform, runnerDirectory, message => SetStatus(message, "info"));

            if (result.Script.Succeeded && SafeScan() > 0)
                await _manager.SaveAsync();
            Refresh();

            if (result.Script.Succeeded)
            {
                SetStatus(action == ViseAction.Install ? $"VISE {result.Tag} installed." : "VISE uninstalled.", "success");
                return true;
            }

            SetStatus($"The VISE {what} failed (exit code {result.Script.ExitCode}).", "error");
            ScriptFailed?.Invoke($"VISE {what} failed", result.Script);
            return false;
        }
        catch (Exception ex)
        {
            SetStatus(ex.Message, "error");
            return false;
        }
        finally
        {
            IsBusy = false;
        }
    }

    // Raised when a hidden script fails, so the window can show its output.
    public event Action<string, ScriptResult>? ScriptFailed;

    public static bool IsViseUrl(string? url) =>
        GitHubReleaseParser.TryParseRepository(url ?? string.Empty, out var host, out var owner, out var repo, out _) &&
        RepoHosts.IsGitHub(host) && ViseInstaller.IsViseRepository(owner, repo);

    private static string RunnerPlatformLabel(RunnerPlatform platform) => platform switch
    {
        RunnerPlatform.LinuxProton => "Linux (Proton)",
        _ => "Windows"
    };

    // Settings → Backup: everything in one .zip (see BackupService).
    public async Task<BackupService.ExportResult?> ExportBackupAsync(string path)
    {
        IsBusy = true;
        try
        {
            SetStatus("Creating backup…", "info");
            var result = await Task.Run(() => new BackupService(_manager).Export(path));
            SetStatus($"Backed up {result.Runners} runner(s) and {result.Mods} mod(s) ({AppCache.FormatSize(result.Bytes)}).", "success");
            return result;
        }
        catch (Exception ex)
        {
            SetStatus($"Backup failed: {ex.Message}", "error");
            return null;
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task<BackupService.ImportResult?> ImportBackupAsync(string path)
    {
        IsBusy = true;
        try
        {
            SetStatus("Restoring backup…", "info");
            var result = await Task.Run(() => new BackupService(_manager).Import(path, restoreTheme: true));
            await _manager.SaveAsync();
            Refresh();
            ThemeCatalog.SetCustom(_manager.Config.CustomTheme);
            RefreshCustomThemeOption();
            ThemeService.Apply(Theme);
            RefreshThemeSelection();
            SetStatus(result.Problems.Count == 0
                ? $"Restored {result.Runners.Count} runner(s) and {result.Mods} mod(s)."
                : $"Restored {result.Runners.Count} runner(s) and {result.Mods} mod(s), with {result.Problems.Count} problem(s).",
                result.Problems.Count == 0 ? "success" : "warning");
            return result;
        }
        catch (Exception ex)
        {
            SetStatus($"Restore failed: {ex.Message}", "error");
            return null;
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task SwitchRunnerAsync(string id)
    {
        try
        {
            _manager.SwitchRunner(id);
            if (SafeScan() > 0) { /* saved below */ }
            await _manager.SaveAsync();
            SelectedLocation = ModLocation.Mods;
            _expandedModIds.Clear();
            Refresh();
            SetStatus($"Switched to runner '{_manager.ActiveRunner.Name}'.", "info");
        }
        catch (Exception ex)
        {
            SetStatus(ex.Message, "error");
        }
    }

    // Set by the window: plays the removal animation of a runner's card and completes when it is done.
    public Func<string, Task>? RunnerRemoving { get; set; }

    // When Save was last pressed on a runner form (Stopwatch timestamp); the new card's pop-in is timed from it.
    public long SaveStartedAt { get; set; } = System.Diagnostics.Stopwatch.GetTimestamp();

    public async Task<bool> DeleteRunnerAsync(string id, bool deleteFiles = false)
    {
        try
        {
            var target = _manager.GetRunner(id);
            var definition = RunnerCards.OfType<RunnerItemViewModel>().FirstOrDefault(c => c.Id == id)?.Definition;
            if (RunnerProcesses.IsRunning(target))
                throw new InvalidOperationException("Stop the runner before removing it.");
            if (deleteFiles && target.RunnerDirectory is { } folder && Directory.Exists(folder))
            {
                var full = Path.GetFullPath(folder);
                var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                if (full == Path.GetPathRoot(full) || full.TrimEnd(Path.DirectorySeparatorChar) == home.TrimEnd(Path.DirectorySeparatorChar)
                    || _manager.Config.Runners.Any(r => r.Id != id && r.RunnerDirectory is { } other &&
                        (Path.GetFullPath(other) == full || Path.GetFullPath(other).StartsWith(full + Path.DirectorySeparatorChar, StringComparison.Ordinal))))
                    throw new InvalidOperationException("This folder is shared or is a protected root. Remove tracking instead.");
                Directory.Delete(full, recursive: true);
            }
            // Other runners of the same type (two VODKA folders) keep its definition and its card stays as theirs.
            var sharesDefinition = definition is not null && _manager.Config.Runners.Any(r =>
                r.Id != id && string.Equals(r.CatalogId, definition.Id, StringComparison.OrdinalIgnoreCase));
            if (definition is { IsAuthoritative: false } && !sharesDefinition)
                RunnerCatalog.RemoveCustom(definition.Id);
            RunnerCatalog.RemoveCustom("custom-" + id);
            var name = target.Name;
            // The card goes away (and pops) unless it is the last install of a bundled runner, which turns into "Not installed".
            if ((definition?.IsAuthoritative != true || sharesDefinition) && RunnerRemoving is { } removing)
                await removing(id);   // the card plays its pop before it goes
            _manager.DeleteRunner(id);
            Refresh();   // the cards slide over while the config is written
            await _manager.SaveAsync();
            SetStatus($"Deleted runner '{name}'.", "success");
            return true;
        }
        catch (Exception ex)
        {
            SetStatus(ex.Message, "error");
            return false;
        }
    }

    // Removes a download's or extraction's temporary folder once the install is done or cancelled.
    public static void DiscardTemp(string? dir) => AppCache.DeleteTemp(dir);

    // Archives picked for manual install are extracted so their contents can be browsed.
    // TempDir is where they went (null when nothing needed extracting).
    public (IReadOnlyList<string> Entries, string? TempDir) PrepareLocalSources(IEnumerable<string> paths)
    {
        var entries = new List<string>();
        var tempRoot = Path.Combine(AppCache.TempRoot, "manual", Guid.NewGuid().ToString("N"));

        foreach (var path in paths)
        {
            if (!IsArchive(path) || !File.Exists(path))
            {
                entries.Add(path);
                continue;
            }

            try
            {
                var extractDir = Path.Combine(tempRoot, Guid.NewGuid().ToString("N")[..8], StripArchiveExtension(Path.GetFileName(path)));
                _gitHub.ExtractAllFiles(path, extractDir);
                entries.Add(extractDir);
            }
            catch (Exception ex)
            {
                SetStatus($"Could not extract {Path.GetFileName(path)}: {ex.Message}. Showing the archive itself.", "error");
                entries.Add(path);
            }
        }

        return (entries, Directory.Exists(tempRoot) ? tempRoot : null);
    }

    public static bool IsArchive(string path) => GitHubReleaseService.IsArchive(path);

    public static string StripArchiveExtension(string name) => GitHubReleaseService.StripArchiveExtension(name);

    // The installed tag may be an older (or pre-release) version picked on purpose,
    // so compare it to the latest stable release we know about.
    private void ApplyDownloadedRelease(string modId, DownloadPreview preview)
    {
        var latestTag = _releaseCache.TryGetValue(preview.RepoKey, out var latest) ? latest.Tag : preview.Tag;
        _manager.ApplyGitHubInfo(
            modId,
            preview.Host,
            preview.Owner,
            preview.Repo,
            preview.Tag,
            preview.AssetName,
            true,
            latestTag,
            GitHubReleaseComparer.Compare(preview.Tag, latestTag));
    }

    // After a mod is installed from a repository, compares it with the latest stable release. The release
    // list was just fetched for the download, so this is normally answered from the cache. Returns the
    // newer tag when there's an update; leaves the status line to the caller.
    private async Task<string?> CheckAddedModAsync(string modId)
    {
        ModEntry mod;
        try { mod = _manager.GetMod(modId); }
        catch { return null; }
        if (!mod.HasGitHubLink)
            return null;

        try
        {
            var release = await _gitHub.GetLatestStableReleaseAsync(mod.GitHubOwner!, mod.GitHubRepo!, host: mod.RepoHost);
            _releaseCache[RepoKey(mod)] = release;
            _manager.ApplyLatestReleaseInfo(mod.Id, release);
        }
        catch (Exception ex)
        {
            _manager.ApplyGitHubError(mod.Id, ex.Message);
        }

        await _manager.SaveAsync();
        Refresh();
        return mod.UpdateStatus == GitHubUpdateStatus.UpdateAvailable ? mod.LatestTag : null;
    }

    // Runs a mod's bundled installer in a visible terminal and lists the mod in the library.
    // Files that appear in mods/, plugins/ or scripts/ before it exits are recorded as the mod's.
    public async Task<bool> RunModInstallerAsync(string installer, string name, DownloadPreview? preview)
    {
        if (!IsRunnerConfigured)
        {
            SetStatus("Choose a game folder for this runner before installing mods.", "error");
            return false;
        }

        var installerName = Path.GetFileName(installer);
        try
        {
            var before = _manager.SnapshotTargetFiles();
            var (process, note) = ScriptRunner.RunVisible(installer);

            string modId;
            if (preview?.TargetModId is { } target)
            {
                _manager.MarkInstalledByInstaller(target, installerName);
                modId = target;
            }
            else
            {
                modId = _manager.AddInstallerMod(name, installerName).Id;
            }

            if (preview is not null)
                ApplyDownloadedRelease(modId, preview);

            await _manager.SaveAsync();
            Refresh();
            Browse.UpdateInstalledFlags();
            SetStatus($"Running {installerName}. {note} Finish it there.", "info");

            if (process is not null)
                _ = WatchInstallerAsync(process, modId, before, installerName);
            if (preview is not null)
                await CheckAddedModAsync(modId);
            return true;
        }
        catch (Exception ex)
        {
            SetStatus($"Could not run {installerName}: {ex.Message}", "error");
            return false;
        }
    }

    private async Task WatchInstallerAsync(System.Diagnostics.Process process, string modId, HashSet<string> before, string installerName)
    {
        try
        {
            await process.WaitForExitAsync();
            var count = _manager.RecordInstallerFiles(modId, before);
            await _manager.SaveAsync();
            Refresh();
            SetStatus(count > 0
                ? $"{installerName} finished and added {count} file(s)."
                : $"{installerName} finished. No new files appeared in mods/, plugins/ or scripts/.", "success");
        }
        catch (Exception ex)
        {
            SetStatus($"{installerName}: {ex.Message}", "error");
        }
        finally
        {
            process.Dispose();
        }
    }

    // Manual install: every ticked file becomes part of one mod.
    // What installing these files would do, for the preview: conflicts, same version, kept config files.
    public InstallPreview PreviewInstall(IReadOnlyList<InstallSelection> files, string? replacing, string? version) =>
        _manager.PreviewInstall(files.Select(f => (f.Location, f.InstalledFileName)).ToList(), replacing, version);

    // Mods can only be added to a runner that has a game folder; says so when there isn't one.
    public bool RequireRunner()
    {
        if (IsRunnerConfigured)
            return true;
        SetStatus("Select a runner with a game folder before adding mods.", "error");
        return false;
    }

    public async Task AddLocalFilesAsync(InstallRequest request, bool enable = true)
    {
        if (!RequireRunner())
            return;
        try
        {
            var mod = await _manager.InstallFilesAsync(ToSources(request.Files), request.Name, request.Location,
                enable: enable && _manager.IsRunnerConfigured);
            var note = !_manager.IsRunnerConfigured && enable
                ? " Added to the library, but this runner has no runner folder."
                : string.Empty;
            ShowLocation(request.Files.FirstOrDefault()?.Location ?? request.Location);
            Refresh();
            Activity?.Invoke("installed");
            SetStatus($"Added '{mod.Name}' ({mod.Files.Count} file(s)).{note}", "success");
        }
        catch (Exception ex)
        {
            Refresh();
            SetStatus(ex.Message, "error");
        }
    }

    private static List<ModFileSource> ToSources(IEnumerable<InstallSelection> selections) =>
        selections.Select(s => new ModFileSource(s.SourcePath, s.InstalledFileName, s.Location)).ToList();

    public async Task<ReleaseSelectionContext?> FetchReleaseFromUrlAsync(string url, string? name, string? version = null)
    {
        if (!GitHubReleaseParser.TryParseRepository(url, out var host, out var owner, out var repo, out var tag))
        {
            SetStatus(InvalidRepoMessage, "error");
            return null;
        }

        if (_manager.TryFindDuplicateGitHub(host, owner, repo, out var existing))
        {
            SetStatus($"{RepoHosts.Label(host, owner, repo)} is already linked to '{existing?.Name}'. Use its Update button instead.", "error");
            return null;
        }

        // A release link (.../releases/tag/v1.2) installs that release; a repository link the latest.
        var displayName = string.IsNullOrWhiteSpace(name) ? repo : name.Trim();
        return await FetchReleaseAsync(host, owner, repo, displayName, null, version ?? tag);
    }

    // The releases of a catalogue repository, for picking a version to install.
    public async Task<(string? Host, string Owner, string Repo, IReadOnlyList<GitHubReleaseInfo> Releases)?> ListReleasesForUrlAsync(string url)
    {
        if (!GitHubReleaseParser.TryParseRepository(url, out var host, out var owner, out var repo, out _))
        {
            SetStatus(InvalidRepoMessage, "error");
            return null;
        }

        if (_manager.TryFindDuplicateGitHub(host, owner, repo, out var existing))
        {
            SetStatus($"{RepoHosts.Label(host, owner, repo)} is already linked to '{existing?.Name}'. Use Versions in its options instead.", "error");
            return null;
        }

        var label = RepoHosts.Label(host, owner, repo);
        IsBusy = true;
        try
        {
            SetStatus($"Fetching releases from {label}…", "info");
            var releases = await _gitHub.ListReleasesAsync(owner, repo, host: host);
            if (releases.Count == 0)
            {
                SetStatus($"{label} has no releases.", "error");
                return null;
            }

            if (releases.FirstOrDefault(r => !r.IsPrerelease) is { } stable)
                _releaseCache[RepoHosts.Key(host, owner, repo)] = stable;

            SetStatus($"Found {releases.Count} release(s) for {label}.", "info");
            return (host, owner, repo, releases);
        }
        catch (Exception ex)
        {
            SetStatus(ex.Message, "error");
            return null;
        }
        finally
        {
            IsBusy = false;
        }
    }

    public Task<ReleaseSelectionContext?> FetchReleaseForModAsync(ModItemViewModel? mod)
    {
        if (mod is null || !mod.HasGitHubLink)
            return Task.FromResult<ReleaseSelectionContext?>(null);

        return FetchReleaseAsync(mod.RepoHost, mod.GitHubOwner!, mod.GitHubRepo!, mod.Name, mod.Id);
    }

    public const string InvalidRepoMessage =
        "Enter a repository or release link from GitHub, GitLab, Codeberg or git.gtahub.st.";

    private async Task<ReleaseSelectionContext?> FetchReleaseAsync(
        string? host,
        string owner,
        string repo,
        string displayName,
        string? targetModId,
        string? tag = null)
    {
        IsBusy = true;
        try
        {
            GitHubReleaseInfo release;
            if (!string.IsNullOrWhiteSpace(tag))
            {
                SetStatus($"Fetching release {tag} from {RepoHosts.Label(host, owner, repo)}…", "info");
                release = await _gitHub.GetReleaseByTagAsync(owner, repo, tag, host: host);
            }
            else
            {
                SetStatus($"Fetching latest stable release from {RepoHosts.Label(host, owner, repo)}…", "info");
                release = await _gitHub.GetLatestStableReleaseAsync(owner, repo, host: host);
                // Only the latest counts as "the newest release" for update checks.
                _releaseCache[RepoHosts.Key(host, owner, repo)] = release;
            }

            if (release.Assets.Count == 0)
            {
                SetStatus("This release has no downloadable assets. Ask the author to attach the mod file.", "error");
                return null;
            }

            return new ReleaseSelectionContext(owner, repo, displayName, release, targetModId, host);
        }
        catch (Exception ex)
        {
            SetStatus(ex.Message, "error");
            return null;
        }
        finally
        {
            IsBusy = false;
        }
    }

    // Every non-draft release of a linked mod, newest first, for switching versions.
    public async Task<IReadOnlyList<GitHubReleaseInfo>?> ListReleasesForModAsync(ModItemViewModel mod)
    {
        if (!mod.HasGitHubLink)
            return null;

        IsBusy = true;
        try
        {
            SetStatus($"Fetching releases from {mod.GitHubLabel}…", "info");
            var releases = await _gitHub.ListReleasesAsync(mod.GitHubOwner!, mod.GitHubRepo!, host: mod.RepoHost);
            if (releases.Count == 0)
            {
                SetStatus($"{mod.GitHubLabel} has no releases.", "error");
                return null;
            }

            if (releases.FirstOrDefault(r => !r.IsPrerelease) is { } stable)
                _releaseCache[RepoHosts.Key(mod.RepoHost, mod.GitHubOwner!, mod.GitHubRepo!)] = stable;

            SetStatus($"Found {releases.Count} release(s) for {mod.Name}.", "info");
            return releases;
        }
        catch (Exception ex)
        {
            SetStatus(ex.Message, "error");
            return null;
        }
        finally
        {
            IsBusy = false;
        }
    }

    public static GitHubReleaseAsset? RecommendedAsset(IReadOnlyList<GitHubReleaseAsset> assets)
    {
        static int Rank(GitHubReleaseAsset asset)
        {
            var ext = Path.GetExtension(asset.Name).ToLowerInvariant();
            return ext switch
            {
                ".zip" or ".7z" or ".rar" => 0,
                ".asi" => 1,
                ".dll" or ".so" => 2,
                ".lua" or ".luau" or ".cs" or ".js" or ".ts" or ".ini" or ".xml" => 3,
                _ => 10
            };
        }

        return assets.OrderBy(Rank).ThenBy(a => a.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
    }

    public async Task LinkModToGitHubAsync(string modId, string url, string? tag)
    {
        if (!GitHubReleaseParser.TryParseRepository(url, out var host, out var owner, out var repo, out _))
        {
            SetStatus(InvalidRepoMessage, "error");
            return;
        }

        if (_manager.TryFindDuplicateGitHub(host, owner, repo, out var existing) &&
            !string.Equals(existing?.Id, modId, StringComparison.OrdinalIgnoreCase))
        {
            SetStatus($"{RepoHosts.Label(host, owner, repo)} is already linked to '{existing?.Name}'.", "error");
            return;
        }

        IsBusy = true;
        try
        {
            var release = await _gitHub.GetLatestStableReleaseAsync(owner, repo, host: host);
            _releaseCache[RepoHosts.Key(host, owner, repo)] = release;

            var downloadedTag = string.IsNullOrWhiteSpace(tag) ? release.Tag : tag.Trim();
            _manager.ApplyGitHubInfo(
                modId,
                host,
                owner,
                repo,
                downloadedTag,
                null,
                release.Assets.Count > 0,
                release.Tag,
                GitHubReleaseComparer.Compare(downloadedTag, release.Tag));

            await _manager.SaveAsync();
            Refresh();
            SetStatus($"Linked '{_manager.GetMod(modId).Name}' to {RepoHosts.Label(host, owner, repo)}.", "success");
        }
        catch (Exception ex)
        {
            SetStatus(ex.Message, "error");
        }
        finally
        {
            IsBusy = false;
        }
    }

    // GitHub install or update: every ticked file becomes part of one mod.
    public async Task InstallDownloadedFilesAsync(DownloadPreview preview, InstallRequest request, bool enable = true)
    {
        if (!RequireRunner())
            return;
        IsBusy = true;
        try
        {
            var mod = await _manager.InstallFilesAsync(ToSources(request.Files), request.Name, request.Location,
                enable: enable && _manager.IsRunnerConfigured,
                replacing: preview.TargetModId,
                setRelease: id => ApplyDownloadedRelease(id, preview));

            ShowLocation(request.Files.FirstOrDefault()?.Location ?? mod.Location);
            Refresh();
            Browse.UpdateInstalledFlags();

            var verb = preview.TargetModId is null ? "Installed" : "Updated";
            var installed = $"{verb} '{mod.Name}' from {preview.RepoLabel} ({preview.Tag}), {request.Files.Count} file(s).";
            Activity?.Invoke("installed");
            SetStatus(installed, "success");

            // An older version (a release link or Install version) shows its update straight away.
            if (await CheckAddedModAsync(mod.Id) is { } newer)
                SetStatus($"{installed} {newer} is available.", "success");
        }
        catch (Exception ex)
        {
            Refresh();
            SetStatus(ex.Message, "error");
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task ResolveUpdateAsync(string id, bool rollback)
    {
        try
        {
            if (rollback) _manager.Rollback(id);
            else _manager.ConfirmVersion(id);
            await _manager.SaveAsync();
            Refresh();
            SetStatus(rollback ? "Restored the previous version." : "Kept the current version.", "success");
        }
        catch (Exception ex) { SetStatus(ex.Message, "error"); }
    }

    public ModLocation? LocationOf(string modId)
    {
        try { return _manager.GetMod(modId).Location; }
        catch { return null; }
    }

    public IEnumerable<(string Name, ModLocation Location)> SearchableMods() => _manager.ListMods().Select(m => (m.Name,m.Location));
    private ModEntry? InstalledCatalogMod(string repo) =>
        GitHubReleaseParser.TryParseRepository(repo, out var host, out var owner, out var name, out _) &&
        _manager.TryFindDuplicateGitHub(host, owner, name, out var entry) ? entry : null;

    public void ShowInstalledMod(string repo)
    {
        if (InstalledCatalogMod(repo) is { } mod)
            FindMod(mod.Name, mod.Location);
        else
            Browse.UpdateInstalledFlags();
    }

    public void FindMod(string name, ModLocation location)
    {
        ShowMyMods();
        ShowLocation(location);
        LibrarySearchText = name;
    }

    private void ShowLocation(ModLocation location)
    {
        SelectedLocation = location;
    }

    [RelayCommand]
    private void SelectTab(string? tab)
    {
        SelectedLocation = Enum.TryParse<ModLocation>(tab, ignoreCase: true, out var location) ? location : ModLocation.Mods;
        Refresh();
    }

    [RelayCommand]
    private async Task ToggleBrowseAsync()
    {
        IsSettings = false;
        IsRunners = false;
        IsLogs = false;
        IsBrowsing = !IsBrowsing;
        if (IsBrowsing)
        {
            Browse.UpdateInstalledFlags();
            await Browse.EnsureLoadedAsync();
        }
    }

    public async Task ShowBrowseAsync()
    {
        IsSettings = false;
        IsRunners = false;
        IsLogs = false;
        if (!IsBrowsing)
        {
            IsBrowsing = true;
            Browse.UpdateInstalledFlags();
            await Browse.EnsureLoadedAsync();
        }
    }

    public void ShowMyMods()
    {
        IsSettings = false;
        IsBrowsing = false;
        IsRunners = false;
        IsLogs = false;
    }

    public void ShowRunners()
    {
        IsSettings = false;
        IsBrowsing = false;
        IsLogs = false;
        IsRunners = true;
    }

    public void ShowLogs()
    {
        IsSettings = false;
        IsBrowsing = false;
        IsRunners = false;
        IsLogs = true;
    }

    public void ShowSettings()
    {
        IsBrowsing = false;
        IsRunners = false;
        IsLogs = false;
        IsSettings = true;
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        await _manager.LoadAsync();
        var added = SafeScan();
        if (added > 0)
            await _manager.SaveAsync();
        Refresh();
        SetStatus(added > 0 ? $"Refreshed. Tracked {added} new file(s) found in the runner folders." : "Refreshed.", "info");
    }

    [RelayCommand]
    private async Task ToggleModAsync(ModItemViewModel? mod)
    {
        if (mod is null)
            return;

        try
        {
            if (mod.Enabled)
                _manager.DisableMod(mod.Id);
            else
                _manager.EnableMod(mod.Id);

            RowEffect?.Invoke(mod, mod.Enabled ? "off" : "on");
            RefreshModRows([mod.Id]);
            SetStatus(mod.Enabled ? $"Disabled '{mod.Name}'." : $"Enabled '{mod.Name}' in {_manager.TargetDirectoryDisplay(mod.Location)}.", "success", toast: false);
            await _manager.SaveAsync();   // the row updates before the config is written
        }
        catch (Exception ex)
        {
            SetStatus(ex.Message, "error");
            Refresh();
        }
    }

    [RelayCommand]
    private async Task RemoveModAsync(ModItemViewModel? mod)
    {
        if (mod is null)
            return;

        try
        {
            var name = mod.Name;
            _manager.RemoveMod(mod.Id, deleteInstalled: true);
            _expandedModIds.Remove(mod.Id);
            await _manager.SaveAsync();
            RowEffect?.Invoke(mod, "remove");
            Refresh();
            Browse.UpdateInstalledFlags();
            SetStatus($"Removed '{name}'.", "success");
        }
        catch (Exception ex)
        {
            SetStatus(ex.Message, "error");
        }
    }

    // Enable/Disable All act on the tab being shown, skipping mods run by their own installer.
    [RelayCommand]
    private async Task EnableAllAsync()
    {
        if (!_manager.IsRunnerConfigured)
        {
            SetStatus("Choose a game folder for this runner first (cog button next to the runner).", "error");
            return;
        }

        var errors = 0;
        var changed = new List<string>();
        foreach (var mod in _manager.ListMods().Where(m => !m.Enabled && !m.ManagedByInstaller && ModManager.IncludesLocation(m, SelectedLocation)).ToList())
        {
            changed.Add(mod.Id);
            try { _manager.EnableMod(mod.Id); }
            catch { errors++; }
        }
        RefreshModRows(changed);
        SetStatus(errors == 0 ? "All enabled." : $"Enabled with {errors} error(s).", errors == 0 ? "success" : "error", toast: errors > 0);
        await _manager.SaveAsync();
    }

    [RelayCommand]
    private async Task DisableAllAsync()
    {
        var changed = new List<string>();
        foreach (var mod in _manager.ListMods().Where(m => m.Enabled && !m.ManagedByInstaller && ModManager.IncludesLocation(m, SelectedLocation)).ToList())
        {
            changed.Add(mod.Id);
            try { _manager.DisableMod(mod.Id); }
            catch { /* ignore */ }
        }
        RefreshModRows(changed);
        SetStatus("All disabled.", "success", toast: false);
        await _manager.SaveAsync();
    }

    // GitHub-linked mods in this runner, and how many distinct repositories they come from.
    // Mods sharing a repository share one API call.
    public int CountReposToCheck() =>
        _manager.ListMods().Where(m => m.HasGitHubLink && !m.VersionPinned).Select(RepoKey).Distinct(StringComparer.OrdinalIgnoreCase).Count();

    // GitHub calls only: GitLab, Codeberg and git.gtahub.st don't share GitHub's 60-an-hour limit.
    // Repos checked in the last few minutes are answered from the cache and cost nothing.
    public int CountApiCallsNeeded() =>
            _manager.ListMods().Where(m => m.HasGitHubLink && !m.VersionPinned && RepoHosts.IsGitHub(m.RepoHost))
            .GroupBy(RepoKey, StringComparer.OrdinalIgnoreCase)
            .Count(g => !GitHubReleaseService.HasFreshLatestRelease(g.First().RepoHost, g.First().GitHubOwner!, g.First().GitHubRepo!));

    public static int GitHubCallsThisHour => GitHubRateTracker.Shared.CallsInLastHour;

    // Called by the "Check All Updates" button after the user confirms.
    public Task CheckAllUpdatesAsync() =>
        CheckUpdatesForAsync(_manager.ListMods().Where(m => m.HasGitHubLink && !m.VersionPinned).ToList(), quiet: false);

    [RelayCommand]
    private Task CheckModUpdateAsync(ModItemViewModel? mod) =>
        mod is null ? Task.CompletedTask : CheckUpdatesForAsync(_manager.ListMods().Where(m => m.Id == mod.Id && m.HasGitHubLink && !m.VersionPinned).ToList(), quiet: false);

    // Configuration editor (see ConfigEditorWindow). Errors are shown in the status bar and return null/false.
    public ConfigDocument? ReadConfig(ModFileItemViewModel file)
    {
        try
        {
            return _manager.ReadConfigFile(file.ModId!, file.Name, file.Location);
        }
        catch (Exception ex)
        {
            SetStatus(ex.Message, "error");
            return null;
        }
    }

    public async Task<bool> SaveConfigAsync(ModFileItemViewModel file, string text, ConfigDocument original)
    {
        try
        {
            _manager.SaveConfigFile(file.ModId!, file.Name, file.Location, text, original);
            await _manager.SaveAsync();
            Refresh();
            SetStatus($"Saved '{file.Name}'.", "success");
            return true;
        }
        catch (Exception ex)
        {
            SetStatus($"Couldn't save '{file.Name}': {ex.Message}", "error");
            return false;
        }
    }

    public async Task<bool> ResetConfigAsync(ModFileItemViewModel file)
    {
        try
        {
            _manager.ResetConfigFile(file.ModId!, file.Name, file.Location);
            await _manager.SaveAsync();
            Refresh();
            SetStatus($"Reset '{file.Name}' to its original.", "success");
            return true;
        }
        catch (Exception ex)
        {
            SetStatus($"Couldn't reset '{file.Name}': {ex.Message}", "error");
            return false;
        }
    }

    [RelayCommand]
    private async Task TogglePinAsync(ModItemViewModel? mod)
    {
        if (mod is null)
            return;

        try
        {
            var pin = !mod.IsPinned;
            _manager.SetVersionPinned(mod.Id, pin);
            await _manager.SaveAsync();
            Refresh();
            SetStatus(pin ? $"Pinned '{mod.Name}' to {mod.VersionText}. It won't be checked for updates." : $"Unpinned '{mod.Name}'.", "success");
        }
        catch (Exception ex)
        {
            SetStatus(ex.Message, "error");
        }
    }

    public async Task SetNoRepositoryAsync(ModItemViewModel mod, bool noRepository)
    {
        try
        {
            _manager.SetNoRepository(mod.Id, noRepository);
            await _manager.SaveAsync();
            Refresh();
            SetStatus(noRepository ? $"'{mod.Name}' won't be flagged as having no repository." : $"'{mod.Name}' will be flagged until a repository is linked.", "success");
        }
        catch (Exception ex)
        {
            SetStatus(ex.Message, "error");
        }
    }

    // Raised after each background check with the number of updates (the tray tooltip shows it).
    public event Action<int>? BackgroundUpdatesFound;

    private DispatcherTimer? _hourlyCheckTimer;

    // Hourly while the app runs (window open or in the tray), but only when the check fits comfortably
    // under GitHub's limit: it is skipped if it would take the hour's calls to the warning threshold.
    private void StartHourlyUpdateChecks()
    {
        _hourlyCheckTimer ??= new DispatcherTimer(TimeSpan.FromHours(1), DispatcherPriority.Background, async (_, _) => await RunBackgroundCheckAsync());
        _hourlyCheckTimer.Start();
    }

    private async Task RunBackgroundCheckAsync()
    {
        RunCacheAutoClear();
        await CheckForAppUpdateAsync(manual: false);

        if (IsBusy || !IsRunnerConfigured)
            return;

        if (CountReposToCheck() == 0 || GitHubCallsThisHour + CountApiCallsNeeded() >= GitHubRateTracker.WarningThreshold)
            return;

        await CheckUpdatesForAsync(_manager.ListMods().Where(m => m.HasGitHubLink && !m.VersionPinned).ToList(), quiet: true);
    }

    private static string RepoKey(ModEntry mod) => RepoHosts.Key(mod.RepoHost, mod.GitHubOwner!, mod.GitHubRepo!);

    private async Task CheckUpdatesForAsync(IReadOnlyList<ModEntry> targets, bool quiet)
    {
        if (targets.Count == 0)
        {
            if (!quiet)
                SetStatus("No mods are linked to a repository in this runner yet.", "info");
            return;
        }

        IsBusy = true;
        var failed = 0;
        string? firstError = null;
        if (!quiet) Activity?.Invoke("scan");
        var groups = targets.GroupBy(RepoKey, StringComparer.OrdinalIgnoreCase).ToList();

        try
        {
            foreach (var group in groups)
            {
                var first = group.First();
                try
                {
                    var release = await _gitHub.GetLatestStableReleaseAsync(first.GitHubOwner!, first.GitHubRepo!, host: first.RepoHost);
                    _releaseCache[group.Key] = release;
                    foreach (var mod in group)
                        _manager.ApplyLatestReleaseInfo(mod.Id, release);
                }
                catch (Exception ex)
                {
                    foreach (var mod in group)
                        _manager.ApplyGitHubError(mod.Id, ex.Message);
                    failed++;
                    firstError ??= $"{RepoHosts.Label(first.RepoHost, first.GitHubOwner!, first.GitHubRepo!)}: {ex.Message}";
                }
            }

            var found = targets.Count(m => m.UpdateStatus == GitHubUpdateStatus.UpdateAvailable);
            await _manager.SaveAsync();
            Refresh();
            if (!quiet && found > 0) Activity?.Invoke("update");

            if (quiet)
            {
                if (found > 0)
                    SetStatus($"Hourly check: {found} mod update(s) available.", "success");
                BackgroundUpdatesFound?.Invoke(found);
                return;
            }

            if (failed > 0)
                SetStatus(firstError!, "error");
            else if (found > 0)
                SetStatus($"{found} mod update(s) available.", "success");
            else
                SetStatus(targets.Count == 1
                    ? $"'{targets[0].Name}' is up to date."
                    : $"Checked {targets.Count} GitHub-linked mod(s) from {groups.Count} repo(s). All up to date.", "success");
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private static void OpenUrl(string? url)
    {
        // Web links only: catalogue entries can't make this open a local file or program.
        ShellOpen.WebUrl(url);
    }

    // List releases for an arbitrary repo (used by runner install flow).
    public async Task<IReadOnlyList<GitHubReleaseInfo>?> ListReleasesForRepoAsync(string? host, string owner, string repo)
    {
        IsBusy = true;
        try
        {
            SetStatus($"Fetching releases for {RepoHosts.Label(host, owner, repo)}...", "info");
            var releases = await _gitHub.ListReleasesAsync(owner, repo, host: host);
            if (releases.Count == 0)
            {
                SetStatus($"{RepoHosts.Label(host, owner, repo)} has no releases.", "warning");
                return null;
            }
            SetStatus($"Found {releases.Count} release(s).", "info");
            return releases;
        }
        catch (Exception ex)
        {
            SetStatus(ex.Message, "error");
            return null;
        }
        finally { IsBusy = false; }
    }

    public async Task<bool> InstallRunnerFromRepoAsync(RunnerDefinition def, string destinationDir, string? tag)
    {
        if (!def.HasRepo)
        {
            SetStatus("This runner has no download source configured.", "error");
            return false;
        }

        IsBusy = true;
        string? tempRoot = null;
        try
        {
            var owner = def.RepoOwner!;
            var repo = def.RepoName!;
            var host = def.RepoHost;

            SetStatus($"Fetching {(tag is null ? "latest stable release" : $"release {tag}")} for {def.Name}...", "info");
            GitHubReleaseInfo release = tag is null
                ? await _gitHub.GetLatestStableReleaseAsync(owner, repo, host: host)
                : await _gitHub.GetReleaseByTagAsync(owner, repo, tag, host: host);

            if (release.Assets.Count == 0)
            {
                SetStatus($"Release {release.Tag} has no downloadable assets.", "error");
                return false;
            }

            var asset = PickRunnerAsset(release.Assets);
            if (asset is null)
            {
                SetStatus($"Could not pick a suitable download from {release.Tag}.", "error");
                return false;
            }

            tempRoot = Path.Combine(AppCache.TempRoot, "runner-install", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempRoot);

            SetStatus($"Downloading {asset.Name}...", "info");
            var downloadDir = Path.Combine(tempRoot, "dl");
            Directory.CreateDirectory(downloadDir);
            var downloadedPath = await _gitHub.DownloadAssetAsync(asset, downloadDir);

            Directory.CreateDirectory(destinationDir);

            if (IsArchive(downloadedPath))
            {
                SetStatus($"Extracting {asset.Name}...", "info");
                var extractDir = Path.Combine(tempRoot, "extracted");
                _gitHub.ExtractAllFiles(downloadedPath, extractDir);
                CopyExtractedTree(extractDir, destinationDir);
            }
            else
            {
                // Single-file asset (unlikely for a runner) — just drop it in.
                var name = Path.GetFileName(downloadedPath);
                File.Copy(downloadedPath, Path.Combine(destinationDir, name), overwrite: true);
            }

            // Register as a runner pointing at the destination.
            var ok = await RegisterInstalledRunnerAsync(def, destinationDir);
            if (ok && _manager.Config.Runners.FirstOrDefault(r => string.Equals(r.CatalogId, def.Id, StringComparison.OrdinalIgnoreCase)) is { } installed)
            {
                installed.InstalledVersion = release.Tag;
                await _manager.SaveAsync();
                Refresh();
            }
            if (ok)
                SetStatus($"{def.Name} {release.Tag} installed.", "success");
            return ok;
        }
        catch (Exception ex)
        {
            SetStatus($"Could not install {def.Name}: {ex.Message}", "error");
            return false;
        }
        finally
        {
            IsBusy = false;
            AppCache.DeleteTemp(tempRoot);
        }
    }

    public async Task<bool> RegisterInstalledRunnerAsync(RunnerDefinition def, string folder)
    {
        try
        {
            var full = Path.GetFullPath(folder);
            if (!Directory.Exists(full))
            {
                SetStatus("That folder does not exist.", "error");
                return false;
            }

            // If a runner for this runner def already exists, just point it at the folder.
            var existing = _manager.Config.Runners.FirstOrDefault(p =>
                string.Equals(p.CatalogId, def.Id, StringComparison.OrdinalIgnoreCase));
            if (existing is not null)
            {
                existing.CatalogId = def.Id;
                var found = _manager.SetRunnerDirectory(full, existing.Id);
                await _manager.SaveAsync();
                Refresh();
                SetStatus(found > 0 ? $"{def.Name} folder set and {found} existing mod(s) tracked." : $"{def.Name} folder set.", "success");
                return true;
            }

            // Create a new runner with the def's name, then set its directory.
            var runnerEntry = _manager.CreateRunner(def.Name, RunnerPlatform.Windows, ModFileKind.Windows);
            runnerEntry.CatalogId = def.Id;
            var adopted = _manager.SetRunnerDirectory(full, runnerEntry.Id);
            if (adopted > 0)
                SetStatus($"Added {def.Name} and tracked {adopted} existing mod(s).", "success");
            // Mark as not-custom so it reads as a "known" runner; but IsCustom is used for delete permission.
            // Keep IsCustom=false? Actually new runners default to IsCustom=true in CreateRunner; leave it.
            await _manager.SaveAsync();
            Refresh();
            return true;
        }
        catch (Exception ex)
        {
            SetStatus($"Could not register {def.Name}: {ex.Message}", "error");
            return false;
        }
    }

    private static GitHubReleaseAsset? PickRunnerAsset(IReadOnlyList<GitHubReleaseAsset> assets)
    {
        // Prefer an archive for this OS. On Linux prefer linux, on Windows prefer win; fall back to any archive.
        var archives = assets.Where(a => IsArchive(a.Name)).ToList();
        if (archives.Count == 0)
            return assets.Count == 1 ? assets[0] : null;

        if (OperatingSystem.IsWindows())
        {
            var win = archives.FirstOrDefault(a => a.Name.Contains("win", StringComparison.OrdinalIgnoreCase));
            if (win is not null) return win;
        }
        else
        {
            var linux = archives.FirstOrDefault(a => a.Name.Contains("linux", StringComparison.OrdinalIgnoreCase));
            if (linux is not null) return linux;
        }

        // Avoid source archives if there are other options.
        var nonSource = archives.FirstOrDefault(a => !a.Name.StartsWith("Source code", StringComparison.OrdinalIgnoreCase));
        return nonSource ?? archives[0];
    }

    private static void CopyExtractedTree(string extractDir, string destinationDir)
    {
        // If the archive has a single top-level folder, unwrap it (common pattern).
        var entries = Directory.GetFileSystemEntries(extractDir);
        string sourceRoot = extractDir;
        if (entries.Length == 1 && Directory.Exists(entries[0]))
            sourceRoot = entries[0];

        foreach (var dir in Directory.EnumerateDirectories(sourceRoot, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(sourceRoot, dir);
            Directory.CreateDirectory(Path.Combine(destinationDir, rel));
        }
        foreach (var file in Directory.EnumerateFiles(sourceRoot, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(sourceRoot, file);
            var dest = Path.Combine(destinationDir, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Copy(file, dest, overwrite: true);
        }
    }

    public async Task<DownloadPreview?> DownloadSelectedAssetAsync(ReleaseSelectionContext context, GitHubReleaseAsset asset)
    {
        IsBusy = true;
        string? tempRoot = null;
        try
        {
            Activity?.Invoke("download");
            SetStatus($"Downloading {asset.Name}…", "info");
            tempRoot = Path.Combine(AppCache.TempRoot, "downloads", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempRoot);

            // The README's install section is fetched alongside the download and shown in the install dialog.
            var installNotes = FetchInstallNotesAsync(context);

            // Settings > Storage: kept downloads go to the cache (and are reused); otherwise they're temporary.
            var keep = _manager.Config.KeepDownloads;
            var downloadDir = keep ? StoredDownloadDir(context) : tempRoot;
            var downloadedPath = await _gitHub.DownloadAssetAsync(asset, downloadDir);
            var files = new List<string> { downloadedPath };

            if (IsArchive(downloadedPath))
            {
                // Extract everything; the install dialog shows the archive's contents like a file explorer.
                var extractDir = Path.Combine(tempRoot, "extracted");
                _gitHub.ExtractAllFiles(downloadedPath, extractDir);
                // Unless downloads are kept, the archive is no longer needed once extracted; large ones would
                // otherwise sit in temp until the install ends.
                if (!keep)
                {
                    try { File.Delete(downloadedPath); } catch { /* the temp sweep removes it later */ }
                }
                files = InstallFileItemViewModel.ListChildren(extractDir).ToList();
                if (files.Count == 0)
                    throw new NotSupportedException($"The downloaded archive {asset.Name} is empty.");
            }

            SetStatus($"Downloaded {asset.Name}. Choose the files to install.", "info");
            return new DownloadPreview(
                context.Owner,
                context.Repo,
                context.Release.Tag,
                asset.Name,
                context.DisplayName,
                files,
                context.TargetModId,
                context.TargetModId is null ? null : LocationOf(context.TargetModId),
                context.Host,
                tempRoot,
                await installNotes);
        }
        catch (Exception ex)
        {
            AppCache.DeleteTemp(tempRoot);
            SetStatus(ex.Message, "error");
            return null;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task<ReadmeInstallSection?> FetchInstallNotesAsync(ReleaseSelectionContext context)
    {
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            return await _readmes.GetInstallSectionAsync(context.Host, context.Owner, context.Repo, cts.Token);
        }
        catch (Exception ex)
        {
            Log.Debug($"No README install notes for {context.Owner}/{context.Repo}: {ex.Message}");
            return null;
        }
    }

    private void Refresh()
    {
        var runnerEntry = _manager.ActiveRunner;
        RunnerDirectory = string.IsNullOrWhiteSpace(runnerEntry.RunnerDirectory) ? "Not configured" : runnerEntry.RunnerDirectory;
        InstallDirectory = _manager.InstallDirectoryDisplay;
        ActiveRunnerId = runnerEntry.Id;
        ActiveRunnerName = runnerEntry.Name;
        ActiveRunnerVersion = RunnerVersion.Of(runnerEntry) ?? string.Empty;
        IsViseCoreInstalled = _manager.HasViseCore;
        Theme = ThemeCatalog.Normalize(_manager.Config.Theme);
        CloseToTray = _manager.Config.CloseToTray;
        RefreshThemeSelection();

        var all = _manager.ListMods();
        ModsCount = all.Count(m => ModManager.IncludesLocation(m, ModLocation.Mods));
        PluginsCount = all.Count(m => ModManager.IncludesLocation(m, ModLocation.Plugins));
        ScriptsCount = all.Count(m => ModManager.IncludesLocation(m, ModLocation.Scripts));
        OnPropertyChanged(nameof(ShowViseTabs));

        if (!ShowViseTabs && SelectedLocation != ModLocation.Mods)
            SelectedLocation = ModLocation.Mods;
        CurrentFolder = _manager.TargetDirectoryDisplay(SelectedLocation);

        OnPropertyChanged(nameof(IsRunnerConfigured));
        OnPropertyChanged(nameof(ActiveFileKind));

        // The My Mods runner buttons follow the Runners tab's card order, so both tabs list the runners the same way.
        SyncRunnerCards();
        var cardOrder = RunnerCards.OfType<RunnerItemViewModel>().Select(c => c.Id).ToList();
        int CardIndex(string id) => cardOrder.IndexOf(id) is var at and >= 0 ? at : int.MaxValue;

        Runners.Clear();
        foreach (var p in _manager.ListRunners().OrderBy(r => CardIndex(r.Id)))
        {
            Runners.Add(new RunnerItemViewModel(
                p.Id,
                p.Name,
                p.RunnerDirectory,
                p.Platform,
                p.FileKind,
                string.Equals(p.Id, runnerEntry.Id, StringComparison.OrdinalIgnoreCase),
                p.IsCustom,
                RunnerRequirements.ErrorText(p)));
        }
        OnPropertyChanged(nameof(ActiveRunner));
        NotifyActiveRunnerErrors();

        ModsWithUpdates = all.Count(m => !m.VersionPinned && m.UpdateStatus == GitHubUpdateStatus.UpdateAvailable);
        RebuildModList(all);
    }

    private static bool MatchesSearch(ModEntry mod, string search) =>
        mod.Name.Contains(search, StringComparison.OrdinalIgnoreCase) ||
        (mod.GitHubOwner?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false) ||
        (mod.GitHubRepo?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false) ||
        mod.Files.Any(f => f.InstalledName.Contains(search, StringComparison.OrdinalIgnoreCase));

    private void RebuildModList(IReadOnlyList<ModEntry> all)
    {
        // Remember which folders are open across refreshes.
        foreach (var item in Mods)
        {
            if (item.IsExpanded) _expandedModIds.Add(item.Id);
            else _expandedModIds.Remove(item.Id);
        }

        var targetDir = IsRunnerConfigured ? _manager.TargetDirectoryDisplay(SelectedLocation) : null;

        Mods.Clear();
        foreach (var entry in VisibleMods(all))
            Mods.Add(CreateModRow(entry, targetDir, _expandedModIds.Contains(entry.Id)));

        OnPropertyChanged(nameof(HasMods));
        OnPropertyChanged(nameof(HasNoMods));
        UpdateToggleAll(all);
    }

    private IEnumerable<ModEntry> VisibleMods(IReadOnlyList<ModEntry> all)
    {
        var search = LibrarySearchText.Trim();
        return Sorted(all.Where(m => ModManager.IncludesLocation(m, SelectedLocation) && (search.Length == 0 || MatchesSearch(m, search))));
    }

    // The library table's columns that sort. Each starts in its natural order (enabled first, A to Z, highest version first,
    // up to date first, newest first); clicking the same header again reverses it. Ties always fall back to the name, A to Z.
    public static readonly string[] SortColumns = ["Enabled", "Name", "Version", "Status", "Updated"];

    private string SortColumn => SortColumns.Contains(_manager.Config.LibrarySort) ? _manager.Config.LibrarySort : "Name";
    public bool SortReversed => _manager.Config.LibrarySortDescending;
    public bool IsSortEnabled => SortColumn == "Enabled";
    public bool IsSortName => SortColumn == "Name";
    public bool IsSortVersion => SortColumn == "Version";
    public bool IsSortStatus => SortColumn == "Status";
    public bool IsSortUpdated => SortColumn == "Updated";

    private IEnumerable<ModEntry> Sorted(IEnumerable<ModEntry> mods)
    {
        var reversed = SortReversed;
        var byName = StringComparer.OrdinalIgnoreCase;
        IOrderedEnumerable<ModEntry> ordered = SortColumn switch
        {
            "Enabled" => reversed ? mods.OrderBy(m => m.Enabled) : mods.OrderByDescending(m => m.Enabled),
            // Mods without a version stay at the bottom either way.
            "Version" => reversed
                ? mods.OrderBy(m => string.IsNullOrWhiteSpace(m.DownloadedTag)).ThenBy(m => m.DownloadedTag, VersionComparer.Instance)
                : mods.OrderBy(m => string.IsNullOrWhiteSpace(m.DownloadedTag)).ThenByDescending(m => m.DownloadedTag, VersionComparer.Instance),
            "Status" => reversed ? mods.OrderByDescending(StatusRank) : mods.OrderBy(StatusRank),
            "Updated" => reversed ? mods.OrderBy(m => m.LastUpdatedAt) : mods.OrderByDescending(m => m.LastUpdatedAt),
            _ => reversed ? mods.OrderByDescending(m => m.Name, byName) : mods.OrderBy(m => m.Name, byName),
        };
        return SortColumn == "Name" ? ordered.ThenBy(m => m.Id) : ordered.ThenBy(m => m.Name, byName).ThenBy(m => m.Id);
    }

    // Compares version tags by their numbers, so v1.10 comes after v1.9: digits as numbers, anything else as text.
    private sealed class VersionComparer : IComparer<string?>
    {
        public static readonly VersionComparer Instance = new();

        public int Compare(string? a, string? b)
        {
            a = a?.Trim().TrimStart('v', 'V') ?? "";
            b = b?.Trim().TrimStart('v', 'V') ?? "";
            int i = 0, j = 0;
            while (i < a.Length && j < b.Length)
            {
                if (char.IsDigit(a[i]) && char.IsDigit(b[j]))
                {
                    var si = i; while (i < a.Length && char.IsDigit(a[i])) i++;
                    var sj = j; while (j < b.Length && char.IsDigit(b[j])) j++;
                    var na = a[si..i].TrimStart('0');
                    var nb = b[sj..j].TrimStart('0');
                    var byNumber = na.Length != nb.Length ? na.Length.CompareTo(nb.Length) : string.CompareOrdinal(na, nb);
                    if (byNumber != 0) return byNumber;
                }
                else
                {
                    var byChar = char.ToLowerInvariant(a[i]).CompareTo(char.ToLowerInvariant(b[j]));
                    if (byChar != 0) return byChar;
                    i++; j++;
                }
            }
            return (a.Length - i).CompareTo(b.Length - j);
        }
    }

    // Up to date, pinned, update available, check failed, not checked yet, not linked to a repository.
    private static int StatusRank(ModEntry mod) =>
        !mod.HasGitHubLink ? 5
        : mod.VersionPinned ? 1
        : mod.UpdateStatus switch
        {
            GitHubUpdateStatus.UpToDate or GitHubUpdateStatus.OlderThanDownloaded => 0,
            GitHubUpdateStatus.UpdateAvailable => 2,
            GitHubUpdateStatus.Error => 3,
            _ => 4
        };

    [RelayCommand]
    private async Task SortByAsync(string? column)
    {
        if (column is null || !SortColumns.Contains(column))
            return;
        _manager.SetLibrarySort(column, column == SortColumn && !SortReversed);
        foreach (var name in new[] { nameof(SortReversed), nameof(IsSortEnabled), nameof(IsSortName), nameof(IsSortVersion), nameof(IsSortStatus), nameof(IsSortUpdated) })
            OnPropertyChanged(name);
        RefreshModRows([]);   // moves the rows into the new order without recreating them
        await _manager.SaveAsync();
    }

    private ModItemViewModel CreateModRow(ModEntry entry, string? targetDir, bool expanded) =>
        new(entry, targetDir, expanded, SelectedLocation,
            location => IsRunnerConfigured ? _manager.TargetDirectoryDisplay(location) : null);

    // For enable/disable: rebuilds only the rows of the mods that changed and moves the others into place,
    // instead of recreating every row (and the runner list) the way Refresh does.
    private void RefreshModRows(IEnumerable<string> changedIds)
    {
        var all = _manager.ListMods();
        var wanted = VisibleMods(all).ToList();
        var shown = new HashSet<string>(Mods.Select(m => m.Id), StringComparer.OrdinalIgnoreCase);
        if (wanted.Count != Mods.Count || !wanted.All(e => shown.Contains(e.Id)))
        {
            RebuildModList(all);
            return;
        }

        var changed = new HashSet<string>(changedIds, StringComparer.OrdinalIgnoreCase);
        var targetDir = IsRunnerConfigured ? _manager.TargetDirectoryDisplay(SelectedLocation) : null;
        for (var i = 0; i < wanted.Count; i++)
        {
            var entry = wanted[i];
            var current = i;
            while (!string.Equals(Mods[current].Id, entry.Id, StringComparison.OrdinalIgnoreCase))
                current++;

            if (changed.Contains(entry.Id))
            {
                var expanded = Mods[current].IsExpanded;
                Mods.RemoveAt(current);
                Mods.Insert(i, CreateModRow(entry, targetDir, expanded));
            }
            else if (current != i)
                Mods.Move(current, i);
        }

        UpdateToggleAll(all);
    }

    private void UpdateToggleAll(IReadOnlyList<ModEntry> all)
    {
        // The header checkbox covers the whole tab (not just search results), like Enable/Disable All.
        var toggleable = all.Where(m => !m.ManagedByInstaller && ModManager.IncludesLocation(m, SelectedLocation)).ToList();
        CanToggleAll = toggleable.Count > 0;
        AllModsEnabled = toggleable.Count > 0 && toggleable.All(m => m.Enabled) ? true
            : toggleable.Any(m => m.Enabled) ? null
            : false;
        // Raised even when unchanged, so a click that changed nothing is put back.
        OnPropertyChanged(nameof(AllModsEnabled));
        OnPropertyChanged(nameof(AllModsTip));
    }

    public bool? AllModsEnabled { get; private set; } = false;

    [ObservableProperty]
    private bool _canToggleAll;

    public string AllModsTip => AllModsEnabled == true ? "Disable all" : AllModsEnabled == null ? "Some are on: click to disable all" : "Enable all";

    // Every message the status bar shows is also logged, so the log reads as a history of what happened.
    // toast: false keeps the message in the status bar only (routine results like enabling a mod).
    private void SetStatus(string message, string kind, bool toast = true)
    {
        if (kind == "error")
            Log.Warn($"Status: {message}");
        else
            Log.Info($"Status: {message}");

        StatusMessage = message;
        StatusKind = kind;
        if (toast)
            Notice?.Invoke(message, kind);
    }
}
