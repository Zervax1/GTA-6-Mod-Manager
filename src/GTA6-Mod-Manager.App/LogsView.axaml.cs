using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Gta6ModManager.App.Services;
using Gta6ModManager.App.ViewModels;
using Gta6ModManager.Core.Infrastructure;

namespace Gta6ModManager.App;

// The Logs tab: sources on the left (the manager and each runner session), the selected one's lines on the right.
public partial class LogsView : UserControl
{
    private LogsViewModel? _vm;
    private bool _scrollQueued;

    public LogsView()
    {
        InitializeComponent();
        // Scrolling up to read stops following; the follow button turns it back on.
        LinesList.AddHandler(PointerWheelChangedEvent, (_, e) =>
        {
            if (e.Delta.Y > 0 && _vm is not null)
                _vm.Follow = false;
        }, RoutingStrategies.Tunnel);
    }

    public TextBox SearchBox => LogSearchBox;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_vm is not null)
            _vm.LinesAppended -= OnLinesAppended;
        _vm = DataContext as LogsViewModel;
        if (_vm is not null)
            _vm.LinesAppended += OnLinesAppended;
    }

    private void OnLinesAppended()
    {
        if (_vm is not { Follow: true } || _scrollQueued)
            return;
        _scrollQueued = true;
        Dispatcher.UIThread.Post(() =>
        {
            _scrollQueued = false;
            if (_vm is { Follow: true, Lines.Count: > 0 })
                LinesList.ScrollIntoView(_vm.Lines.Count - 1);
        }, DispatcherPriority.Background);
    }

    private void OnFollowClick(object? sender, RoutedEventArgs e)
    {
        if (_vm is null)
            return;
        _vm.Follow = !_vm.Follow;
        OnLinesAppended();
    }

    private void OnViewClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { Tag: LogViewChoice view })
            _vm?.SelectView(view);
    }

    private void OnDetailClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { Tag: LogLineItem line })
            line.IsExpanded = !line.IsExpanded;
    }

    private void OnLinesKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.C && e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            _ = CopyAsync(selectedOnly: true);
            e.Handled = true;
        }
    }

    private async void OnCopyClick(object? sender, RoutedEventArgs e) => await CopyAsync(selectedOnly: true);

    private async void OnCopyAllClick(object? sender, RoutedEventArgs e) => await CopyAsync(selectedOnly: false);

    private void OnClearSelectionClick(object? sender, RoutedEventArgs e) => LinesList.SelectedItems?.Clear();

    // The selected lines in list order, or every line shown when none are selected.
    private async Task CopyAsync(bool selectedOnly)
    {
        if (_vm is null || TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard)
            return;

        var selected = LinesList.SelectedItems?.OfType<LogLineItem>().ToHashSet() ?? [];
        var lines = selectedOnly && selected.Count > 0 ? _vm.Lines.Where(selected.Contains) : _vm.Lines;
        var text = LogsViewModel.LinesText(lines);
        try { await clipboard.SetTextAsync(text); }
        catch (Exception ex) { Log.Warn($"Clipboard unavailable: {ex.Message}"); }
    }

    private void OnOpenFolderClick(object? sender, RoutedEventArgs e)
    {
        var folder = _vm?.SelectedFolder ?? Log.Directory;
        try { Directory.CreateDirectory(folder); } catch { /* opening fails below and says nothing */ }
        ShellOpen.Folder(folder);
    }

    private async void OnSaveReportClick(object? sender, RoutedEventArgs e)
    {
        if (_vm is null || TopLevel.GetTopLevel(this) is not { } top)
            return;

        var file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save logs for a bug report",
            SuggestedFileName = $"GTA6-Mod-Manager-logs-{DateTime.Now:yyyy-MM-dd-HHmm}.txt",
            DefaultExtension = "txt",
            FileTypeChoices = [new FilePickerFileType("Text file") { Patterns = ["*.txt"] }],
            ShowOverwritePrompt = true
        });
        if (file?.TryGetLocalPath() is not { } path)
            return;

        try
        {
            var session = _vm.ReportSession;
            var report = await Task.Run(() => LogsViewModel.BuildReport(session));
            await File.WriteAllTextAsync(path, report);
            Log.Info($"Saved logs for a bug report to {path}.");
        }
        catch (Exception ex)
        {
            Log.Error($"Could not save the bug report to {path}.", ex);
        }
    }
}
