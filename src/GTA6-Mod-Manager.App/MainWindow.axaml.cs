using System.Diagnostics;
using Gta6ModManager.App.Services;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using Avalonia.Interactivity;
using Gta6ModManager.App.ViewModels;
using Gta6ModManager.Core.Infrastructure;
using Gta6ModManager.Core.Models;
using Gta6ModManager.Core.Services;

namespace Gta6ModManager.App;

public partial class MainWindow : Window
{
    private readonly MainWindowViewModel _vm = new();

    public MainWindowViewModel ViewModel => _vm;
    private bool _hintedTray;

    private TextBox ActiveSearchBox => _vm.IsBrowsing ? BrowseSearchBox : _vm.IsLogsVisible ? LogsPage.SearchBox : LibrarySearchBox;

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
        if (PaletteKey(e)) return;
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

    private void OnRunnersTabClick(object? sender, RoutedEventArgs e) => _vm.ShowRunners();

    private void OnLogsTabClick(object? sender, RoutedEventArgs e) => _vm.ShowLogs();

    // The game ended with an error code: a desktop notification (the manager is often hidden while the game runs), then
    // the manager comes forward with a notice that leads to the session's logs.
    private async void OnGameCrashed(RunnerSession session)
    {
        var name = session.Info.RunnerName;
        var code = session.Info.ExitCode is { } c ? RunnerSessions.DescribeExitCode(c) : "unknown";
        var message = $"{name} stopped with an error (exit code {code}) after {RunnerSessions.FormatDuration(session.Duration)}.";
        DesktopNotification.Show($"{name} stopped with an error", message);

        (Avalonia.Application.Current as App)?.ShowMainWindow();
        var notice = new ConfirmWindow($"{name} stopped with an error",
            message + " This wasn't a normal close. The game's output and the logs of its mods are on the Logs tab.",
            "Show logs", "Close");
        if (await notice.ShowDialog<bool?>(this) == true)
        {
            _vm.ShowLogs();
            _vm.Logs.SelectSession(session);
        }
    }

    // Play, or while the game runs, Stop (after asking: unsaved progress in the game is lost).
    private async void OnPlayClick(object? sender, RoutedEventArgs e)
    {
        if (!_vm.IsGameRunning)
        {
            _vm.PlayCommand.Execute(null);
            return;
        }

        var name = _vm.ActiveRunnerName;
        var confirm = new ConfirmWindow(
            $"Stop {name}?",
            $"The game is asked to close, and is ended if it hasn't closed after {RunnerProcesses.GraceTime.TotalSeconds:0} seconds. Anything not saved in the game is lost.",
            "Stop game", "Cancel");
        if (await confirm.ShowDialog<bool?>(this) == true)
            await _vm.StopGameAsync();
    }

    // A single click on a card shows that runner's settings in the side panel (a double click selects it).
    // For a not-installed catalog runner, offer to install it or browse for it manually.
    private async void OnRunnerCardTapped(object? sender, Avalonia.Input.TappedEventArgs e)
    {
        if (e.Source is Avalonia.Visual v && v.FindAncestorOfType<Button>() is not null)
            return;
        if (sender is not Control { Tag: string id })
            return;

        if (_vm.TryGetCatalogRunner(id) is { } def)
        {
            await ShowRunnerInstallPromptAsync(def);
            return;
        }

        if (_vm.Runners.FirstOrDefault(p => p.Id == id) is not { } runner)
            return;

        // Already showing: keep the form (and anything typed in it).
        if (RunnerOptionsPanel.IsVisible && _panelRunnerId == id)
            return;

        // A fresh form each time, so it shows the runner's current values.
        ShowRunnerForm(new RunnerSetupView(_vm, runner), id);
    }

    // Reuse the catalog install panel for the custom runner's two entry points.
    private void OnAddRunnerCardClick(object? sender, RoutedEventArgs e)
    {
        var prompt = new RunnerInstallPromptView(_vm);
        prompt.ManualRequested += () => ShowRunnerForm(new RunnerSetupView(_vm), null);
        prompt.Completed += _ =>
        {
            CloseRunnerOptions();
            _vm.RefreshRunnerCardsPublic();
        };
        _panelRunnerId = null;
        RunnerSettingsHost.Content = prompt;
        RunnerOptionsPanel.IsVisible = true;
        RunnerSettingsButton.IsVisible = false;
        RunnerDeleteButton.IsVisible = false;
    }

    // The runner whose settings the side panel shows; null for the new-runner form.
    private string? _panelRunnerId;

    private void ShowRunnerForm(RunnerSetupView form, string? runnerId)
    {
        form.UsePanelLayout(showExePath: true);
        form.Completed += _ => CloseRunnerOptions();
        _panelRunnerId = runnerId;
        RunnerSettingsHost.Content = form;
        RunnerOptionsPanel.IsVisible = true;
        UpdateRunnerSettingsButton();
    }

