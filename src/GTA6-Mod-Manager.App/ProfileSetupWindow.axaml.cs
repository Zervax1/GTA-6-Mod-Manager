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
    // Windows and Proton runners load Windows mods; only native Linux runners load Linux files.
    private ModFileKind FileKind => _platform == RunnerPlatform.LinuxNative ? ModFileKind.Linux : ModFileKind.Windows;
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
            _runnerDirectory = existing.RunnerDirectory;

            // A profile that never had a runner (e.g. the initial "Default") still gets its name from the folder.
            if (string.IsNullOrWhiteSpace(existing.RunnerDirectory))
            {
                _autoName = existing.Name;
                Title = "Set Up Profile";
                HeadingText.Text = "Set up your profile";

                if (guided)
                    _platform = OperatingSystem.IsWindows() ? RunnerPlatform.Windows : RunnerPlatform.LinuxProton;
            }
        }
        else
        {
            _platform = OperatingSystem.IsWindows() ? RunnerPlatform.Windows : RunnerPlatform.LinuxProton;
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

        _platformConfirmed = true;
        HideError();
        RefreshSelectionUi();
        RefreshViseUi();
    }

    private void RefreshSelectionUi()
    {
        MarkSelected(WindowsButton, _platform == RunnerPlatform.Windows);
        MarkSelected(ProtonButton, _platform == RunnerPlatform.LinuxProton);
        MarkSelected(LinuxNativeButton, _platform == RunnerPlatform.LinuxNative);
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
        RunnerBubble.Body = "Click the folder button and choose the folder the game's runner lives in.";

        NameBubble.Step = "Step 2";
        NameBubble.Title = "Name this profile";
        NameBubble.Body = "Filled in from the folder name. Change it if you like.";

        PlatformBubble.Step = "Step 3";
        PlatformBubble.Title = "Which system runs it?";
        PlatformBubble.Body = OperatingSystem.IsWindows()
            ? "Click Windows to confirm."
            : "Click Linux (Proton) if you play the Windows version through Steam Proton or Wine, or Linux (native) if your runner loads .so plugins.";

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
        var nameDone = runnerDone && !string.IsNullOrWhiteSpace(ProfileNameBox.Text);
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
            ? await _vm.CreateProfileAsync(name, _platform, FileKind, _runnerDirectory)
            : await _vm.UpdateProfileAsync(_existing.Id, name, _platform, FileKind, _runnerDirectory);
        SaveButton.IsEnabled = true;

        if (!saved)
        {
            ShowError(string.IsNullOrWhiteSpace(_vm.StatusMessage) ? "Could not save this profile." : _vm.StatusMessage);
            return;
        }

        Close(true);
    }

    private void OnSetupKeyDown(object? sender, Avalonia.Input.KeyEventArgs e)
    {
        if (e.Key == Avalonia.Input.Key.Escape) Close(false);
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close(false);
}
