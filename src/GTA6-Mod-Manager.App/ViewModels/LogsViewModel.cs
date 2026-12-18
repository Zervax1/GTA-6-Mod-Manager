using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Text;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using Gta6ModManager.Core.Infrastructure;
using Gta6ModManager.Core.Services;

namespace Gta6ModManager.App.ViewModels;

// One line on the Logs tab: a line of the manager's log, or a line a runner printed.
public sealed partial class LogLineItem : ObservableObject
{
    public LogLineItem(LogLevel level, string time, string source, string message, string? detail = null)
    {
        Level = level;
        Time = time;
        Source = source;
        Message = message;
        Detail = detail;
    }

    public LogLevel Level { get; }
    public string Time { get; }
    public string Source { get; }
    public string Message { get; }
    public string? Detail { get; }

    public bool HasDetail => Detail is not null;
    public bool IsError => Level == LogLevel.Error;
    public bool IsWarn => Level == LogLevel.Warn;
    public bool IsDebug => Level == LogLevel.Debug;
    public string LevelText => Level switch
    {
        LogLevel.Error => "ERROR",
        LogLevel.Warn => "WARN",
        LogLevel.Debug => "DEBUG",
        _ => "INFO"
    };

    [ObservableProperty]
    private bool _isExpanded;

    public string ToText()
    {
        var head = Time.Length > 0 ? $"{Time} {LevelText,-5} {Source,-7} {Message}" : $"{Source,-7} {Message}";
        return Detail is null ? head : head + "\n    " + Detail.Replace("\n", "\n    ");
    }

    public static LogLineItem From(LogEntry entry) =>
        new(entry.Level, entry.Time.ToString("HH:mm:ss.fff"), entry.Source, entry.Message, entry.Detail);

    // A line of a runner's output. Lines starting "==" are the manager's own notes about the start and end. Wine and
    // Proton mark their channels (0024:err:module:..., fixme:, warn:), which gives the rest a level.
    public static LogLineItem FromOutput(string line, string source)
    {
        line = StripAnsi(line);
        if (line.StartsWith("== ", StringComparison.Ordinal))
            return new LogLineItem(line.Contains("Could not start", StringComparison.Ordinal) ? LogLevel.Error : LogLevel.Info,
                string.Empty, "Manager", line[3..]);
        return new LogLineItem(Classify(line), string.Empty, source, line);
    }

    private static readonly System.Text.RegularExpressions.Regex Ansi = new(@"\x1B\[[0-9;?]*[A-Za-z]", System.Text.RegularExpressions.RegexOptions.Compiled);
    // VISE writes "[WARN] message"; larp (tracing) writes "<time>  WARN target: message".
    private static readonly System.Text.RegularExpressions.Regex Marked = new(
        @"^(?:\[(?<l>TRACE|DEBUG|INFO|WARN|ERROR)\]|\S+\s+(?<l>TRACE|DEBUG|INFO|WARN|ERROR)\s)", System.Text.RegularExpressions.RegexOptions.Compiled);

    public static string StripAnsi(string line) => line.Contains('\x1B') ? Ansi.Replace(line, string.Empty) : line;

    public static LogLevel Classify(string line)
    {
        var marked = Marked.Match(line);
        if (marked.Success)
            return marked.Groups["l"].Value switch
            {
                "ERROR" => LogLevel.Error,
                "WARN" => LogLevel.Warn,
                "INFO" => LogLevel.Info,
                _ => LogLevel.Debug
            };

        if (line.Contains(":err:", StringComparison.Ordinal) || line.StartsWith("err:", StringComparison.Ordinal)
            || line.Contains("error", StringComparison.OrdinalIgnoreCase) || line.Contains("exception", StringComparison.OrdinalIgnoreCase)
            || line.Contains("segmentation fault", StringComparison.OrdinalIgnoreCase))
            return LogLevel.Error;
        if (line.Contains(":warn:", StringComparison.Ordinal) || line.StartsWith("warn:", StringComparison.Ordinal)
            || line.Contains("warning", StringComparison.OrdinalIgnoreCase))
            return LogLevel.Warn;
        if (line.Contains(":fixme:", StringComparison.Ordinal) || line.StartsWith("fixme:", StringComparison.Ordinal)
            || line.Contains(":trace:", StringComparison.Ordinal))
            return LogLevel.Debug;
        return LogLevel.Info;
    }
}

