using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Gta6ModManager.App.Services;
using Gta6ModManager.App.ViewModels;
using Gta6ModManager.Core.Models;
using Gta6ModManager.Core.Services;

namespace Gta6ModManager.App;

public partial class ProfileSetupWindow : Window
{
    private readonly MainWindowViewModel _vm;
    private readonly ProfileItemViewModel? _existing;
    private RunnerPlatform _platform;
    private ModFileKind _fileKind;
    private bool _fileKindNotSure;
    private string? _runnerDirectory;

    // The last name we filled in from the runner folder. While the name box still holds it,
    // picking another folder replaces it; once the user types their own name, we leave it alone.
    private string? _autoName;

    public ProfileSetupWindow() : this(new MainWindowViewModel())
    {
    }

    // Guided mode (first start): speech bubbles beside each field explain what to do, step by step.
    private readonly bool _guided;
    private bool _platformConfirmed;
    private bool _fileKindConfirmed;

    public ProfileSetupWindow(MainWindowViewModel vm, ProfileItemViewModel? existing = null, bool guided = false)
    {
        InitializeComponent();
        _vm = vm;
        _existing = existing;
        _guided = guided;

        if (existing is not null)
        {
            Title = "Profile Settings";
            HeadingText.Text = $"{existing.Name} settings";
            ProfileNameBox.Text = existing.Name;
            _platform = existing.Platform;
            _fileKind = existing.FileKind;
            _runnerDirectory = existing.RunnerDirectory;

            // A profile that never had a runner (e.g. the initial "Default") still gets its name from the folder.
            if (string.IsNullOrWhiteSpace(existing.RunnerDirectory))
            {
                _autoName = existing.Name;
                Title = "Set Up Profile";
                HeadingText.Text = "Set up your profile";

                if (guided)
                    _platform = OperatingSystem.IsWindows() ? RunnerPlatform.Windows : RunnerPlatform.LinuxProton;

                if (guided)
                    _platform = OperatingSystem.IsWindows() ? RunnerPlatform.Windows : RunnerPlatform.LinuxProton;
            }
        }
        else
        {
            _platform = OperatingSystem.IsWindows() ? RunnerPlatform.Windows : RunnerPlatform.LinuxProton;
            _fileKind = ModFileKind.Windows;
        }

        if (guided)
            SetUpGuide();

        RefreshRunnerUi();
        RefreshSelectionUi();
        ProfileNameBox.TextChanged += (_, _) => RefreshGuide();

        // The VISE installer runs in an external terminal, so recheck when the user comes back.
        Activated += (_, _) => RefreshViseUi();
    }