    private void UpdateRunnerSettingsButton()
    {
        var runner = _panelRunnerId is null ? null : _vm.Runners.FirstOrDefault(p => p.Id == _panelRunnerId);
        RunnerDeleteButton.IsVisible = runner is not null;
        RunnerSettingsButton.IsVisible = LarpSettingsWindow.IsLarpRunner(runner?.RunnerDirectory);
    }

    // Selecting a runner makes it the one every tab shows (the same switch the chips on My Mods and the Browse box make).
    private async Task SelectRunnerAsync(string? id)
    {
        if (id is not null && !string.Equals(id, _vm.ActiveRunnerId, StringComparison.OrdinalIgnoreCase))
            await _vm.SwitchRunnerAsync(id);
    }

    private async void OnRunnerSelectClick(object? sender, RoutedEventArgs e) =>
        await SelectRunnerAsync((sender as Control)?.Tag as string);

    private async void OnRunnerCardDoubleTapped(object? sender, Avalonia.Input.TappedEventArgs e)
    {
        // Double-clicking the cog or the Select button isn't a request to select.
        if (e.Source is Avalonia.Visual v && v.FindAncestorOfType<Button>() is not null)
            return;
        var id = (sender as Control)?.Tag as string;
        if (id is not null && _vm.TryGetCatalogRunner(id) is not null)
            return; // not installed - single click handles prompt
        await SelectRunnerAsync(id);
    }

    // ---- Runner card motion ----
    // Cards that move sideways (a card was added or removed before them) slide to their new place. A card that wraps to
    // another row (the window is narrow, or the side panel is open) fades in at its new place instead of sweeping across the
    // other cards. A new card pops in; a deleted one swells, pops and throws particles. The cards' layout never changes
    // while this runs: only their render transform and opacity, so the next layout is always right.

    private static readonly TimeSpan SlideTime = TimeSpan.FromMilliseconds(260);
    private static readonly TimeSpan FadeTime = TimeSpan.FromMilliseconds(320);
    private static readonly TimeSpan PopInTime = TimeSpan.FromMilliseconds(380);
    // The new card begins to pop in this long after Save was pressed (or at once, if saving already took that long).
    private static readonly TimeSpan PopInDelay = TimeSpan.FromMilliseconds(250);

    private readonly Tweener _tweener = new();
    private readonly Dictionary<Control, Avalonia.Point> _cardPositions = new();
    private double _cardAreaWidth;

    private static Control ContainerOf(Control card) => card.GetVisualParent() as Control ?? card;

    private void OnRunnerLayoutUpdated(object? sender, EventArgs e)
    {
        if (!RunnerItems.IsEffectivelyVisible || RunnerItems.ItemsPanelRoot is not { } panel)
            return;

        // The area itself changed width (window resized, side panel opened or closed): everything reflows, so no animation.
        var reflow = Math.Abs(panel.Bounds.Width - _cardAreaWidth) > 1;
        _cardAreaWidth = panel.Bounds.Width;

        var present = new HashSet<Control>();
        foreach (var child in panel.Children)
        {
            present.Add(child);
            var position = child.Bounds.Position;
            if (_cardPositions.TryGetValue(child, out var old) && !reflow && old != position)
                Relocate(child, old, position);
            _cardPositions[child] = position;
        }

        foreach (var gone in _cardPositions.Keys.Where(k => !present.Contains(k)).ToList())
            _cardPositions.Remove(gone);
    }

    private void Relocate(Control container, Avalonia.Point from, Avalonia.Point to)
    {
        if (!Motion.Enabled)
            return;

        if (Math.Abs(from.Y - to.Y) < 1)
        {
            // Same row: slide from where it was.
            var dx = from.X - to.X;
            var move = new Avalonia.Media.TranslateTransform(dx, 0);
            container.Opacity = 1;
            container.RenderTransform = move;
            // The add-runner (+) card slides without a particle trail; runner cards keep theirs.
            var trail = container.DataContext is not ViewModels.AddRunnerCardItem;
            _tweener.Run((container, "move"), SlideTime, Tweener.EaseOf(new Avalonia.Animation.Easings.CubicEaseOut()),
                t => { move.X = dx * (1 - t); if (trail) Trail(container); },
                () => container.RenderTransform = null);
        }
        else
        {
            // Another row: appear there.
            container.RenderTransform = null;
            _tweener.Run((container, "fade"), FadeTime, Tweener.EaseOf(new Avalonia.Animation.Easings.CubicEaseOut()),
                t => container.Opacity = t,
                () => container.Opacity = 1);
        }
    }