// One of a session's logs, as a switch above the lines: its output, larp's log, VISE's, Proton's...
public sealed partial class LogViewChoice : ObservableObject
{
    public LogViewChoice(string label, string path, long offset)
    {
        Label = label;
        Path = path;
        Offset = offset;
    }

    public string Label { get; }
    public string Path { get; }
    public long Offset { get; }

    [ObservableProperty]
    private bool _isSelected;
}

// An entry in the list on the left: the manager's own log, or one runner session.
public sealed partial class LogSourceItem : ObservableObject
{
    public LogSourceItem(RunnerSession? session)
    {
        Session = session;
        Refresh();
    }

    public RunnerSession? Session { get; }
    public bool IsManager => Session is null;
    public string Title => Session?.Info.RunnerName ?? "Mod manager";
    public string Initial => IsManager ? "M" : Title.Trim().Length > 0 ? Title.Trim()[..1].ToUpperInvariant() : "?";

    [ObservableProperty] private string _subtitle = string.Empty;
    [ObservableProperty] private string _stateText = string.Empty;
    [ObservableProperty] private bool _isRunning;
    [ObservableProperty] private bool _isOk;
    [ObservableProperty] private bool _isWarn;
    [ObservableProperty] private bool _isError;
    [ObservableProperty] private bool _isMuted;

    public void Refresh()
    {
        if (Session is not { } s)
        {
            Subtitle = $"Since {Program.StartedAt:HH:mm}";
            StateText = "Running";
            SetKind(running: true);
            return;
        }

        var day = s.Info.StartedAt.Date == DateTime.Today ? "Today" : s.Info.StartedAt.Date == DateTime.Today.AddDays(-1) ? "Yesterday" : s.Info.StartedAt.ToString("d MMM");
        Subtitle = $"{day} {s.Info.StartedAt:HH:mm}  ·  {RunnerSessions.FormatDuration(s.Duration)}";
        switch (s.State)
        {
            case RunnerSessionState.Running:
                StateText = "Running";
                SetKind(running: true);
                break;
            case RunnerSessionState.Failed:
                StateText = s.Info.ExitCode == -1 && s.Info.Pid is null ? "Did not start"
                    : $"Failed (code {(s.Info.ExitCode is { } failed ? RunnerSessions.DescribeExitCode(failed) : "unknown")})";
                SetKind(error: true);
                break;
            case RunnerSessionState.ExitedEarly:
                StateText = "Exited early";
                SetKind(warn: true);
                break;
            case RunnerSessionState.Exited when s.Info.StoppedByUser:
                StateText = "Stopped from the manager";
                SetKind(ok: true);
                break;
            case RunnerSessionState.Exited:
                StateText = s.Info.ExitCode is { } code ? $"Exited (code {code})" : "Exited";
                SetKind(ok: true);
                break;
            default:
                StateText = "Ended while the manager was closed";
                Subtitle = $"{day} {s.Info.StartedAt:HH:mm}";
                SetKind(muted: true);
                break;
        }
    }

    private void SetKind(bool running = false, bool ok = false, bool warn = false, bool error = false, bool muted = false)
    {
        IsRunning = running;
        IsOk = ok;
        IsWarn = warn;
        IsError = error;
        IsMuted = muted;
    }
}

// The Logs tab. The manager's log comes from Log (the lines kept in memory, then each new one as it's written); a runner
// session's lines are read from its output.log (or Proton's debug log) and followed while it runs. New lines are handed
// to the list in batches a few times a second, so a runner that prints a lot can't stall the window.
public sealed partial class LogsViewModel : ObservableObject
{
    private const int MaxManagerLines = 5000;
    private const int MaxRunnerLines = 20000;

