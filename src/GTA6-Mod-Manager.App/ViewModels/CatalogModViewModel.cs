using System.Collections.ObjectModel;
using System.Text.RegularExpressions;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using Gta6ModManager.App.Services;
using Gta6ModManager.Core.Services;

namespace Gta6ModManager.App.ViewModels;

// One mod from the PortWatch catalogue.
public sealed partial class CatalogModViewModel : ObservableObject, IEntranceKey
{
    string IEntranceKey.EntranceKey => "CatalogMod:" + Id;
    private bool _imagesRequested;
    private bool _galleryRequested;

    public CatalogModViewModel(CatalogMod mod)
    {
        Mod = mod;
    }

    // The long description is only shown in the details panel, so it is converted the first time that is opened,
    // not for every mod in the catalogue when it loads.
    private string? _bodyText;

    public CatalogMod Mod { get; }
    public string Id => Mod.Id;
    public string Name => Mod.Name;
    public string Summary => string.IsNullOrWhiteSpace(Mod.Summary) ? "No description yet." : Mod.Summary!;
    public string BodyText => _bodyText ??= PlainText(Mod.Body);
    public bool HasBody => !string.IsNullOrWhiteSpace(BodyText) && !string.Equals(BodyText.Trim(), Summary.Trim(), StringComparison.Ordinal);
    public string CategoryLabel => BrowseViewModel.CategoryLabel(Mod.Category);
    public string LikesText => Mod.Likes == 1 ? "1 like" : $"{Mod.Likes} likes";
    public string VersionText => Mod.LatestVersion ?? string.Empty;
    public bool HasVersion => !string.IsNullOrWhiteSpace(Mod.LatestVersion);
    public string? RepoUrl => Mod.RepoUrl;
    public bool HasRepo => !string.IsNullOrWhiteSpace(Mod.RepoUrl);
    public string RepoLabel => Mod.Repo ?? Mod.RepoUrl ?? string.Empty;
    public string ForgeLabel => Mod.Forge.ToLowerInvariant() switch
    {
        "github" => "GitHub",
        "gitlab" => "GitLab",
        "codeberg" => "Codeberg",
        _ => Mod.Forge
    };
    public string OpenRepoText => $"Open on {ForgeLabel}";
    public bool IsGitHub => ForgeLabel == "GitHub";
    public bool IsNotGitHub => !IsGitHub;
    // Launchers replace or wrap the game runner rather than being mods, so they're never installed from here.
    public bool IsLauncher => string.Equals(Mod.Category, "launchers", StringComparison.OrdinalIgnoreCase) ||
                              string.Equals(Mod.Category, "launcher", StringComparison.OrdinalIgnoreCase);

    // Installable when the repository is on a host the app can read releases from.
    public bool IsSupportedHost => GitHubReleaseParser.TryParseRepository(InstallSource ?? string.Empty, out _, out _, out _, out _);

    // RepoUrl names the host; the older catalogue only gives "owner/repo" (GitHub).
    public string? InstallSource => Mod.RepoUrl ?? Mod.Repo;

    public bool CanInstall => !IsLauncher && HasRepo && IsSupportedHost;
    public bool CannotInstall => !CanInstall;
    public string CannotInstallText => IsLauncher
        ? "Launchers can't be installed from here. Open the repository to read about it."
        : "This mod's host isn't supported (GitHub, GitLab, Codeberg and git.gtahub.st are). Open the repository to download it.";
    public string Initial => string.IsNullOrWhiteSpace(Name) ? "?" : Name[..1].ToUpperInvariant();
    public DateTimeOffset ListedAt => Mod.ListedAt ?? DateTimeOffset.MinValue;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBanner))]
    [NotifyPropertyChangedFor(nameof(HasNoBanner))]
    private Bitmap? _banner;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasIcon))]
    private Bitmap? _icon;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowInstall))]
    [NotifyPropertyChangedFor(nameof(ShowVersionPicker))]
    private bool _isInstalled;

    public bool HasBanner => Banner is not null;
    public bool HasNoBanner => Banner is null;
    public bool HasIcon => Icon is not null;
    public bool ShowVersionPicker => ShowInstall && !MainWindowViewModel.IsViseUrl(InstallSource);
    public bool ShowInstall => CanInstall && !IsInstalled;

    public ObservableCollection<Bitmap> Gallery { get; } = new();

    public void EnsureImages()
    {
        if (_imagesRequested)
            return;
        _imagesRequested = true;

        _ = LoadInto(Mod.BannerUrl, 560, b => Banner = b);
        _ = LoadInto(Mod.IconUrl, 64, b => Icon = b);
    }

    public void EnsureGallery()
    {
        if (_galleryRequested)
            return;
        _galleryRequested = true;

        foreach (var url in Mod.Gallery.Take(8))
            _ = LoadInto(url, 880, b => Gallery.Add(b));
    }

    private static async Task LoadInto(string? url, int width, Action<Bitmap> apply)
    {
        var bitmap = await ImageLoader.LoadAsync(url, width);
        if (bitmap is not null)
            await Dispatcher.UIThread.InvokeAsync(() => apply(bitmap));
    }

    // The catalogue's descriptions are basic markdown; show them as readable plain text.
    private static string PlainText(string? markdown)
    {
        if (string.IsNullOrWhiteSpace(markdown))
            return string.Empty;

        var text = markdown.Replace("\r\n", "\n");
        text = Regex.Replace(text, @"!\[[^\]]*\]\([^)]*\)", string.Empty);       // images
        text = Regex.Replace(text, @"\[([^\]]+)\]\([^)]*\)", "$1");               // links -> text
        text = Regex.Replace(text, @"^#{1,6}\s*", string.Empty, RegexOptions.Multiline);
        text = Regex.Replace(text, @"^\s*[-*]\s+", "•  ", RegexOptions.Multiline);
        text = Regex.Replace(text, @"(\*\*|__|`)", string.Empty);
        text = Regex.Replace(text, @"<[^>]+>", string.Empty);                     // stray HTML
        text = Regex.Replace(text, @"\n{3,}", "\n\n");
        return text.Trim();
    }
}
