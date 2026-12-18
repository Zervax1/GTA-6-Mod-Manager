using Avalonia.Controls;
using Avalonia.Interactivity;
using Gta6ModManager.App.ViewModels;

namespace Gta6ModManager.App;

public enum ModOption
{
    None,
    Versions,
    Rollback,
    KeepVersion,
    CheckForUpdate,
    OpenRepository,
    LinkRepository
}

// Opened by a mod's cog button: the less common actions for that mod. The caller carries out the
// chosen action once the dialog has closed (some of them open dialogs of their own).
public partial class ModOptionsWindow : Window
{
    public ModOptionsWindow()
    {
        InitializeComponent();
    }

    public ModOptionsWindow(ModItemViewModel mod) : this()
    {
        Title = $"{mod.Name} options";
        NameText.Text = mod.Name;
        Badge.Background = mod.InitialsBrush;
        InitialsText.Text = mod.Initials;
        VersionText.Text = mod.HasVersion ? $"{mod.StatusText}  ·  {mod.VersionText}" : mod.StatusText;
        TypeText.Text = mod.Type;
        RollbackButton.IsVisible = mod.CanRollback;
        KeepButton.IsVisible = mod.CanRollback;
        FilesText.Text = mod.FilesSummary;
        RepoText.Text = mod.GitHubLabel;
        ToolTip.SetTip(RepoText, mod.GitHubLabel);
        LinkedPanel.IsVisible = mod.HasGitHubLink;
        LinkButton.IsVisible = !mod.HasGitHubLink;
        NoRepositoryBox.IsVisible = !mod.HasGitHubLink;
        NoRepositoryBox.IsChecked = mod.NoRepository;
        OpenRepoButton.Content = $"Open on {mod.RepoHostButtonText}";
        OpenRepoButton.IsEnabled = !string.IsNullOrWhiteSpace(mod.LatestReleaseUrl);
    }

    public ModOption Choice { get; private set; }

    // Read by the caller however the dialog closed.
    public bool NoRepository => NoRepositoryBox.IsChecked == true;

    private void Choose(ModOption option)
    {
        Choice = option;
        Close(true);
    }

    private void OnRollbackClick(object? sender, RoutedEventArgs e) => Choose(ModOption.Rollback);
    private void OnKeepClick(object? sender, RoutedEventArgs e) => Choose(ModOption.KeepVersion);
    private void OnVersionsClick(object? sender, RoutedEventArgs e) => Choose(ModOption.Versions);
    private void OnCheckClick(object? sender, RoutedEventArgs e) => Choose(ModOption.CheckForUpdate);
    private void OnOpenRepoClick(object? sender, RoutedEventArgs e) => Choose(ModOption.OpenRepository);
    private void OnLinkClick(object? sender, RoutedEventArgs e) => Choose(ModOption.LinkRepository);
    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close(false);
}