    private readonly ConcurrentQueue<LogEntry> _incoming = new();
    private readonly ConcurrentQueue<RunnerSession> _changed = new();
    private readonly List<LogLineItem> _managerLines = new();
    private readonly List<LogLineItem> _runnerLines = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private readonly LogSourceItem _manager = new(null);
    private FileTail? _tail;
    private int _tick;

    public static readonly string[] LevelChoices = ["Everything", "Info and above", "Warnings and errors", "Errors only"];

    public LogsViewModel()
    {
        Sources.Add(_manager);
        foreach (var line in Log.Snapshot())
            _managerLines.Add(LogLineItem.From(line));

        Log.Entry += entry => _incoming.Enqueue(entry);
        RunnerSessions.Started += session => Dispatcher.UIThread.Post(() => AddSession(session, select: false));

        // Reading past sessions touches the disk: do it after the window is up.
        Dispatcher.UIThread.Post(() =>
        {
            foreach (var session in RunnerSessions.All.Reverse())
                AddSession(session, select: false);
        }, DispatcherPriority.Background);

        _selectedSource = _manager;
        Rebuild();
        _timer.Tick += (_, _) => OnTick();
        _timer.Start();
    }

    public ObservableCollection<LogSourceItem> Sources { get; } = new();

    // What the list on the right shows, after the level and search filters.
    public ObservableCollection<LogLineItem> Lines { get; } = new();

    public IReadOnlyList<string> Levels => LevelChoices;

