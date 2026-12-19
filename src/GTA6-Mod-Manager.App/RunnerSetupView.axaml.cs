using Avalonia.Controls;
using Avalonia.Rendering.Composition;
using Avalonia.Threading;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Gta6ModManager.App.Services;
using Gta6ModManager.App.ViewModels;
using Gta6ModManager.Core.Models;
using Gta6ModManager.Core.Services;

namespace Gta6ModManager.App;

// The runner setup form: shown in the Add Runner dialogue (RunnerSetupWindow) and in the Runners tab's side panel.
public partial class RunnerSetupView : UserControl
{
    private readonly MainWindowViewModel _vm;
    private readonly RunnerItemViewModel? _existing;
    // Null until the user picks one: a new runner doesn't start with Windows selected, and saving needs a choice.
    private RunnerPlatform? _platform;
    private RunnerPlatform PlatformOrDefault => _platform ?? (OperatingSystem.IsWindows() ? RunnerPlatform.Windows : RunnerPlatform.LinuxProton);
    // Windows and Proton runners load Windows mods; only native Linux runners load Linux files.
    private ModFileKind FileKind => ModFileKind.Windows;
    private string? _runnerDirectory;

    // The last name we filled in from the runner folder. While the name box still holds it,
    // picking another folder replaces it; once the user types their own name, we leave it alone.
    private string? _autoName;

    // Raised when Save (true) or Cancel (false) is pressed.
    public event Action<bool>? Completed;

    // The Runners tab's side panel: the name is the big heading with a pencil to edit it, the explanatory lines and the
    // name box are left out, and (for an existing runner) the path to its executable is shown below the game folder.
    public void UsePanelLayout(bool showExePath)
    {
        IntroText.IsVisible = false;
        NameRow.IsVisible = false;
        PlatformHelpText.IsVisible = false;
        HeadingText.FontSize = 30;
        RenameButton.IsVisible = true;
        DeleteButton.IsVisible = _existing is { IsCustom: true };

        void ShowName() => HeadingText.Text = string.IsNullOrWhiteSpace(RunnerNameBox.Text) ? "New runner" : RunnerNameBox.Text.Trim();
        ShowName();
        RunnerNameBox.TextChanged += (_, _) => ShowName();

        ExeSection.IsVisible = showExePath;
        if (showExePath)
        {
            // An existing runner's saved path and choices; a new runner's are filled in from its folder and saved with it.
            if (_existing is not null)
            {
                RunnerExeBox.Text = _vm.GetRunnerExePath(_existing.Id);
                _exeCustom = _vm.GetRunnerExeCustom(_existing.Id);
                _useLauncher = _vm.GetUseLauncher(_existing.Id);
            }
            RefreshExeUi();
        }

        Required.RefreshAll(this);
    }

    private async void OnDeleteRunnerClick(object? sender, RoutedEventArgs e)
    {
        if (_existing is not { IsCustom: true })
            return;

        var confirm = new ConfirmWindow(
            "Delete runner",
            $"Delete '{RunnerNameBox.Text?.Trim() ?? _existing.Name}' and its tracked mod list? Files in the runner's game folder will not be deleted.",
            "Delete Runner");
        if (!await confirm.ShowDialog<bool>((Window)TopLevel.GetTopLevel(this)!))
            return;

        if (await _vm.DeleteRunnerAsync(_existing.Id))
            Completed?.Invoke(false);
    }

    private void OnRenameClick(object? sender, RoutedEventArgs e) => StartRename();

    internal void StartRename()
    {
        if (NameEditBox.IsVisible)
            return;

        NameEditBox.Text = RunnerNameBox.Text;
        HeadingRow.IsVisible = false;
        NameEditBox.IsVisible = true;
        NameEditBox.Focus();
        NameEditBox.SelectAll();
    }

    // Applies the new name straight away for a runner that already exists, so the card, My Mods and Browse show it
    // without pressing Save. A name that can't be used (empty, taken) is put back.
    private async void EndRename()
    {
        if (!NameEditBox.IsVisible)
            return;

        var previous = RunnerNameBox.Text;
        var name = NameEditBox.Text?.Trim();
        NameEditBox.IsVisible = false;
        HeadingRow.IsVisible = true;

        if (string.IsNullOrWhiteSpace(name) || name == previous)
            return;

        RunnerNameBox.Text = name;
        if (_existing is null)
            return;

        if (!await _vm.RenameRunnerAsync(_existing.Id, name))
            RunnerNameBox.Text = previous;
    }

    private void OnNameEditLostFocus(object? sender, RoutedEventArgs e) => EndRename();

    private void OnNameEditKeyDown(object? sender, Avalonia.Input.KeyEventArgs e)
    {
        if (e.Key == Avalonia.Input.Key.Enter)
        {
            EndRename();
            e.Handled = true;
        }
    }

