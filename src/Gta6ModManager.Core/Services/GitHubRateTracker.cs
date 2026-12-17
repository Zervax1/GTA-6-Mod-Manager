using Gta6ModManager.Core.Infrastructure;

namespace Gta6ModManager.Core.Services;

// Counts calls to api.github.com over a rolling hour. Unauthenticated clients get 60 per hour,
// so the UI warns at WarningThreshold. Timestamps are kept on disk so restarts don't reset the count.
public sealed class GitHubRateTracker
{
    public const int WarningThreshold = 45;
    public const int HourlyLimit = 60;

    public static GitHubRateTracker Shared { get; } = new(Path.Combine(ConfigStore.GetDefaultAppDataDir(), "github-calls.txt"));

    private readonly string _path;
    private readonly object _gate = new();
    private readonly List<DateTimeOffset> _calls = new();

    public GitHubRateTracker(string path)
    {
        _path = path;
        try
        {
            if (File.Exists(path))
            {
                foreach (var line in File.ReadAllLines(path))
                {
                    if (DateTimeOffset.TryParse(line, out var at))
                        _calls.Add(at);
                }
            }
        }
        catch
        {
            // A broken log only means the warning may come late.
        }
    }

    // Raised after each recorded call with the number of calls in the last hour.
    public event Action<int>? CallRecorded;

    public int CallsInLastHour
    {
        get
        {
            lock (_gate)
            {
                Prune();
                return _calls.Count;
            }
        }
    }

    public void RecordCall()
    {
        int count;
        lock (_gate)
        {
            _calls.Add(DateTimeOffset.UtcNow);
            Prune();
            count = _calls.Count;

            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
                File.WriteAllLines(_path, _calls.Select(c => c.ToString("O")));
            }
            catch
            {
                // Persisting is best effort.
            }
        }

        CallRecorded?.Invoke(count);
    }

    private void Prune()
    {
        var cutoff = DateTimeOffset.UtcNow.AddHours(-1);
        _calls.RemoveAll(c => c < cutoff);
    }
}