    // Raised after lines were added at the end, so the view can scroll down when following.
    public event Action? LinesAppended;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSessionSelected))]
    [NotifyPropertyChangedFor(nameof(HeaderTitle))]
    private LogSourceItem? _selectedSource;

    [ObservableProperty]
    private string _selectedLevel = LevelChoices[1];

    [ObservableProperty]
    private string _searchText = string.Empty;

    // Keep the newest line in view.
    [ObservableProperty]
    private bool _follow = true;

    // The logs of the selected session: its output, then the runner's and the mods' own files once they are written.
    public ObservableCollection<LogViewChoice> Views { get; } = new();
    private LogViewChoice? _view;

    [ObservableProperty]
    private bool _hasViews;

    [ObservableProperty]
    private string _headerDetails = string.Empty;

    [ObservableProperty]
    private string _countText = string.Empty;

    [ObservableProperty]
    private string _skippedText = string.Empty;

    // Whether the tab is on screen: runner files are only read then, so coming back catches up on what was missed.
    public bool IsActive
    {
        get => _isActive;
        set
        {
            if (_isActive == value)
                return;
            _isActive = value;
            if (value && SelectedSource?.Session is not null)
            {
                SelectedSource.Refresh();
                if (!RefreshViews(SelectedSource.Session))
                    Append(ReadTail());
                UpdateHeader();
            }
        }
    }

    private bool _isActive;

    public bool IsSessionSelected => SelectedSource?.Session is not null;
    public string HeaderTitle => SelectedSource?.Session is { } s ? s.Info.RunnerName : "Mod manager";

    public string? SelectedFolder => SelectedSource?.Session?.Folder ?? Log.Directory;

    partial void OnSelectedSourceChanged(LogSourceItem? value)
    {
        _view = null;
        Views.Clear();
        HasViews = false;
        if (value?.Session is { } session)
            RefreshViews(session, reload: false);
        LoadSource();
    }

    // Shows a session (the crash notice's "Show logs").
    public void SelectSession(RunnerSession session)
    {
        if (Sources.FirstOrDefault(s => s.Session == session) is { } item)
            SelectedSource = item;
    }

    public void SelectView(LogViewChoice view)
    {
        if (view == _view)
            return;
        _view = view;
        foreach (var v in Views)
            v.IsSelected = v == view;
        LoadSource();
    }

    // Rebuilds the switches from what the session has now (a log appears once the run writes it; when the session ends,
    // its logs move to the copies in its folder). Keeps the selected log by name. Returns true when it reloaded.
    private bool RefreshViews(RunnerSession session, bool reload = true)
    {
        var wanted = new List<(string Label, string Path, long Offset)> { ("Output", session.OutputPath, 0) };
        wanted.AddRange(session.LogViews().Select(v => (v.Label, v.Path, v.Offset)));
        if (Views.Select(v => (v.Label, v.Path, v.Offset)).SequenceEqual(wanted))
            return false;

        var keep = _view?.Label;
        var oldPath = _view?.Path;
        Views.Clear();
        foreach (var (label, path, offset) in wanted)
            Views.Add(new LogViewChoice(label, path, offset));
        _view = Views.FirstOrDefault(v => v.Label == keep) ?? Views[0];
        foreach (var v in Views)
            v.IsSelected = v == _view;
        HasViews = Views.Count > 1;

        if (!reload || _view.Path == oldPath)
            return false;
        LoadSource();
        return true;
    }
    partial void OnSelectedLevelChanged(string value) => Rebuild();
    partial void OnSearchTextChanged(string value) => Rebuild();

    private void AddSession(RunnerSession session, bool select)
    {
        if (Sources.Any(s => s.Session == session))
            return;
        var item = new LogSourceItem(session);
        session.Changed += s => _changed.Enqueue(s);
        // Newest sessions right below the manager.
        Sources.Insert(1, item);
        if (select)
            SelectedSource = item;
    }

    private void LoadSource()
    {
        _runnerLines.Clear();
        _tail = null;
        SkippedText = string.Empty;

        if (SelectedSource?.Session is { } session)
        {
            var view = _view ?? new LogViewChoice("Output", session.OutputPath, 0);
            _tail = new FileTail(view.Path, view.Offset);
            ReadTail();
            if (_tail.SkippedStart)
                SkippedText = "Only the end of this large file is shown. Open the folder to see all of it.";
        }

        UpdateHeader();
        Rebuild();
    }

    private string TailSource => _view is null || _view.Label == "Output" ? "Game" : _view.Label;

    // Reads what the session's file gained; returns the new lines.
    private List<LogLineItem> ReadTail()
    {
        if (_tail is null)
            return [];
        var added = _tail.ReadNew().Select(l => LogLineItem.FromOutput(l, TailSource)).ToList();
        _runnerLines.AddRange(added);
        if (_runnerLines.Count > MaxRunnerLines)
            _runnerLines.RemoveRange(0, _runnerLines.Count - MaxRunnerLines);
        return added;
    }

    private void OnTick()
    {
        var newManager = new List<LogLineItem>();
        while (_incoming.TryDequeue(out var entry))
            newManager.Add(LogLineItem.From(entry));
        if (newManager.Count > 0)
        {
            _managerLines.AddRange(newManager);
            if (_managerLines.Count > MaxManagerLines)
                _managerLines.RemoveRange(0, _managerLines.Count - MaxManagerLines);
        }

        var ended = false;
        while (_changed.TryDequeue(out var session))
        {
            Sources.FirstOrDefault(s => s.Session == session)?.Refresh();
            ended |= SelectedSource?.Session == session;
        }

        if (SelectedSource?.IsManager == true)
        {
            Append(newManager);
            return;
        }

        if (!IsActive || SelectedSource?.Session is not { } current)
            return;

        // Following a running session: read the file and tick its clock. Once more after it ends, for its last lines.
        if (current.State == RunnerSessionState.Running || ended)
        {
            Append(ReadTail());
            if (++_tick % 5 == 0 || ended)
            {
                SelectedSource.Refresh();
                RefreshViews(current);
                UpdateHeader();
            }
        }
    }

    private void UpdateHeader()
    {
        if (SelectedSource?.Session is not { } s)
        {
            HeaderDetails = $"Started {Program.StartedAt:HH:mm:ss}  ·  Debug lines are kept here, and written to the log file only with --debug";
            return;
        }

        var parts = new List<string> { s.Info.StartedAt.ToString("yyyy-MM-dd HH:mm:ss") };
        if (s.Info.Pid is { } pid)
            parts.Add($"process {pid}");
        parts.Add(RunnerSessions.FormatDuration(s.Duration));
        parts.Add(SelectedSource.StateText);
        if (s.Info.ProtonDebugLog)
            parts.Add("Proton debug log on");
        HeaderDetails = string.Join("  ·  ", parts);
    }

    private IReadOnlyList<LogLineItem> AllLines => SelectedSource?.IsManager != false ? _managerLines : _runnerLines;

    private LogLevel MinLevel => Array.IndexOf(LevelChoices, SelectedLevel) switch
    {
        0 => LogLevel.Debug,
        2 => LogLevel.Warn,
        3 => LogLevel.Error,
        _ => LogLevel.Info
    };

    private bool Matches(LogLineItem line, LogLevel min, string search) =>
        line.Level >= min && (search.Length == 0
            || line.Message.Contains(search, StringComparison.OrdinalIgnoreCase)
            || line.Source.Contains(search, StringComparison.OrdinalIgnoreCase)
            || (line.Detail?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false));

    private void Rebuild()
    {
        var min = MinLevel;
        var search = SearchText.Trim();
        Lines.Clear();
        foreach (var line in AllLines)
            if (Matches(line, min, search))
                Lines.Add(line);
        UpdateCount();
        LinesAppended?.Invoke();
    }

    private void Append(List<LogLineItem> added)
    {
        if (added.Count == 0)
            return;
        var min = MinLevel;
        var search = SearchText.Trim();
        var any = false;
        foreach (var line in added)
        {
            if (!Matches(line, min, search))
                continue;
            Lines.Add(line);
            any = true;
        }

        var limit = SelectedSource?.IsManager == true ? MaxManagerLines : MaxRunnerLines;
        while (Lines.Count > limit)
            Lines.RemoveAt(0);
        UpdateCount();
        if (any)
            LinesAppended?.Invoke();
    }

    private void UpdateCount()
    {
        var total = AllLines.Count;
        CountText = Lines.Count == total ? $"{total} lines" : $"{Lines.Count} of {total} lines";
    }

    public static string LinesText(IEnumerable<LogLineItem> lines) => string.Join('\n', lines.Select(l => l.ToText()));

    // One text for a bug report: the manager's log since it started and the newest runner session's output, with the
    // home folder written as ~ so the user's name doesn't travel with it.
    public RunnerSession? ReportSession => SelectedSource?.Session ?? RunnerSessions.All.FirstOrDefault();

    // Safe off the UI thread.
    public static string BuildReport(RunnerSession? session)
    {
        var report = new StringBuilder()
            .Append("GTA 6 Mod Manager ").Append(Services.AppInstaller.Version).Append(" report, ").Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")).Append('\n')
            .Append(System.Runtime.InteropServices.RuntimeInformation.OSDescription).Append('\n')
            .Append("\n==== Manager log ====\n")
            .Append(LinesText(Log.Snapshot().Select(LogLineItem.From))).Append('\n');

        if (session is not null)
        {
            report.Append($"\n==== Runner session: {session.Info.RunnerName}, {session.Info.StartedAt:yyyy-MM-dd HH:mm:ss}, {session.State} ====\n");
            var tail = new FileTail(session.OutputPath);
            var lines = tail.ReadNew();
            if (lines.Count > 3000)
            {
                report.Append($"(the first {lines.Count - 3000} lines are left out)\n");
                lines = lines.GetRange(lines.Count - 3000, 3000);
            }
            report.Append(string.Join('\n', lines)).Append('\n');

            foreach (var view in session.LogViews())
            {
                var viewLines = new FileTail(view.Path, view.Offset).ReadNew();
                report.Append($"\n==== {view.Label} ({Path.GetFileName(view.Path)}) ====\n");
                if (viewLines.Count > 1500)
                {
                    report.Append($"(the first {viewLines.Count - 1500} lines are left out)\n");
                    viewLines = viewLines.GetRange(viewLines.Count - 1500, 1500);
                }
                report.Append(string.Join('\n', viewLines)).Append('\n');
            }
        }

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var text = report.ToString();
        return home.Length > 1 ? text.Replace(home, "~", StringComparison.OrdinalIgnoreCase) : text;
    }
}