    // ---- Path to the runner exe (side panel) ----

    private async void OnBrowseRunnerExeClick(object? sender, RoutedEventArgs e)
    {
        var storage = TopLevel.GetTopLevel(this)!.StorageProvider;
        var start = RunnerExeBox.Text is { Length: > 0 } current ? Path.GetDirectoryName(current) : _runnerDirectory;
        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose the runner executable",
            AllowMultiple = false,
            SuggestedStartLocation = start is not null && Directory.Exists(start) ? await storage.TryGetFolderFromPathAsync(start) : null,
            FileTypeFilter = [new FilePickerFileType("Executable") { Patterns = ["*.exe"] }, FilePickerFileTypes.All]
        });
        if (files.Count > 0 && files[0].TryGetLocalPath() is { } path)
        {
            RunnerExeBox.Text = path;
            await CommitRunnerExeAsync();
        }
    }

    private async void OnRunnerExeCommit(object? sender, RoutedEventArgs e) => await CommitRunnerExeAsync();

    private async void OnRunnerExeKeyDown(object? sender, Avalonia.Input.KeyEventArgs e)
    {
        if (e.Key == Avalonia.Input.Key.Enter)
            await CommitRunnerExeAsync();
    }

    // Saves the typed or chosen path to the runner and says whether the file exists. For a known runner, a path other than
    // the detected one becomes the user's own; an empty one goes back to the detected exe.
    private async Task CommitRunnerExeAsync()
    {
        var text = RunnerExeBox.Text?.Trim() ?? string.Empty;
        // Filled in by us from a folder that isn't saved yet: not the user's choice.
        if (text == _autoExe)
            return;

        if (_existing is not null)
        {
            if (text != _vm.GetRunnerExePath(_existing.Id))
            {
                await _vm.SetRunnerExePathAsync(_existing.Id, text);
                RunnerExeBox.Text = _vm.GetRunnerExePath(_existing.Id);
                ProtonCommandBox.Text = _vm.GetProton(_existing.Id).Command;
            }
            _exeCustom = _vm.GetRunnerExeCustom(_existing.Id);
        }
        else
        {
            // A runner that doesn't exist yet keeps the path until it is saved.
            var detected = _known?.ExeFor(_useLauncher);
            _exeCustom = detected is not null && text.Length > 0 && text != detected;
            if (detected is not null && text.Length == 0)
                RunnerExeBox.Text = detected;
        }

        RefreshExeUi();
    }

    // ---- Known runners: detected exe, and starting the launcher or the executable ----

    private KnownRunner? _known;
    private bool _useLauncher;
    private bool _exeCustom;
    // The path last filled in from the folder (not typed), so leaving the box doesn't save it as the user's own.
    private string? _autoExe;

    private async void OnStartWithClick(object? sender, RoutedEventArgs e)
    {
        var useLauncher = ReferenceEquals(sender, LauncherButton);
        if (useLauncher == _useLauncher)
            return;
        _useLauncher = useLauncher;

        if (_existing is not null && string.Equals(_runnerDirectory, _existing.RunnerDirectory, StringComparison.Ordinal))
        {
            await _vm.SetUseLauncherAsync(_existing.Id, useLauncher);
            RunnerExeBox.Text = _vm.GetRunnerExePath(_existing.Id);
            _exeCustom = _vm.GetRunnerExeCustom(_existing.Id);
            _autoExe = null;
        }
        else
        {
            FillDetectedExe();
        }

        RefreshExeUi();
        AutoFillCommand();
        if (_existing is not null && string.Equals(_runnerDirectory, _existing.RunnerDirectory, StringComparison.Ordinal))
            await CommitProtonAsync();
    }

    // Shows Microsoft's license first; only "Accept and install" runs VODKA's setup.sh --install-compiler.
    private async void OnInstallCompilerClick(object? sender, RoutedEventArgs e)
    {
        if (_known?.Id != "vodka" || TopLevel.GetTopLevel(this) is not Window owner)
            return;
        var vodkaExe = _known.GameExe;

        var confirm = new ConfirmWindow(
            "Install Microsoft's shader compiler?",
            "VODKA needs d3dcompiler_47.dll from the Microsoft Windows SDK, which it isn't allowed to ship. " +
            "This runs VODKA's own setup script: it downloads the SDK cabinet from download.microsoft.com, checks the SHA-256 " +
            "of the cabinet and of the DLL, and puts d3dcompiler_47.dll next to vodka.exe.\n\n" +
            $"The file is covered by the Microsoft Windows SDK license. Review it before you continue:\n{VodkaLaunch.SdkLicenseUrl}",
            "Accept and install",
            "Cancel");
        if (await confirm.ShowDialog<bool?>(owner) != true)
            return;

        InstallCompilerButton.IsEnabled = false;
        ShowCompilerStatus("Downloading the shader compiler from Microsoft...", null);
        try
        {
            var (ok, output) = await VodkaLaunch.InstallCompilerAsync(vodkaExe);
            var lastLine = output.Split('\n', StringSplitOptions.RemoveEmptyEntries).LastOrDefault()?.Trim();
            ShowCompilerStatus(ok
                ? "Shader compiler installed. Play can start VODKA's executable now."
                : $"The shader compiler wasn't installed: {lastLine ?? "the setup script failed"}", ok ? "success" : "error");
        }
        catch (Exception ex)
        {
            ShowCompilerStatus($"The shader compiler wasn't installed: {ex.Message}", "error");
        }
        finally
        {
            InstallCompilerButton.IsEnabled = true;
            RefreshExeUi();
            _vm.RefreshPlayState();
        }
    }

    private void ShowCompilerStatus(string text, string? kind)
    {
        CompilerStatus.Text = text;
        CompilerStatus.Classes.Set("success", kind == "success");
        CompilerStatus.Classes.Set("error", kind == "error");
        CompilerStatus.Classes.Set("muted", kind is null);
        CompilerStatus.IsVisible = true;
    }

    private async void OnUseDetectedExeClick(object? sender, RoutedEventArgs e)
    {
        _exeCustom = false;
        if (_existing is not null && string.Equals(_runnerDirectory, _existing.RunnerDirectory, StringComparison.Ordinal))
        {
            await _vm.SetRunnerExePathAsync(_existing.Id, null);
            RunnerExeBox.Text = _vm.GetRunnerExePath(_existing.Id);
            ProtonCommandBox.Text = _vm.GetProton(_existing.Id).Command;
            _exeCustom = _vm.GetRunnerExeCustom(_existing.Id);
        }
        else
        {
            FillDetectedExe();
        }

        RefreshExeUi();
    }

    // A folder that isn't saved yet (a new runner, or another folder for this one): show the exe it would start. The
    // runner's own choice is saved when Save is pressed; the manager then fills in the same exe.
    private void FillDetectedExe()
    {
        if (_exeCustom || _known is null)
            return;
        _autoExe = _known.ExeFor(_useLauncher);
        RunnerExeBox.Text = _autoExe;
        AutoFillCommand();
    }

    private void RefreshExeUi()
    {
        var wasKnown = _known is not null;
        _known = KnownRunners.Detect(_runnerDirectory);
        var known = _known;

        KnownRunnerPanel.IsVisible = known is not null;
        StartWithButtons.IsVisible = known?.HasLauncher == true;
        MarkSelected(DirectButton, !_useLauncher || known?.HasLauncher != true);
        MarkSelected(LauncherButton, _useLauncher && known?.HasLauncher == true);

        CompilerPanel.IsVisible = known?.Id == "vodka" && !_useLauncher && _platform == RunnerPlatform.LinuxProton
                                  && VodkaLaunch.NeedsCompiler(known.GameExe);

        if (known is not null)
        {
            var exe = RunnerExeBox.Text?.Trim() ?? string.Empty;
            DetectedText.Text = _exeCustom
                ? $"Detected {known.Name}, but Play starts the exe you set: {Path.GetFileName(exe)}."
                : known.Id == "vodka" && !_useLauncher && !OperatingSystem.IsWindows() && _platform == RunnerPlatform.LinuxProton
                    && File.Exists(Path.Combine(Path.GetDirectoryName(known.GameExe)!, "linux", "run.sh"))
                    ? $"Detected {known.Name}. Play runs VODKA's linux/run.sh on {Path.GetFileName(known.GameExe)} with the game folder and settings from VODKA's launcher, without opening it."
                : RunnerLauncher.IsNativeExecutable(known.ExeFor(_useLauncher))
                    ? $"Detected {known.Name}. Play starts {Path.GetFileName(known.ExeFor(_useLauncher))}, its native Linux launcher, without Proton."
                    : $"Detected {known.Name}. Play starts {Path.GetFileName(known.ExeFor(_useLauncher))}.";
            ExeBox.Header = _exeCustom ? "PATH TO RUNNER EXE (YOUR OWN)" : "PATH TO RUNNER EXE (DETECTED)";
            // Folded away once a known runner is found; the user can still open it.
            if (!wasKnown)
                ExeBox.IsExpanded = false;
        }
        else
        {
            ExeBox.Header = "PATH TO RUNNER EXE";
            ExeBox.IsExpanded = true;
        }

        UseDetectedButton.IsVisible = known is not null && _exeCustom;
        var text = RunnerExeBox.Text?.Trim() ?? string.Empty;
        RunnerExeStatus.IsVisible = text.Length > 0 && !File.Exists(text);
        RunnerExeStatus.Text = "No file exists at this path.";
        Required.RefreshAll(this);
    }

    // ---- Proton (Linux runners played through Proton) ----

    private sealed record ProtonChoice(string Name, string? Path)
    {
        public bool IsCustom => Path is null;
        public override string ToString() => Name;
    }

    private string? _protonPath;
    private bool _fillingProton;

    // Lists the Proton installations found on this computer, then "Custom…". The chosen path is selected, added as
    // its own entry when it isn't one of the found ones.
    private void FillProtonChoices()
    {
        var choices = OperatingSystem.IsLinux()
            ? ProtonLocator.Find().Select(p => new ProtonChoice(p.Name, p.Path)).ToList()
            : [];
        var selected = choices.FirstOrDefault(c => c.Path == _protonPath);
        if (selected is null && !string.IsNullOrEmpty(_protonPath))
        {
            selected = new ProtonChoice($"{Path.GetFileName(_protonPath.TrimEnd('/'))} (custom)", _protonPath);
            choices.Insert(0, selected);
        }
        choices.Add(new ProtonChoice("Custom…", null));

        _fillingProton = true;
        ProtonCombo.ItemsSource = choices;
        ProtonCombo.SelectedItem = selected;
        _fillingProton = false;

        ProtonPathText.IsVisible = !string.IsNullOrEmpty(_protonPath);
        ProtonPathText.Text = _protonPath;
        Required.Refresh(ProtonCombo);
    }

    private async void OnProtonSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_fillingProton || ProtonCombo.SelectedItem is not ProtonChoice choice)
            return;

        if (!choice.IsCustom)
        {
            _protonPath = choice.Path;
            FillProtonChoices();
            AutoFillCommand();
            await CommitProtonAsync();
            return;
        }

        await PickProtonFolderAsync();
    }

    // Chooses a Proton folder by hand (the "Custom…" entry and the folder button share this).
    private async Task PickProtonFolderAsync()
    {
        var storage = TopLevel.GetTopLevel(this)?.StorageProvider;
        var folders = storage is null ? [] : await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Choose the Proton folder",
            AllowMultiple = false
        });
        var picked = folders.Count > 0 && folders[0].TryGetLocalPath() is not null;
        if (picked)
            _protonPath = folders[0].TryGetLocalPath();

        // Cancelled: back to what was chosen before. Chosen: it becomes its own entry.
        FillProtonChoices();
        if (picked)
            AutoFillCommand();
        await CommitProtonAsync();
    }

    // The folder button: opens the chosen Proton's folder, or chooses one when none is chosen yet.
    private async void OnProtonFolderClick(object? sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrEmpty(_protonPath) && Directory.Exists(_protonPath))
            ShellOpen.Folder(_protonPath);
        else
            await PickProtonFolderAsync();
    }

    private async void OnProtonEnvCommit(object? sender, EventArgs e) => await CommitProtonAsync();

    private async void OnProtonCommandCommit(object? sender, RoutedEventArgs e) => await CommitProtonAsync();

    private async void OnProtonCommandKeyDown(object? sender, Avalonia.Input.KeyEventArgs e)
    {
        if (e.Key == Avalonia.Input.Key.Enter)
            await CommitProtonAsync();
    }

    // Writes a umu-launcher command for the chosen Proton version and the runner exe.
    private async void OnAutoCompleteCommandClick(object? sender, RoutedEventArgs e)
    {
        var exe = RunnerExeBox.Text?.Trim();
        string? problem = null;
        if (string.IsNullOrEmpty(_protonPath))
            problem = "Choose a Proton version first.";
        else if (string.IsNullOrEmpty(exe))
            problem = "Enter the path to the runner exe first.";

        ProtonCommandStatus.IsVisible = problem is not null;
        ProtonCommandStatus.Text = problem;
        if (problem is not null)
        {
            // Say what is missing, and mark the command (and the version, when that is the problem) as being in error.
            Required.Flag(ProtonCommandBox);
            if (string.IsNullOrEmpty(_protonPath))
                Required.Flag(ProtonCombo);
            return;
        }

        _autoCommand = BuildCommand(exe!);
        ProtonCommandBox.Text = _autoCommand;
        EnsureEnvironment();
        Required.Refresh(ProtonCommandBox);
        await CommitProtonAsync();
    }

    // The command the button last wrote. Picking a Proton version replaces the command only while it is empty or still
    // this one, so a command the user edited is never overwritten.
    private string? _autoCommand;

    private void AutoFillCommand()
    {
        var exe = RunnerExeBox.Text?.Trim();
        var current = ProtonCommandBox.Text?.Trim();
        if (string.IsNullOrEmpty(_protonPath))
            return;

        // The environment follows the chosen version even when the command was edited by hand.
        EnsureEnvironment();
        if (string.IsNullOrEmpty(exe) || (!string.IsNullOrEmpty(current) && current != _autoCommand && !IsDefaultCommand(current)))
            return;

        _autoCommand = BuildCommand(exe);
        ProtonCommandBox.Text = _autoCommand;
        ProtonCommandStatus.IsVisible = false;
    }

    // The command itself: umu-launcher on the runner exe. PROTONPATH, GAMEID and the Wine DLL override live in the environment box.
    // larp-more-better is launched through its launcher under Proton: launcher mode runs the launcher; game-exe mode runs it with --play.
    private string BuildCommand(string exe)
    {
        if (_known?.Id == "larp-more-better" && _known.LauncherExe is { Length: > 0 } launcher)
            return _useLauncher ? RunnerLauncher.DefaultProtonCommand(launcher) : RunnerLauncher.DefaultProtonCommand(launcher) + " --play";
        // A native launcher (vodka-launcher) doesn't use the command: keep it on the game exe, ready for Executable mode.
        if (_known is not null && RunnerLauncher.IsNativeExecutable(exe))
            return RunnerLauncher.DefaultProtonCommand(_known.GameExe);
        return RunnerLauncher.DefaultProtonCommand(exe);
    }

    // A command this form writes automatically: plain umu-run on one exe, or the larp launcher with/without --play.
    private bool IsDefaultCommand(string command)
    {
        if (command.StartsWith("umu-run \"", StringComparison.Ordinal) && command.EndsWith('"') && command.Count(c => c == '"') == 2)
            return true;
        if (_known?.Id == "larp-more-better" && _known.LauncherExe is { Length: > 0 } launcher)
        {
            var launcherCmd = RunnerLauncher.DefaultProtonCommand(launcher);
            return command == launcherCmd || command == launcherCmd + " --play";
        }
        return false;
    }

    // Puts PROTONPATH, GAMEID (and, when VISE is installed, the xinput1_4 DLL override) into the environment box. Each appears once:
    // an existing line is updated in place, duplicates are dropped, and every other line the user wrote is left alone.
    private void EnsureEnvironment()
    {
        var lines = (ProtonEnvBox.Text ?? string.Empty).Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Trim().Length > 0).ToList();

        Upsert("PROTONPATH", _ => Quote(_protonPath!));
        Upsert("GAMEID", old => old.Trim().Length > 0 ? old : "0");   // umu needs one; a value the user set is kept
        if (ModManager.HasViseCoreIn(_runnerDirectory))
            Upsert("WINEDLLOVERRIDES", old =>
            {
                // Keep whatever overrides the user already has; add ours only if it isn't there.
                var current = old.Trim().Trim('"');
                if (current.Contains("xinput1_4", StringComparison.OrdinalIgnoreCase))
                    return old;
                return "\"" + (current.Length == 0 ? "xinput1_4=n,b" : current.TrimEnd(';') + ";xinput1_4=n,b") + "\"";
            });

        ProtonEnvBox.Text = string.Join('\n', lines);

        void Upsert(string key, Func<string, string> value)
        {
            var at = lines.FindIndex(l => l.TrimStart().StartsWith(key + "=", StringComparison.Ordinal));
            if (at < 0)
            {
                lines.Add(key + "=" + value(string.Empty));
                return;
            }

            var old = lines[at][(lines[at].IndexOf('=') + 1)..];
            lines[at] = key + "=" + value(old);
            for (var k = lines.Count - 1; k > at; k--)
                if (lines[k].TrimStart().StartsWith(key + "=", StringComparison.Ordinal))
                    lines.RemoveAt(k);
        }
    }

    private static string QuoteIfNeeded(string value) =>
        value.Length == 0 || value.Any(c => char.IsWhiteSpace(c) || c is '"' or '\'' or '$') ? Quote(value) : value;

    private static string Quote(string value) => "\"" + value.Replace("\"", "\\\"") + "\"";

    // An existing runner saves straight away; a new one keeps the values until it is saved.
    private async Task CommitProtonAsync()
    {
        if (_existing is not null)
            await _vm.SetProtonAsync(_existing.Id, _protonPath, ProtonCommandBox.Text, ProtonEnvBox.Text);
    }

    // An existing runner saves the switch straight away; a new one when it is saved.
    private async void OnProtonDebugChanged(object? sender, RoutedEventArgs e)
    {
        if (!_fillingProton && _existing is not null)
            await _vm.SetProtonDebugLogAsync(_existing.Id, ProtonDebugBox.IsChecked == true);
    }

    // Shows the Proton section for a Proton runner and hides it otherwise.
    private void UpdateProtonSection() => ProtonSection.IsVisible = _platform == RunnerPlatform.LinuxProton;

    public string? SuggestedTitle { get; private set; }

    public RunnerSetupView() : this(new MainWindowViewModel())
    {
    }

    // Guided mode (first start): speech bubbles beside each field explain what to do, step by step.
    private readonly bool _guided;
    private bool _platformConfirmed;

    public RunnerSetupView(MainWindowViewModel vm, RunnerItemViewModel? existing = null, bool guided = false)
    {
        InitializeComponent();
        Required.SetIndicator(PlatformButtons, PlatformAlert);
        _vm = vm;
        _existing = existing;

        // A brand new runner starts with no red: a field's error appears once the user has been in it and left, or on Save.
        // An existing runner shows its errors straight away.
        if (existing is null)
            foreach (var field in new Control[] { RunnerPathBox, RunnerExeBox, PlatformButtons, ProtonCombo, ProtonCommandBox })
                Required.SetIsQuiet(field, true);
        _guided = guided;

        if (existing is not null)
        {
            HeadingText.Text = $"{existing.Name} settings";
            if (_vm.GetRunnerVersion(existing.Id) is { } version)
            {
                VersionText.Text = version;
                VersionText.IsVisible = true;
            }
            RunnerNameBox.Text = existing.Name;
            _platform = existing.Platform;
            (_protonPath, var savedCommand, var savedEnv) = _vm.GetProton(existing.Id);
            ProtonCommandBox.Text = savedCommand;
            ProtonEnvBox.Text = savedEnv ?? string.Empty;
            _fillingProton = true;
            ProtonDebugBox.IsChecked = _vm.GetProtonDebugLog(existing.Id);
            _fillingProton = false;
            _runnerDirectory = existing.RunnerDirectory;

            // A runner that never had a runner (e.g. the initial "Default") still gets its name from the folder.
            if (string.IsNullOrWhiteSpace(existing.RunnerDirectory))
            {
                _autoName = existing.Name;
                HeadingText.Text = "Set up your runner";

                if (guided)
                    _platform = OperatingSystem.IsWindows() ? RunnerPlatform.Windows : RunnerPlatform.LinuxProton;
            }
        }
        else
        {
            // A new runner starts out called "New runner", with no operating system chosen; choosing a folder doesn't rename it.
            RunnerNameBox.Text = UniqueName("New runner");
        }

        if (guided)
            SetUpGuide();

        RefreshRunnerUi();
        RefreshSelectionUi();
        RunnerNameBox.TextChanged += (_, _) => RefreshGuide();

        // Required fields are checked once the form is on screen (hidden ones don't count), then live as they change.
        ProtonEnvBox.Committed += OnProtonEnvCommit;
        FillProtonChoices();
        UpdateProtonSection();
        AttachedToVisualTree += (_, _) => Required.RefreshAll(this);

    }

    private async void OnBrowseRunnerClick(object? sender, RoutedEventArgs e)
    {
        var folders = await TopLevel.GetTopLevel(this)!.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Select runner directory",
            AllowMultiple = false
        });

        var path = folders.FirstOrDefault()?.TryGetLocalPath();
        if (string.IsNullOrWhiteSpace(path))
            return;

        _runnerDirectory = Path.GetFullPath(path);

        var currentName = RunnerNameBox.Text?.Trim();
        if (string.IsNullOrWhiteSpace(currentName) || string.Equals(currentName, _autoName, StringComparison.Ordinal))
        {
            _autoName = UniqueName(NameFromRunner(_runnerDirectory));
            RunnerNameBox.Text = _autoName;
        }

        HideError();
        RefreshRunnerUi();
        if (ExeSection.IsVisible)
        {
            RefreshExeUi();
            FillDetectedExe();
            RefreshExeUi();
        }
    }

    internal static string NameFromRunner(string runnerDirectory)
    {
        var trimmed = runnerDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var name = Path.GetFileName(trimmed);

        // If the user picked the mods folder itself, name the runner after its parent.
        if (string.Equals(name, "mods", StringComparison.OrdinalIgnoreCase))
            name = Path.GetFileName(Path.GetDirectoryName(trimmed) ?? string.Empty);

        return string.IsNullOrWhiteSpace(name) ? "Runner" : name;
    }

    private string UniqueName(string baseName)
    {
        bool Taken(string candidate) => _vm.Runners.Any(p =>
            !string.Equals(p.Id, _existing?.Id, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(p.Name, candidate, StringComparison.OrdinalIgnoreCase));

        if (!Taken(baseName))
            return baseName;

        for (var i = 2; ; i++)
        {
            var candidate = $"{baseName} ({i})";
            if (!Taken(candidate))
                return candidate;
        }
    }

    private void RefreshRunnerUi()
    {
        RunnerPathBox.Text = _runnerDirectory ?? string.Empty;
        if (_runnerDirectory is { } runner && Directory.Exists(runner))
        {
            ModsPathText.Text = string.Join(Environment.NewLine, Enum.GetValues<ModLocation>().Select(location =>
            {
                try
                {
                    var path = ModManager.PreviewDirectory(runner, location);
                    var exists = Directory.Exists(path);
                    if (File.Exists(path)) return $"{path} — blocked by a file";
                    var probe = Path.Combine(exists ? path : runner, $".write-check-{Guid.NewGuid():N}");
                    using var stream = new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
                    return $"{path} — {(exists ? "writable" : "can be created")}";
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    return $"{ModManager.LocationFolderName(location)} — {ex.Message}";
                }
            }));
        }
        RefreshViseUi();
    }

    private bool _viseRunning;

    // The VISE installer runs in an external terminal, so the host window calls this when the user comes back.
    public void RefreshViseUi()
    {
        if (_viseRunning)
            return;

        var hasRunner = !string.IsNullOrWhiteSpace(_runnerDirectory) && Directory.Exists(_runnerDirectory);
        var installed = hasRunner && ModManager.HasViseCoreIn(_runnerDirectory);

        ViseStatusText.Text = !hasRunner
            ? "Choose a runner directory to check for VISE Core."
            : installed
                ? "VISE Core found in the runner directory."
                : "VISE Core not found. The Windows installer will be used.";

        InstallViseButton.IsVisible = hasRunner && !installed;
        InstallViseButton.IsEnabled = !_vm.IsBusy;
        UninstallViseButton.IsVisible = hasRunner && installed;
        UninstallViseButton.IsEnabled = !_vm.IsBusy;        RefreshGuide();
    }

    private void OnPlatformClick(object? sender, RoutedEventArgs e)
    {
        _platform = ReferenceEquals(sender, WindowsButton)
            ? RunnerPlatform.Windows
            : RunnerPlatform.LinuxProton;

        _platformConfirmed = true;
        UpdateProtonSection();
        HideError();
        RefreshSelectionUi();
        RefreshViseUi();
    }

    private void RefreshSelectionUi()
    {
        MarkSelected(WindowsButton, _platform == RunnerPlatform.Windows);
        MarkSelected(ProtonButton, _platform == RunnerPlatform.LinuxProton);
        Required.RefreshAll(this);
        RefreshGuide();
    }

    // ---- Guided setup ----

    private void SetUpGuide()
    {
        SuggestedTitle = "Welcome to GTA 6 Mod Manager";
        Width = 960;
        Height = 800;
        MinWidth = 900;
        HeadingText.Text = "Welcome! Let's set up your first runner";
        IntroText.Text = "A runner is one game folder with its own platform and list of mods. Follow the bubbles on the right; it takes about a minute.";
        CancelButton.Content = "Skip for now";
        SaveButton.Content = "Save and start";

        RunnerBubble.Step = "Step 1";
        RunnerBubble.Title = "Pick your runner folder";
        RunnerBubble.Body = "Click the folder button and choose the folder the game's runner lives in.";

        NameBubble.Step = "Step 2";
        NameBubble.Title = "Name this runner";
        NameBubble.Body = "Filled in from the folder name. Change it if you like.";

        PlatformBubble.Step = "Step 3";
        PlatformBubble.Title = "Which system runs it?";
        PlatformBubble.Body = OperatingSystem.IsWindows()
            ? "Click Windows to confirm."
            : "Click Linux (Proton) if you play the Windows version through Steam Proton or Wine.";

        ViseBubble.Step = "Optional";
        ViseBubble.Title = "Install VISE";
        ViseBubble.Body = "A plugin loader that adds plugins and Luau scripts. Many mods need it.";

        foreach (var bubble in new[] { RunnerBubble, NameBubble, PlatformBubble, ViseBubble })
            bubble.IsVisible = true;

        // Same bubble column width in every row, so the cards line up.
        foreach (var bubble in new[] { RunnerBubble, NameBubble, PlatformBubble, ViseBubble })
        {
            if (bubble.Parent is Grid row && row.ColumnDefinitions.Count > 1)
                row.ColumnDefinitions[1].Width = new GridLength(282);
        }
        FinishBubble.IsVisible = true;
    }

    private void RefreshGuide()
    {
        if (!_guided)
            return;

        var runnerDone = !string.IsNullOrWhiteSpace(_runnerDirectory) && Directory.Exists(_runnerDirectory);
        var nameDone = runnerDone && !string.IsNullOrWhiteSpace(RunnerNameBox.Text);
        var platformDone = nameDone && _platformConfirmed;
        var viseInstalled = runnerDone && ModManager.HasViseCoreIn(_runnerDirectory);

        RunnerBubble.SetState(current: !runnerDone, done: runnerDone);
        NameBubble.SetState(current: runnerDone && !nameDone, done: nameDone);
        PlatformBubble.SetState(current: nameDone && !platformDone, done: platformDone);
        ViseBubble.SetState(current: platformDone && !viseInstalled, done: viseInstalled);
        ViseBubble.Title = viseInstalled ? "VISE is installed" : "Install VISE";

        var ready = platformDone;
        FinishBubble.BorderBrush = ready ? this.FindResource("Accent") as Avalonia.Media.IBrush : this.FindResource("BorderBrushColor") as Avalonia.Media.IBrush;
        FinishText.Text = ready
            ? "All set! Save to open your library, then use the + button or Browse at the top to install your first mod."
            : "Fill in the steps above, then save here. Skip if you'd rather set it up later with the cog button next to the runner.";
    }

    private static void MarkSelected(Button button, bool selected)
    {
        if (selected && !button.Classes.Contains("selected"))
            button.Classes.Add("selected");
        else if (!selected)
            button.Classes.Remove("selected");
    }

    private async void OnInstallViseClick(object? sender, RoutedEventArgs e) => await RunViseAsync(ViseAction.Install);

    private async void OnUninstallViseClick(object? sender, RoutedEventArgs e)
    {
        var confirm = new ConfirmWindow(
            "Uninstall VISE",
            "Run VISE's uninstaller on this runner folder? It removes VISE's own files and keeps the runner, saves and your edits. " +
            "The Plugins and Scripts tabs are hidden while VISE isn't installed.",
            "Uninstall VISE");
        if (await confirm.ShowDialog<bool>((Window)TopLevel.GetTopLevel(this)!))
            await RunViseAsync(ViseAction.Uninstall);
    }

    private async Task RunViseAsync(ViseAction action)
    {
        if (string.IsNullOrWhiteSpace(_runnerDirectory))
            return;

        InstallViseButton.IsEnabled = false;
        UninstallViseButton.IsEnabled = false;
        HideError();
        _viseRunning = true;
        ViseStatusText.Text = action == ViseAction.Install
            ? "Installing VISE in the background… this can take a minute."
            : "Uninstalling VISE in the background…";

        bool ok;
        try
        {
            ok = await _vm.RunViseAsync(action, PlatformOrDefault, _runnerDirectory);
        }
        finally
        {
            _viseRunning = false;
        }

        if (!ok)
            ShowError(_vm.StatusMessage);
        RefreshViseUi();
    }

    private void HideError()
    {
        ErrorText.IsVisible = false;
        ErrorText.Text = string.Empty;
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.IsVisible = true;
    }

    private async void OnSaveClick(object? sender, RoutedEventArgs e)
    {
        // Every required field (marked with Required.IsRequired) must be filled in; the empty ones shake.
        if (!Required.Validate(this))
        {
            ShowError("Fill in the fields marked in red.");
            return;
        }

        if (string.IsNullOrWhiteSpace(_runnerDirectory) || !Directory.Exists(_runnerDirectory))
        {
            ShowError("Choose a game folder for this runner.");
            return;
        }

        var name = RunnerNameBox.Text?.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            ShowError("Enter a name for the runner.");
            return;
        }

        var duplicate = _vm.Runners.Any(p =>
            !string.Equals(p.Id, _existing?.Id, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));

        if (duplicate)
        {
            ShowError($"A runner named '{name}' already exists.");
            return;
        }

        _vm.SaveStartedAt = System.Diagnostics.Stopwatch.GetTimestamp();
        SaveButton.IsEnabled = false;
        var saved = _existing is null
            ? await _vm.CreateRunnerAsync(name, _platform!.Value, FileKind, _runnerDirectory)
            : await _vm.UpdateRunnerAsync(_existing.Id, name, _platform!.Value, FileKind, _runnerDirectory);
        SaveButton.IsEnabled = true;

        if (!saved)
        {
            ShowError(string.IsNullOrWhiteSpace(_vm.StatusMessage) ? "Could not save this runner." : _vm.StatusMessage);
            return;
        }

        // The new runner is now the active one, so its start choice and exe path can be stored (the start choice first:
        // whether the exe is the detected one depends on it).
        if (_existing is null && _known?.HasLauncher == true)
            await _vm.SetUseLauncherAsync(_vm.ActiveRunnerId, _useLauncher);
        else if (_existing is not null && _known?.HasLauncher == true && _useLauncher != _vm.GetUseLauncher(_existing.Id))
            await _vm.SetUseLauncherAsync(_existing.Id, _useLauncher);
        if (_existing is null && RunnerExeBox.Text?.Trim() is { Length: > 0 } exe)
            await _vm.SetRunnerExePathAsync(_vm.ActiveRunnerId, exe);
        if (_existing is null && _platform == RunnerPlatform.LinuxProton)
        {
            await _vm.SetProtonAsync(_vm.ActiveRunnerId, _protonPath, ProtonCommandBox.Text, ProtonEnvBox.Text);
            if (ProtonDebugBox.IsChecked == true)
                await _vm.SetProtonDebugLogAsync(_vm.ActiveRunnerId, true);
        }

        Completed?.Invoke(true);
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Completed?.Invoke(false);
}