    // A runner that was just created pops in (once).
    private void OnRunnerCardAttached(object? sender, Avalonia.VisualTreeAttachmentEventArgs e)
    {
        if (sender is not Control { Tag: string id } card || id != _vm.LastCreatedRunnerId)
            return;

        _vm.LastCreatedRunnerId = null;
        if (!Motion.Enabled)
            return;

        var container = ContainerOf(card);
        container.Opacity = 0;
        container.RenderTransformOrigin = Avalonia.RelativePoint.Center;
        var scale = new Avalonia.Media.ScaleTransform(0.4, 0.4);
        container.RenderTransform = scale;

        // The particles start gathering at once (as soon as the card has a place), while the card itself waits for its delay.
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (Avalonia.VisualExtensions.TranslatePoint(card, new Avalonia.Point(card.Bounds.Width / 2, card.Bounds.Height / 2), ParticleLayer) is { } middle)
                SpawnParticles(middle, count: 18, minDistance: 170, maxDistance: 250, millis: 250, minSize: 2, maxSize: 5, converge: true);
        }, Avalonia.Threading.DispatcherPriority.Loaded);

        var wait = PopInDelay - Stopwatch.GetElapsedTime(_vm.SaveStartedAt);
        if (wait > TimeSpan.Zero)
            _ = Task.Delay(wait).ContinueWith(_ => Avalonia.Threading.Dispatcher.UIThread.Post(Start));
        else
            Start();

        void Start() => _tweener.Run((container, "pop"), PopInTime, Tweener.EaseOf(new Avalonia.Animation.Easings.BackEaseOut()),
            t =>
            {
                var size = 0.4 + 0.6 * t;
                scale.ScaleX = size;
                scale.ScaleY = size;
                container.Opacity = Math.Min(1, t * 3);
            },
            () =>
            {
                container.Opacity = 1;
                container.RenderTransform = null;
            });
    }

    // A runner being deleted: its card swells and pops, throws particles, then the cards after it slide over.
    private Task PopRunnerCardAsync(string id)
    {
        if (!Motion.Enabled)
            return Task.CompletedTask;

        var card = this.GetVisualDescendants().OfType<Avalonia.Controls.Border>()
            .FirstOrDefault(b => b.Classes.Contains("runner-card") && b.Tag as string == id);
        if (card is null)
            return Task.CompletedTask;

        var done = new TaskCompletionSource();
        var container = ContainerOf(card);
        container.RenderTransformOrigin = Avalonia.RelativePoint.Center;
        var scale = new Avalonia.Media.ScaleTransform(1, 1);
        container.RenderTransform = scale;

        // The card's middle, taken now: the card goes away when this finishes.
        var center = Avalonia.VisualExtensions.TranslatePoint(card, new Avalonia.Point(card.Bounds.Width / 2, card.Bounds.Height / 2), ParticleLayer);

        _tweener.Run((container, "pop-out"), TimeSpan.FromMilliseconds(200), Tweener.EaseOf(new Avalonia.Animation.Easings.CubicEaseIn()),
            t =>
            {
                var size = 1 + 0.4 * t;
                scale.ScaleX = size;
                scale.ScaleY = size;
                // Solid while it swells, gone in the last moment.
                container.Opacity = t < 0.85 ? 1 : Math.Max(0, 1 - (t - 0.85) / 0.15);
            },
            () =>
            {
                container.Opacity = 0;
                if (center is { } origin)
                    SpawnParticles(origin, count: 22, minDistance: 70, maxDistance: 190, millis: 420, minSize: 3, maxSize: 8, converge: false);
                done.TrySetResult();
            });
        return done.Task;
    }

    // Bits of the card fly outward and fade from where it popped.
    private void SpawnParticles(Avalonia.Point origin, int count, double minDistance, double maxDistance, int millis, double minSize, double maxSize, bool converge)
    {
        if (!Motion.Particles)
            return;

        var accent = this.TryFindResource("Accent", ActualThemeVariant, out var found) && found is Avalonia.Media.IBrush brush
            ? brush
            : Avalonia.Media.Brushes.White;
        var accentSoft = this.TryFindResource("AccentSoft", ActualThemeVariant, out var soft) && soft is Avalonia.Media.IBrush softBrush
            ? softBrush
            : accent;

        count = (int)Math.Round(count * Math.Clamp(Motion.Options.Density, 0, 100) / 40d);
        var random = new Random();
        var easing = Tweener.EaseOf(new Avalonia.Animation.Easings.CubicEaseOut());
        for (var i = 0; i < count; i++)
        {
            var size = minSize + random.NextDouble() * (maxSize - minSize);
            var move = new Avalonia.Media.TranslateTransform();
            var shape = new Avalonia.Controls.Shapes.Ellipse
            {
                Width = size, Height = size, Fill = i % 3 == 0 ? accentSoft : accent, RenderTransform = move
            };
            Avalonia.Controls.Canvas.SetLeft(shape, origin.X - size / 2);
            Avalonia.Controls.Canvas.SetTop(shape, origin.Y - size / 2);
            ParticleLayer.Children.Add(shape);

            // Converging: start far out and are pulled into the middle. Otherwise: thrown outward from the middle.
            var angle = converge ? i * Math.PI * 2 / count + random.NextDouble() * 0.3 : random.NextDouble() * Math.PI * 2;
            var distance = minDistance + random.NextDouble() * (maxDistance - minDistance);
            _tweener.Run(shape, TimeSpan.FromMilliseconds(millis), converge ? Tweener.EaseOf(new Avalonia.Animation.Easings.QuadraticEaseIn()) : easing,
                t =>
                {
                    var reach = converge ? distance * (1 - t) : distance * t;
                    move.X = Math.Cos(angle) * reach;
                    move.Y = Math.Sin(angle) * reach;
                    // Gathering ones are bright until they arrive and vanish into the card; thrown ones fade as they fly.
                    shape.Opacity = converge ? (t < 0.85 ? 1 : (1 - t) / 0.15) : 1 - t;
                },
                () => ParticleLayer.Children.Remove(shape));
        }
    }

    private void OnRunnerOptionsCloseClick(object? sender, RoutedEventArgs e) => CloseRunnerOptions();

    private void CloseRunnerOptions()
    {
        RunnerOptionsPanel.IsVisible = false;
        RunnerSettingsHost.Content = null;
        _panelRunnerId = null;
        RunnerSettingsButton.IsVisible = false;
        RunnerDeleteButton.IsVisible = false;
    }

    private async Task ShowRunnerInstallPromptAsync(RunnerDefinition def)
    {
        var prompt = new RunnerInstallPromptView(_vm, def);
        prompt.Completed += done =>
        {
            if (done)
            {
                CloseRunnerOptions();
                _vm.RefreshRunnerCardsPublic();
            }
            else
            {
                CloseRunnerOptions();
            }
        };
        RunnerSettingsHost.Content = prompt;
        _panelRunnerId = "catalog:" + def.Id;
        RunnerOptionsPanel.IsVisible = true;
        RunnerSettingsButton.IsVisible = false;
        RunnerDeleteButton.IsVisible = false;
    }

    private async void OnRunnerLarpSettingsClick(object? sender, RoutedEventArgs e)
    {
        var runner = _panelRunnerId is null ? null : _vm.Runners.FirstOrDefault(p => p.Id == _panelRunnerId);
        if (runner?.RunnerDirectory is not { Length: > 0 } dir || !LarpSettingsWindow.IsLarpRunner(dir))
            return;
        var window = new LarpSettingsWindow(dir);
        await window.ShowDialog<bool?>(this);
    }

    private async void OnBrowseTabClick(object? sender, RoutedEventArgs e) => await _vm.ShowBrowseAsync();

    private void OnOpenCurrentFolderClick(object? sender, RoutedEventArgs e)
    {
        if (!_vm.IsRunnerConfigured)
        {
            _vm.StatusMessage = "Choose a game folder in runner settings first.";
            return;
        }

        ShellOpen.Folder(_vm.EnsureSelectedTargetDirectory());
    }

    private readonly Avalonia.Threading.DispatcherTimer _glowTimer = new() { Interval = TimeSpan.FromMilliseconds(33) };
    private long _glowStart;
    private bool _glowReady;

    private Button? _hoveredTab;

    private void OnTabEntered(object? sender, PointerEventArgs e)
    {
        _hoveredTab = sender as Button;
        UpdateTabGlow();
    }

    private void OnTabExited(object? sender, PointerEventArgs e)
    {
        if (sender != _hoveredTab)
            return;
        _hoveredTab = null;
        UpdateTabGlow();
    }

    private void UpdateTabGlow()
    {
        if (_hoveredTab is null || !_glowReady || !Motion.Enabled || !IsVisible || WindowState == WindowState.Minimized)
        {
            _glowTimer.Stop();
            ThemeService.TabGlow.Opacity = 1;
        }
        else if (!_glowTimer.IsEnabled)
        {
            _glowStart = Stopwatch.GetTimestamp();
            _glowTimer.Start();
        }
    }

    private int _pageIndex;
    private bool _navigationPending;
    private int _locationIndex;
    private string? _runnerId;

    private void QueueNavigation()
    {
        if (Fx.WaveProgress < 1)
        {
            _tweener.Cancel(Fx);
            Fx.WaveProgress = 1;
            Fx.InvalidateVisual();
        }
        // A single tab click can change several view model flags synchronously.
        // Hold before Refresh creates rows. Their layout can run before the posted swipe starts.
        if (_pageIndex == 0 && _runnerId != null &&
            ((int)_vm.SelectedLocation != _locationIndex || _runnerId != _vm.ActiveRunnerId))
            Entrance.BeginSwipe(ModListPage);
        if (_navigationPending)
            return;
        _navigationPending = true;
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            _navigationPending = false;
            int next = _vm.IsSettingsVisible ? 4 : _vm.IsLogsVisible ? 3 : _vm.IsRunnersVisible ? 2 : _vm.IsBrowsing ? 1 : 0;
            int location = (int)_vm.SelectedLocation;
            if (next != _pageIndex)
            {
                var previous = _pageIndex;
                _pageIndex = next;
                SwipePages(previous, next);
            }
            else if (next == 0 && _runnerId != null &&
                     (location != _locationIndex || _runnerId != _vm.ActiveRunnerId))
            {
                var offset = location < _locationIndex ? -1 : 1;
                var slide = new Avalonia.Media.TranslateTransform();
                ModListPage.RenderTransform = slide;
                _tweener.Run(ModListPage, TimeSpan.FromMilliseconds(280),
                    Tweener.EaseOf(new Avalonia.Animation.Easings.CubicEaseOut()),
                    t => slide.X = offset * ModListPage.Bounds.Width * (1 - t),
                    () =>
                    {
                        ModListPage.RenderTransform = null;
                        Entrance.BringIn(ModItems);
                        Entrance.EndSwipe(ModListPage);
                    });
            }
            if (ModListPage.RenderTransform == null)
                Entrance.EndSwipe(ModListPage);
            _locationIndex = location;
            _runnerId = _vm.ActiveRunnerId;
        });
    }

    private void SwipePages(int previous, int next)
    {
        Entrance.BeginSwipe(Pages);
        var outgoing = Pages.Children[previous];
        var incoming = Pages.Children[next];
        var distance = Math.Sign(next - previous) * Pages.Bounds.Width;
        foreach (var page in Pages.Children)
        {
            page.IsVisible = page == incoming || page == outgoing;
            page.IsHitTestVisible = page == incoming;
            page.RenderTransform = null;
        }
        var exit = new Avalonia.Media.TranslateTransform();
        var enter = new Avalonia.Media.TranslateTransform();
        outgoing.RenderTransform = exit;
        incoming.RenderTransform = enter;
        _tweener.Run(Pages, TimeSpan.FromMilliseconds(340),
            Tweener.EaseOf(new Avalonia.Animation.Easings.CubicEaseInOut()),
            t =>
            {
                exit.X = -distance * t;
                enter.X = distance * (1 - t);
            }, () =>
            {
                outgoing.IsVisible = false;
                outgoing.RenderTransform = incoming.RenderTransform = null;
                if (next == 0)
                    Entrance.BringIn(ModItems);
                else if (next == 1)
                    Entrance.BringIn(BrowseItems);
                Entrance.EndSwipe(Pages);
            });
    }

    public MainWindow()
    {
        InitializeComponent();
        WireEffects();
        WindowPlacement.CenterOnPrimary(this);
        DataContext = _vm;
        _vm.GameCrashed += OnGameCrashed;
        _vm.StartGameWatch();
        _vm.RunnerRemoving = PopRunnerCardAsync;
        RunnerItems.LayoutUpdated += OnRunnerLayoutUpdated;
        Entrance.Skip = c => c.DataContext is RunnerItemViewModel runner && runner.Id == _vm.LastCreatedRunnerId;
        _vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(MainWindowViewModel.IsLibraryVisible)
                or nameof(MainWindowViewModel.SelectedLocation) or nameof(MainWindowViewModel.ActiveRunnerId))
                QueueNavigation();
            if (e.PropertyName == nameof(MainWindowViewModel.AnimationsEnabled))
            {
                UpdateTabGlow();
                UpdateFrames();
            }
            if (e.PropertyName == nameof(MainWindowViewModel.IsLogsVisible))
                _vm.Logs.IsActive = _vm.IsLogsVisible;
        };
        _glowTimer.Tick += (_, _) =>
        {
            // One four-second cycle for the brush shared by both tab rows.
            var seconds = Stopwatch.GetElapsedTime(_glowStart).TotalSeconds;
            ThemeService.TabGlow.Opacity = 0.75 + 0.25 * Math.Cos(Math.Tau * seconds / 4);
        };
        PropertyChanged += (_, e) =>
        {
            if (e.Property == IsVisibleProperty || e.Property == WindowStateProperty)
                UpdateTabGlow();
        };
        Closed += (_, _) =>
        {
            _glowTimer.Stop();
            Entrance.EndSwipe(Pages);
            Entrance.EndSwipe(ModListPage);
            Entrance.Skip = null;
        };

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
                SettingsPage.Initialize(_vm);
                Entrance.BringIn(ModItems);
                Entrance.SetStagger(TopBarGrid, true);
                Entrance.SetStagger(StatusBarGrid, true);
                Entrance.SetStagger(EmptyLibrary, true);
                Entrance.SetStagger(LibraryHeader, true);
                Entrance.SetStagger(LibraryTabs, true);
                StartEffects();
                _glowReady = true;
                UpdateTabGlow();
                // Windows can activate the window before the active runner has loaded.
                Activated += async (_, _) => await _vm.RecheckViseAsync();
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
        // The app or the system (logout, shutdown) is exiting: let the window close.
        if (App.IsQuitting || e.CloseReason is WindowCloseReason.ApplicationShutdown or WindowCloseReason.OSShutdown)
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
    private void OnRunnersScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        var overflows = RunnersScroller.Extent.Width > RunnersScroller.Viewport.Width + 0.5;
        var margin = new Avalonia.Thickness(0, 0, 0, overflows ? 12 : 0);
        if (RunnerChips.Margin != margin)
            RunnerChips.Margin = margin;
    }

    // The mouse wheel scrolls the runner chips sideways when they don't all fit.
    private void OnRunnersWheel(object? sender, PointerWheelEventArgs e)
    {
        if (RunnersScroller.Extent.Width <= RunnersScroller.Viewport.Width || e.Delta.Y == 0)
            return;

        var x = RunnersScroller.Offset.X - e.Delta.Y * 60;
        RunnersScroller.Offset = new Avalonia.Vector(Math.Clamp(x, 0, RunnersScroller.Extent.Width - RunnersScroller.Viewport.Width), 0);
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

    private async void OnRunnerChipSelectClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.Tag is not string id)
            return;

        await _vm.SwitchRunnerAsync(id);
    }

    private async Task DeleteRunnerAsync(RunnerItemViewModel runnerEntry)
    {
        var bin = RecycleBin.Current.DisplayName;
        var confirm = new ConfirmWindow(
            "Remove runner",
            $"Remove '{runnerEntry.Name}'?\n\nMove to {bin} moves this folder and everything inside it, including mods, to the {bin}, where you can restore it:\n{runnerEntry.RunnerDirectory}\n\nRemove tracking keeps all files where they are. Close this dialog to cancel.",
            $"Move to {bin}", "Remove tracking");
        var deleteFiles = await confirm.ShowDialog<bool?>(this);
        if (deleteFiles is null) return;
        if (await _vm.DeleteRunnerAsync(runnerEntry.Id, deleteFiles.Value) && _panelRunnerId == runnerEntry.Id)
            CloseRunnerOptions();
    }

    private async void OnRunnerDeleteClick(object? sender, RoutedEventArgs e)
    {
        if (_vm.Runners.FirstOrDefault(r => r.Id == _panelRunnerId) is { } runner)
            await DeleteRunnerAsync(runner);
    }

    private void OnCreateRunnerClick(object? sender, RoutedEventArgs e) =>
        OnAddRunnerCardClick(sender, e);

    private async void OnActiveRunnerSettingsClick(object? sender, RoutedEventArgs e)
    {
        await new RunnerSetupWindow(_vm, _vm.ActiveRunner).ShowDialog<bool>(this);
    }

    private async void OnAddModClick(object? sender, RoutedEventArgs e)
    {
        if (!_vm.RequireRunner())
            return;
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

    private async Task InstallLocalAsync(IReadOnlyList<string> paths, string? importedName = null, bool enable = true)
    {
        if (!_vm.RequireRunner())
            return;
        var (entries, tempDir) = _vm.PrepareLocalSources(paths);
        var keepTemp = false;
        try
        {
            var defaultName = paths.Count == 1
                ? MainWindowViewModel.StripArchiveExtension(Path.GetFileName(paths[0].TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)))
                : Path.GetFileNameWithoutExtension(paths[0]);
            if (File.Exists(paths[0]) && !MainWindowViewModel.IsArchive(paths[0]))
                defaultName = Path.GetFileNameWithoutExtension(paths[0]);

            defaultName = importedName ?? defaultName;
            var (installerPath, installerText, installerButton) = InstallerOffer(entries, isUpdate: false, enable);
            var window = new InstallPreviewWindow(new InstallPreviewOptions(
                entries,
                _vm.ActiveFileKind,
                ModLocation.Mods,
                _vm.IsViseCoreInstalled,
                defaultName,
                RepoUrl: null,
                IsUpdate: false,
                Version: null,
                ActiveRunnerName: _vm.ActiveRunnerName,
                Evaluate: files => _vm.PreviewInstall(files, null, null),
                InstallerPath: installerPath,
                InstallerText: installerText,
                InstallerButton: installerButton));

            if (!await window.ShowDialog<bool>(this))
                return;

            if (window.InstallerToRun is { } installer)
            {
                // The installer may still be using its files; the temp sweep removes them later.
                keepTemp = true;
                await _vm.RunModInstallerAsync(installer, defaultName, preview: null);
            }
            else if (window.Result is { } request)
                await _vm.AddLocalFilesAsync(request, enable);
        }
        finally
        {
            if (!keepTemp)
                MainWindowViewModel.DiscardTemp(tempDir);
        }
    }

    private async Task InstallFromRepoAsync(string repoUrl, string? displayName)
    {
        if (!_vm.RequireRunner())
            return;
        // The VISE repo is the runner itself, not a mod: hand it to the VISE installer.
        if (MainWindowViewModel.IsViseUrl(repoUrl))
        {
            if (!_vm.IsRunnerConfigured)
                await new RunnerSetupWindow(_vm, _vm.ActiveRunner).ShowDialog<bool>(this);
            if (_vm.IsRunnerConfigured)
                await _vm.InstallViseCoreAsync();
            return;
        }

        var context = await _vm.FetchReleaseFromUrlAsync(repoUrl, displayName);
        if (context is not null)
            await ShowAssetAndInstallDialogsAsync(context);
    }

    private void OnCatalogDetailsClick(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: CatalogModViewModel mod })
            _vm.Browse.SelectCommand.Execute(mod);
    }

    private void OnCatalogLibraryClick(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: CatalogModViewModel { InstallSource: { } repo } })
            _vm.ShowInstalledMod(repo);
    }

    private void OnCatalogRepoClick(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: CatalogModViewModel { RepoUrl: { } url } })
            _vm.OpenUrlCommand.Execute(url);
    }

    private async void OnCatalogCopyClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: CatalogModViewModel { RepoUrl: { } url } } || Clipboard is null)
            return;
        try
        {
            await Clipboard.SetTextAsync(url);
            Notify("Repository link copied");
        }
        catch (Exception ex) { Notify(ex.Message, true); }
    }

    private async void OnCatalogInstallClick(object? sender, RoutedEventArgs e)
    {
        // CanInstall hides the button for launchers; this keeps it that way whatever the UI does.
        if ((sender as Control)?.Tag is not CatalogModViewModel mod || !mod.CanInstall || mod.InstallSource is null)
            return;

        _installOrigin = sender is MenuItem ? At(Fx.Mouse) : Area((Control)sender!);
        try { await InstallFromRepoAsync(mod.InstallSource, mod.Name); }
        finally { _installOrigin = null; }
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

    private async void OnBrowseRunnerChanged(object? sender, SelectionChangedEventArgs e)
    {
        // The list is rebuilt on every refresh; only a pick of another runner switches.
        if (sender is not ComboBox { SelectedItem: RunnerItemViewModel runnerEntry } ||
            string.Equals(runnerEntry.Id, _vm.ActiveRunnerId, StringComparison.OrdinalIgnoreCase))
            return;

        await _vm.SwitchRunnerAsync(runnerEntry.Id);
    }

    private async void OnUpdateClick(object? sender, RoutedEventArgs e)
    {
        if (_vm.IsBusy || sender is not Control { Tag: ModItemViewModel mod })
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

    private async void OnModToggleClick(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: ModItemViewModel { CanToggle: true } mod } &&
            _vm.ToggleModCommand.CanExecute(mod))
            await _vm.ToggleModCommand.ExecuteAsync(mod);
    }

    private async void OnModDeleteClick(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: ModItemViewModel mod } && _vm.RemoveModCommand.CanExecute(mod))
            await _vm.RemoveModCommand.ExecuteAsync(mod);
    }

    // Shared by the row's cog and context menu.
    private async void OnModOptionsClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Control { Tag: ModItemViewModel mod })
            return;

        var options = new ModOptionsWindow(mod);
        var chosen = await options.ShowDialog<bool>(this);
        if (!mod.HasGitHubLink && options.NoRepository != mod.NoRepository)
            await _vm.SetNoRepositoryAsync(mod, options.NoRepository);
        if (!chosen)
            return;

        switch (options.Choice)
        {
            case ModOption.Versions:
                await ShowVersionsAsync(mod);
                break;
            case ModOption.Rollback:
                await _vm.ResolveUpdateAsync(mod.Id, rollback: true);
                break;
            case ModOption.KeepVersion:
                if (await new ConfirmWindow("Keep this version?", "This removes the saved rollback copy for this mod.", "Keep version").ShowDialog<bool>(this))
                    await _vm.ResolveUpdateAsync(mod.Id, rollback: false);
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

    private async Task ShowAssetAndInstallDialogsAsync(ReleaseSelectionContext context, bool enable = true)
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
            await ShowInstallDialogAsync(preview, enable);
    }

    // If the files include an installer for this OS, the preview offers to run it instead of copying files.
    // Updating an installed mod prefers its update script (update.sh, update.cmd) over the installer.
    private static (string? Path, string? Text, string? Button) InstallerOffer(IReadOnlyList<string> entries, bool isUpdate, bool enable)
    {
        if (!enable)
            return (null, null, null);

        var installer = isUpdate ? InstallerDetector.FindForUpdate(entries) : InstallerDetector.Find(entries);
        if (installer is null)
        {
            // Only an installer for the other OS (e.g. install.cmd on Linux): say so instead of staying silent.
            if (InstallerDetector.FindForOtherOsOnly(entries) is { } foreign)
            {
                var thisOs = InstallerDetector.OsName(OperatingSystem.IsWindows());
                var otherOs = InstallerDetector.OsName(!OperatingSystem.IsWindows());
                return (null,
                    $"This mod comes with {Path.GetFileName(foreign)}, an installer for {otherOs}, but none for {thisOs}, so it can't be run here. " +
                    "Review the files below and pick the ones to install yourself; the mod's README usually says which it needs.",
                    null);
            }

            return (null, null, null);
        }

        var isUpdater = isUpdate && InstallerDetector.IsUpdateScript(installer);
        return (installer,
            $"This mod includes {Path.GetFileName(installer)}. It can {(isUpdater ? "update" : "install")} the mod itself, in a " +
            (OperatingSystem.IsWindows() ? "Command Prompt" : "terminal") + " window you can follow. Only run installers from mods you trust. " +
            "An external installer controls its own changes, so the conflict checks and rollback here do not apply to it.",
            isUpdater ? "Run update" : "Run installer");
    }

    private async Task ShowInstallDialogAsync(DownloadPreview preview, bool enable = true)
    {
        var keepTemp = false;
        try
        {
            var isUpdate = preview.TargetModId is not null;
            var (installerPath, installerText, installerButton) = InstallerOffer(preview.Files, isUpdate, enable);
            var window = new InstallPreviewWindow(new InstallPreviewOptions(
                preview.Files,
                _vm.ActiveFileKind,
                preview.TargetLocation ?? ModLocation.Mods,
                _vm.IsViseCoreInstalled,
                preview.DisplayName,
                GitHubReleaseParser.NormalizeRepositoryUrl(preview.Host, preview.Owner, preview.Repo),
                IsUpdate: isUpdate,
                Version: preview.Tag,
                ActiveRunnerName: _vm.ActiveRunnerName,
                Evaluate: files => _vm.PreviewInstall(files, preview.TargetModId, preview.Tag),
                InstallNotes: preview.InstallNotes,
                InstallerPath: installerPath,
                InstallerText: installerText,
                InstallerButton: installerButton));

            if (!await window.ShowDialog<bool>(this))
                return;

            if (window.InstallerToRun is { } installer)
            {
                // The installer may still be using its files; the temp sweep removes them later.
                keepTemp = true;
                await _vm.RunModInstallerAsync(installer, preview.DisplayName, preview);
            }
            else if (window.Result is { } request)
                await _vm.InstallDownloadedFilesAsync(preview, request, enable);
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

    // The question mark beside an unlinked mod's checkbox.
    private async void OnUnlinkedIconClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: ModItemViewModel mod })
            await LinkRepositoryAsync(mod);
    }

    private void OnSettingsClick(object? sender, RoutedEventArgs e) => ShowSettings();

    private async void OnAppUpdateClick(object? sender, RoutedEventArgs e) => await _vm.UpdateAppAsync();

    private void OnModRowTapped(object? sender, Avalonia.Input.TappedEventArgs e)
    {
        // The row's checkbox and buttons share its grid: their clicks do their own thing, not open the row.
        for (var v = e.Source as Avalonia.Visual; v != null && v != sender; v = Avalonia.VisualTree.VisualExtensions.GetVisualParent(v))
            if (v is Button or CheckBox)
                return;

        if (sender is Control { DataContext: ModItemViewModel mod })
        {
            mod.IsExpanded = !mod.IsExpanded;
            e.Handled = true;
        }
    }

    // The Edit button on a configuration file in an opened mod row.
    private async void OnEditConfigClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: ModFileItemViewModel file } || file.ModId is null)
            return;

        await EditConfigAsync(file);
    }

    private async Task EditConfigAsync(ModFileItemViewModel file)
    {
        var document = _vm.ReadConfig(file);
        if (document is null)
            return;

        var modName = _vm.Mods.FirstOrDefault(m => m.Id == file.ModId)?.Name ?? "Mod";
        var editor = new ConfigEditorWindow(modName, file.Name, document);
        switch (await editor.ShowDialog<ConfigEditResult>(this))
        {
            case ConfigEditResult.Saved:
                await _vm.SaveConfigAsync(file, editor.EditedText, document);
                break;
            case ConfigEditResult.Reset:
                await _vm.ResetConfigAsync(file);
                break;
        }
    }

    private void OnMinimizeClick(object? sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void OnMaximizeClick(object? sender, RoutedEventArgs e)
    {
        if (CanResize)
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();

    // Resize grips along the edges, since the window has no system frame.
    private void OnResizeGrip(object? sender, PointerPressedEventArgs e)
    {
        if (sender is Control { Tag: string edge } && CanResize && WindowState == WindowState.Normal
            && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed
            && Enum.TryParse<WindowEdge>(edge, out var we))
            BeginResizeDrag(we, e);
    }

    private static bool IsOnButton(object? source) =>
        source is Avalonia.Visual v && v.FindAncestorOfType<Button>(includeSelf: true) is not null;

    // Dragging the bar moves the window and double-clicking it maximises, as a title bar does.
    // Clicks on the buttons and tabs in it are left alone.
    private void OnTopBarPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!IsOnButton(e.Source) && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            BeginMoveDrag(e);
    }

    private void OnTopBarDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (!IsOnButton(e.Source) && CanResize)
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }

    // Buttons inside a row's clickable area must not also expand or collapse the row.
    private void OnStopTapped(object? sender, Avalonia.Input.TappedEventArgs e) => e.Handled = true;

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