    private async void OnBrowseRunnerClick(object? sender, RoutedEventArgs e)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Select runner directory",
            AllowMultiple = false
        });

        var path = folders.FirstOrDefault()?.TryGetLocalPath();
        if (string.IsNullOrWhiteSpace(path))
            return;

        _runnerDirectory = Path.GetFullPath(path);

        var currentName = ProfileNameBox.Text?.Trim();
        if (string.IsNullOrWhiteSpace(currentName) || string.Equals(currentName, _autoName, StringComparison.Ordinal))
        {
            _autoName = UniqueName(NameFromRunner(_runnerDirectory));
            ProfileNameBox.Text = _autoName;
        }

        HideError();
        RefreshRunnerUi();
    }

    internal static string NameFromRunner(string runnerDirectory)
    {
        var trimmed = runnerDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var name = Path.GetFileName(trimmed);

        // If the user picked the mods folder itself, name the profile after its parent.
        if (string.Equals(name, "mods", StringComparison.OrdinalIgnoreCase))
            name = Path.GetFileName(Path.GetDirectoryName(trimmed) ?? string.Empty);

        return string.IsNullOrWhiteSpace(name) ? "Profile" : name;
    }

    private string UniqueName(string baseName)
    {
        bool Taken(string candidate) => _vm.Profiles.Any(p =>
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
        RefreshViseUi();
    }

    private bool _viseRunning;

    private void RefreshViseUi()
    {
        if (_viseRunning)
            return;

        var hasRunner = !string.IsNullOrWhiteSpace(_runnerDirectory) && Directory.Exists(_runnerDirectory);
        var installed = hasRunner && ModManager.HasViseCoreIn(_runnerDirectory);

        ViseStatusText.Text = !hasRunner
            ? "Choose a runner directory to check for VISE Core."
            : installed
                ? "VISE Core found in the runner directory."
                : $"VISE Core not found. The {(_platform == RunnerPlatform.LinuxNative ? "Linux" : "Windows")} installer will be used.";

        InstallViseButton.IsVisible = hasRunner && !installed;
        InstallViseButton.IsEnabled = !_vm.IsBusy;
        UninstallViseButton.IsVisible = hasRunner && installed;
        UninstallViseButton.IsEnabled = !_vm.IsBusy;        RefreshGuide();
    }

    private void OnPlatformClick(object? sender, RoutedEventArgs e)
    {
        _platform = ReferenceEquals(sender, WindowsButton)
            ? RunnerPlatform.Windows
            : ReferenceEquals(sender, ProtonButton)
                ? RunnerPlatform.LinuxProton
                : RunnerPlatform.LinuxNative;

        if (_platform == RunnerPlatform.Windows)
            _fileKind = ModFileKind.Windows;
        else if (_platform == RunnerPlatform.LinuxNative)
            _fileKind = ModFileKind.Linux;

        _fileKindNotSure = false;
        _platformConfirmed = true;
        HideError();
        RefreshSelectionUi();
        RefreshViseUi();
    }

    private async void OnFileKindClick(object? sender, RoutedEventArgs e)
    {
        if (ReferenceEquals(sender, NotSureButton))
        {
            var prompt = new ConfirmWindow(
                "Not sure which mod files to use?",
                "Most Proton setups run the Windows version of the game, so mods are Windows .asi/.dll files. That is the safe choice.\n\n" +
                "Choose Linux files only if your runner is a native Linux build that loads .so libraries.\n\n" +
                "You can change this later with the cog button next to the profile.",
                "Use Windows files",
                "Use Linux files");

            var choice = await prompt.ShowDialog<bool?>(this);
            _fileKind = choice == false ? ModFileKind.Linux : ModFileKind.Windows;
            _fileKindNotSure = true;
        }
        else
        {
            _fileKind = ReferenceEquals(sender, LinuxFilesButton) ? ModFileKind.Linux : ModFileKind.Windows;
            _fileKindNotSure = false;
        }

        _fileKindConfirmed = true;
        HideError();
        RefreshSelectionUi();
    }

    private void RefreshSelectionUi()
    {
        MarkSelected(WindowsButton, _platform == RunnerPlatform.Windows);
        MarkSelected(ProtonButton, _platform == RunnerPlatform.LinuxProton);
        MarkSelected(LinuxNativeButton, _platform == RunnerPlatform.LinuxNative);

        var isProton = _platform == RunnerPlatform.LinuxProton;
        FileKindCard.IsVisible = isProton;
        MarkSelected(WindowsFilesButton, isProton && !_fileKindNotSure && _fileKind == ModFileKind.Windows);
        MarkSelected(LinuxFilesButton, isProton && !_fileKindNotSure && _fileKind == ModFileKind.Linux);
        MarkSelected(NotSureButton, isProton && _fileKindNotSure);

        NotSureText.IsVisible = isProton && _fileKindNotSure;
        NotSureText.Text = _fileKind == ModFileKind.Linux
            ? "Using Linux (.so) files for now. You can change this later."
            : "Using Windows (.asi/.dll) files for now. You can change this later.";
        RefreshGuide();
    }

    // ---- Guided setup ----

    private void SetUpGuide()
    {
        Title = "Welcome to GTA 6 Mod Manager";
        Width = 960;
        Height = 800;
        MinWidth = 900;
        HeadingText.Text = "Welcome! Let's set up your first profile";
        IntroText.Text = "A profile is one game runner folder with its own platform and list of mods. Follow the bubbles on the right; it takes about a minute.";
        CancelButton.Content = "Skip for now";
        SaveButton.Content = "Save and start";

        RunnerBubble.Step = "Step 1";
        RunnerBubble.Title = "Pick your runner folder";
        RunnerBubble.Body = "Click Browse and choose the folder the game's runner lives in.";

        NameBubble.Step = "Step 2";
        NameBubble.Title = "Name this profile";
        NameBubble.Body = "Filled in from the folder name. Change it if you like.";

        PlatformBubble.Step = "Step 3";
        PlatformBubble.Title = "Which system runs it?";
        PlatformBubble.Body = OperatingSystem.IsWindows()
            ? "Click Windows to confirm."
            : "Click Linux (Proton) if you play the Windows version through Steam Proton or Wine, or Linux (native) if your runner loads .so plugins.";

        FileKindBubble.Step = "Step 4";
        FileKindBubble.Title = "Windows or Linux mod files?";
        FileKindBubble.Body = "Most Proton setups use Windows files (.dll, .asi). If you're not sure, choose those.";

        ViseBubble.Step = "Optional";
        ViseBubble.Title = "Install VISE";
        ViseBubble.Body = "A plugin loader that adds plugins and Luau scripts. Many mods need it.";

        foreach (var bubble in new[] { RunnerBubble, NameBubble, PlatformBubble, ViseBubble })
            bubble.IsVisible = true;

        // Same bubble column width in every row, so the cards line up.
        foreach (var bubble in new[] { RunnerBubble, NameBubble, PlatformBubble, FileKindBubble, ViseBubble })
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

        var isProton = _platform == RunnerPlatform.LinuxProton;
        FileKindBubble.IsVisible = isProton;

        var runnerDone = !string.IsNullOrWhiteSpace(_runnerDirectory) && Directory.Exists(_runnerDirectory);
        var nameDone = runnerDone && !string.IsNullOrWhiteSpace(ProfileNameBox.Text);
        var platformDone = nameDone && _platformConfirmed;
        var fileKindDone = platformDone && (!isProton || _fileKindConfirmed);
        var viseInstalled = runnerDone && ModManager.HasViseCoreIn(_runnerDirectory);

        RunnerBubble.SetState(current: !runnerDone, done: runnerDone);
        NameBubble.SetState(current: runnerDone && !nameDone, done: nameDone);
        PlatformBubble.SetState(current: nameDone && !platformDone, done: platformDone);
        FileKindBubble.SetState(current: platformDone && !fileKindDone, done: fileKindDone);
        ViseBubble.SetState(current: fileKindDone && !viseInstalled, done: viseInstalled);
        ViseBubble.Title = viseInstalled ? "VISE is installed" : "Install VISE";

        var ready = fileKindDone;
        FinishBubble.BorderBrush = ready ? this.FindResource("Accent") as Avalonia.Media.IBrush : this.FindResource("BorderBrushColor") as Avalonia.Media.IBrush;
        FinishText.Text = ready
            ? "All set! Save to open your library, then use Add Mod or Browse Mods at the top to install your first mod."
            : "Fill in the steps above, then save here. Skip if you'd rather set it up later with the cog button next to the profile.";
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
        if (await confirm.ShowDialog<bool>(this))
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
            ok = await _vm.RunViseAsync(action, _platform, _runnerDirectory);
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
        if (string.IsNullOrWhiteSpace(_runnerDirectory) || !Directory.Exists(_runnerDirectory))
        {
            ShowError("Choose a runner directory for this profile.");
            return;
        }

        var name = ProfileNameBox.Text?.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            ShowError("Enter a name for the profile.");
            return;
        }

        var duplicate = _vm.Profiles.Any(p =>
            !string.Equals(p.Id, _existing?.Id, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));

        if (duplicate)
        {
            ShowError($"A profile named '{name}' already exists.");
            return;
        }

        SaveButton.IsEnabled = false;
        var saved = _existing is null
            ? await _vm.CreateProfileAsync(name, _platform, _fileKind, _runnerDirectory)
            : await _vm.UpdateProfileAsync(_existing.Id, name, _platform, _fileKind, _runnerDirectory);
        SaveButton.IsEnabled = true;

        if (!saved)
        {
            ShowError(string.IsNullOrWhiteSpace(_vm.StatusMessage) ? "Could not save this profile." : _vm.StatusMessage);
            return;
        }

        Close(true);
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close(false);
}
