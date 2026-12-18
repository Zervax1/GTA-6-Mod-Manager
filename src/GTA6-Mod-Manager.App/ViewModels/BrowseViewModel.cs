using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Gta6ModManager.Core.Services;

namespace Gta6ModManager.App.ViewModels;

// The "Browse Mods" view: the portwatch-vi.xyz/mods catalogue with search, category and sort.
public sealed partial class BrowseViewModel : ObservableObject
{
    private const int PageSize = 36;
    private const string AllCategories = "All categories";

    private static readonly Dictionary<string, string> CategoryNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["menus"] = "Mod menus",
        ["multiplayer"] = "Multiplayer",
        ["hooks"] = "Script hooks",
        ["graphics"] = "Graphics",
        ["fixes"] = "Fixes",
        ["fun"] = "Fun",
        ["other"] = "Other"
    };

    // Catalogue categories that are never shown: launchers are whole programs, not mods this app installs.
    private static readonly HashSet<string> HiddenCategories = new(StringComparer.OrdinalIgnoreCase) { "launchers" };

    private readonly PortWatchCatalogService _service = new();
    private readonly Func<string, bool> _isInstalled;
    private List<CatalogModViewModel> _all = new();
    private List<CatalogModViewModel> _filtered = new();
    private bool _loaded;

    private readonly Func<int> _refreshMinutes;
    private Avalonia.Threading.DispatcherTimer? _timer;
    private bool _refreshing;

    public BrowseViewModel(Func<int> refreshMinutes, Func<string, bool> isInstalled)
    {
        _refreshMinutes = refreshMinutes;
        _isInstalled = isInstalled;
    }

    public static string SiteUrl => PortWatchCatalogService.SiteUrl;

    public static string CategoryLabel(string category) =>
        CategoryNames.TryGetValue(category, out var label) ? label : category;

    public ObservableCollection<CatalogModViewModel> Visible { get; } = new();
    public ObservableCollection<string> Categories { get; } = new() { AllCategories };
    public IReadOnlyList<string> Sorts { get; } = new[] { "Newest", "Most liked", "Name" };

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private string _selectedCategory = AllCategories;

    [ObservableProperty]
    private string _selectedSort = "Most liked";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    private CatalogModViewModel? _selectedMod;

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private string _statusText = "Loading the mod catalogue…";

    [ObservableProperty]
    private bool _hasMore;

    public bool HasSelection => SelectedMod is not null;

    partial void OnSearchTextChanged(string value) => ApplyFilter();
    partial void OnSelectedCategoryChanged(string value) => ApplyFilter();
    partial void OnSelectedSortChanged(string value) => ApplyFilter();

    partial void OnSelectedModChanged(CatalogModViewModel? value)
    {
        value?.EnsureImages();
        value?.EnsureGallery();
    }

    public async Task EnsureLoadedAsync()
    {
        if (!_loaded && !IsLoading)
            await LoadCoreAsync(forceRefresh: false);
    }

    private List<CatalogModViewModel> Build(IEnumerable<CatalogMod> mods) =>
        mods.Where(m => !HiddenCategories.Contains(m.Category.Trim())).Select(m => new CatalogModViewModel(m)).ToList();

    // The saved catalogue is shown straight away, whatever its age; the site is then asked for changes in the background.
    // With nothing saved yet, the first load has to wait for the site.
    private async Task LoadCoreAsync(bool forceRefresh)
    {
        IsLoading = true;
        StatusText = "Loading the mod catalogue…";
        try
        {
            var cached = forceRefresh ? null : await Task.Run(() => _service.GetCachedMods());
            if (cached is { Count: > 0 })
            {
                _all = await Task.Run(() => Build(cached));
                ShowCatalogue();
                IsLoading = false;
                _ = RefreshAsync();
            }
            else
            {
                _all = await Task.Run(async () => Build(await _service.GetModsAsync(forceRefresh)));
                ShowCatalogue();
            }

            RestartRefreshTimer();
        }
        catch (Exception ex)
        {
            StatusText = $"Could not load the catalogue: {ex.Message}";
        }
        finally
        {
            IsLoading = false;
        }
    }

    // Cards first. The long descriptions the side panel shows are prepared afterwards, in the background.
    private void ShowCatalogue()
    {
        _loaded = true;
        RefreshCategories();
        UpdateInstalledFlags();
        ApplyFilter();

        var all = _all;
        _ = Task.Run(() =>
        {
            foreach (var mod in all)
                _ = mod.BodyText;
        });
    }

    private bool _rebuildingCategories;

    private void RefreshCategories()
    {
        // Rebuilding the list bounces the selected category (cleared, then set again); the cards must not be rebuilt for that.
        _rebuildingCategories = true;
        try
        {
            var current = SelectedCategory;
            Categories.Clear();
            Categories.Add(AllCategories);
            foreach (var label in _all.Select(m => m.CategoryLabel).Distinct().OrderBy(l => l, StringComparer.OrdinalIgnoreCase))
                Categories.Add(label);
            SelectedCategory = Categories.Contains(current) ? current : AllCategories;
        }
        finally
        {
            _rebuildingCategories = false;
        }
    }

    // Fetches the catalogue and applies only what differs from what is shown. Mods that haven't changed keep their
    // loaded images; nothing happens at all when the site has no changes.
    private async Task RefreshAsync()
    {
        if (_refreshing)
            return;

        _refreshing = true;
        try
        {
            var fresh = await Task.Run(() => _service.GetModsAsync(forceRefresh: true));
            var visibleFresh = fresh.Where(m => !HiddenCategories.Contains(m.Category.Trim())).ToList();

            var old = _all.ToDictionary(m => m.Id);
            var changed = visibleFresh.Count != _all.Count;
            var merged = new List<CatalogModViewModel>(visibleFresh.Count);
            foreach (var mod in visibleFresh)
            {
                if (old.TryGetValue(mod.Id, out var existing) && existing.Mod.SameAs(mod))
                    merged.Add(existing);
                else
                {
                    changed = true;
                    merged.Add(new CatalogModViewModel(mod));
                }
            }

            if (!changed)
                return;

            var selectedId = SelectedMod?.Id;
            _all = merged;
            RefreshCategories();
            UpdateInstalledFlags();
            ApplyFilter();
            if (selectedId is not null)
                SelectedMod = _all.FirstOrDefault(m => m.Id == selectedId);

            var all = _all;
            _ = Task.Run(() =>
            {
                foreach (var mod in all)
                    _ = mod.BodyText;
            });
        }
        catch (Exception ex)
        {
            // Offline or the site is down: what is shown stays.
            Gta6ModManager.Core.Infrastructure.Log.Warn($"Could not check the catalogue for changes: {ex.Message}");
        }
        finally
        {
            _refreshing = false;
        }
    }

    // Checks again every few minutes while the app runs (Settings > Storage). 0 means only when the app starts.
    public void RestartRefreshTimer()
    {
        _timer?.Stop();
        var minutes = _refreshMinutes();
        if (!_loaded || minutes <= 0)
            return;

        _timer ??= new Avalonia.Threading.DispatcherTimer();
        _timer.Interval = TimeSpan.FromMinutes(minutes);
        _timer.Tick -= OnRefreshTick;
        _timer.Tick += OnRefreshTick;
        _timer.Start();
    }

    private void OnRefreshTick(object? sender, EventArgs e) => _ = RefreshAsync();

    public void UpdateInstalledFlags()
    {
        foreach (var mod in _all)
            mod.IsInstalled = mod.InstallSource is not null && _isInstalled(mod.InstallSource);
    }

    private void ApplyFilter()
    {
        if (_rebuildingCategories)
            return;

        IEnumerable<CatalogModViewModel> query = _all;

        if (!string.Equals(SelectedCategory, AllCategories, StringComparison.Ordinal))
            query = query.Where(m => string.Equals(m.CategoryLabel, SelectedCategory, StringComparison.OrdinalIgnoreCase));

        var search = SearchText?.Trim();
        if (!string.IsNullOrEmpty(search))
        {
            query = query.Where(m =>
                m.Name.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                m.Summary.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                m.RepoLabel.Contains(search, StringComparison.OrdinalIgnoreCase));
        }

        query = SelectedSort switch
        {
            "Most liked" => query.OrderByDescending(m => m.Mod.Likes).ThenByDescending(m => m.ListedAt),
            "Name" => query.OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase),
            _ => query.OrderByDescending(m => m.ListedAt)
        };

        var previous = Visible.ToList();
        _filtered = query.ToList();

        // Nothing different to show (a refresh that changed nothing here): leave the cards alone, so they don't come in again.
        if (previous.Count > 0 && previous.Count <= _filtered.Count && previous.SequenceEqual(_filtered.Take(previous.Count)) &&
            previous.Count == Math.Min(_filtered.Count, Math.Max(PageSize, previous.Count)))
        {
            HasMore = Visible.Count < _filtered.Count;
            if (_loaded)
                StatusText = _filtered.Count == 0 && _all.Count > 0 ? "No mods match your search." : string.Empty;
            return;
        }

        Visible.Clear();
        ShowMore();

        if (_loaded)
            StatusText = _filtered.Count == 0 && _all.Count > 0 ? "No mods match your search." : string.Empty;
    }

    // Cards load their images as they're added, a page at a time.
    [RelayCommand]
    private void ShowMore()
    {
        foreach (var mod in _filtered.Skip(Visible.Count).Take(PageSize))
        {
            mod.EnsureImages();
            Visible.Add(mod);
        }

        HasMore = Visible.Count < _filtered.Count;
    }

    [RelayCommand]
    private void Select(CatalogModViewModel? mod) => SelectedMod = mod;

    [RelayCommand]
    private void CloseDetails() => SelectedMod = null;
}
