using HomeNetworkWatcher.Core.Storage;

namespace HomeNetworkWatcher.Core.Bandwidth;

public sealed record AppUsage(
    string Key,
    string Name,
    string? Path,
    double DownloadPerSecond,
    double UploadPerSecond,
    long TodayDownloaded,
    long TodayUploaded,
    int Connections);

public sealed record TimelinePoint(DateTimeOffset Minute, long Downloaded, long Uploaded);

public sealed record BandwidthSnapshot(
    TrafficMode Mode,
    string? Problem,
    double TotalDownloadPerSecond,
    double TotalUploadPerSecond,
    IReadOnlyList<AppUsage> Apps,
    IReadOnlyList<TimelinePoint> LastHour);

/// <summary>A day's bytes per app, saved as usage\yyyy-mm-dd.json.</summary>
public sealed class DailyUsage
{
    public DateOnly Day { get; set; }
    public Dictionary<string, AppDay> Apps { get; set; } = [];
}

public sealed class AppDay
{
    public string Name { get; set; } = "";
    public string? Path { get; set; }
    public long Sent { get; set; }
    public long Received { get; set; }
}

/// <summary>
/// Turns raw byte counts into what the Apps tab shows: speed now (averaged over a few seconds), today's
/// totals per app, open connections, and a per-minute chart of the whole PC's traffic for the last hour.
/// Call <see cref="Tick"/> about once a second.
/// </summary>
public sealed class BandwidthTracker : IDisposable
{
    public const int RateWindowSeconds = 5;
    public const int TimelineMinutes = 60;
    public static readonly TimeSpan SaveEvery = TimeSpan.FromMinutes(1);
    public static readonly TimeSpan IdleAppsKept = TimeSpan.FromMinutes(2);

    private readonly ITrafficSource _traffic;
    private readonly IAdapterCounters _adapters;
    private readonly IConnectionCounter _connections;
    private readonly IProcessNamer _namer;
    private readonly IClock _clock;
    private readonly JsonStore? _store;
    private readonly Dictionary<string, AppState> _apps = [];
    private readonly Dictionary<long, (long Down, long Up)> _totalSeconds = [];
    private readonly SortedDictionary<long, (long Down, long Up)> _minutes = [];
    private readonly object _lock = new();
    private (long Sent, long Received)? _lastTotals;
    private DailyUsage _today;
    private DateTimeOffset _lastSave;
    private IReadOnlyDictionary<int, int> _connectionCounts = new Dictionary<int, int>();
    private DateTimeOffset _lastConnectionCount = DateTimeOffset.MinValue;

    public BandwidthTracker(
        ITrafficSource traffic,
        IAdapterCounters adapters,
        IConnectionCounter connections,
        IProcessNamer namer,
        IClock clock,
        JsonStore? store)
    {
        _traffic = traffic;
        _adapters = adapters;
        _connections = connections;
        _namer = namer;
        _clock = clock;
        _store = store;
        var day = Today();
        _today = store?.LoadUsage(day) ?? new DailyUsage { Day = day };
        _lastSave = clock.Now;
    }

    public void Tick()
    {
        var now = _clock.Now;
        var second = now.ToUnixTimeSeconds();
        lock (_lock)
        {
            RollDayIfNeeded();

            foreach (var group in _traffic.Drain().GroupBy(p => _namer.Identify(p.ProcessId)))
            {
                var app = GetApp(group.Key);
                var sent = group.Sum(p => p.Sent);
                var received = group.Sum(p => p.Received);
                app.Add(second, received, sent);
                app.LastActive = now;
                var day = GetDay(group.Key);
                day.Sent += sent;
                day.Received += received;
            }

            var totals = _adapters.ReadTotals();
            if (_lastTotals is { } last)
            {
                var down = totals.Received - last.Received;
                var up = totals.Sent - last.Sent;
                if (down >= 0 && up >= 0)
                {
                    Add(_totalSeconds, second, down, up);
                    var minute = second / 60;
                    _minutes[minute] = _minutes.TryGetValue(minute, out var m) ? (m.Down + down, m.Up + up) : (down, up);
                }
            }

            _lastTotals = totals;
            Prune(second);

            if (now - _lastConnectionCount >= TimeSpan.FromSeconds(3))
            {
                _connectionCounts = _connections.CountByProcess();
                _lastConnectionCount = now;
            }

            if (now - _lastSave >= SaveEvery)
            {
                Save();
            }
        }
    }

    public BandwidthSnapshot Snapshot()
    {
        var now = _clock.Now;
        var second = now.ToUnixTimeSeconds();
        lock (_lock)
        {
            var connectionsByApp = new Dictionary<string, (AppIdentity Id, int Count)>();
            foreach (var (pid, count) in _connectionCounts)
            {
                var id = _namer.Identify(pid);
                connectionsByApp[id.Key] = connectionsByApp.TryGetValue(id.Key, out var c) ? (id, c.Count + count) : (id, count);
            }

            var keys = _today.Apps.Keys
                .Concat(connectionsByApp.Keys)
                .Concat(_apps.Where(a => now - a.Value.LastActive < IdleAppsKept).Select(a => a.Key))
                .Distinct();

            var apps = new List<AppUsage>();
            foreach (var key in keys)
            {
                _apps.TryGetValue(key, out var state);
                _today.Apps.TryGetValue(key, out var day);
                connectionsByApp.TryGetValue(key, out var conn);
                var identity = state?.Identity ?? conn.Id ?? new AppIdentity(key, day?.Name ?? key, day?.Path);
                var (down, up) = state?.Rate(second) ?? (0, 0);
                apps.Add(new AppUsage(key, identity.Name, identity.Path, down, up, day?.Received ?? 0, day?.Sent ?? 0, conn.Count));
            }

            apps = apps
                .OrderByDescending(a => a.DownloadPerSecond + a.UploadPerSecond)
                .ThenByDescending(a => a.TodayDownloaded + a.TodayUploaded)
                .ThenByDescending(a => a.Connections)
                .ThenBy(a => a.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            var (totalDown, totalUp) = Rate(_totalSeconds, second);
            var firstMinute = (second / 60) - TimelineMinutes + 1;
            var timeline = Enumerable.Range(0, TimelineMinutes)
                .Select(i => firstMinute + i)
                .Select(m => _minutes.TryGetValue(m, out var v)
                    ? new TimelinePoint(DateTimeOffset.FromUnixTimeSeconds(m * 60).ToOffset(now.Offset), v.Down, v.Up)
                    : new TimelinePoint(DateTimeOffset.FromUnixTimeSeconds(m * 60).ToOffset(now.Offset), 0, 0))
                .ToList();

            return new BandwidthSnapshot(_traffic.Mode, _traffic.Problem, totalDown, totalUp, apps, timeline);
        }
    }

    public void Save()
    {
        lock (_lock)
        {
            _store?.SaveUsage(_today);
            _lastSave = _clock.Now;
        }
    }

    public void Dispose()
    {
        Save();
        _traffic.Dispose();
    }

    private DateOnly Today() => DateOnly.FromDateTime(_clock.Now.DateTime);

    private void RollDayIfNeeded()
    {
        var day = Today();
        if (day == _today.Day)
        {
            return;
        }

        _store?.SaveUsage(_today);
        _today = new DailyUsage { Day = day };
    }

    private AppState GetApp(AppIdentity identity)
    {
        if (!_apps.TryGetValue(identity.Key, out var app))
        {
            app = new AppState(identity);
            _apps[identity.Key] = app;
        }

        return app;
    }

    private AppDay GetDay(AppIdentity identity)
    {
        if (!_today.Apps.TryGetValue(identity.Key, out var day))
        {
            day = new AppDay { Name = identity.Name, Path = identity.Path };
            _today.Apps[identity.Key] = day;
        }

        return day;
    }

    private void Prune(long second)
    {
        foreach (var old in _totalSeconds.Keys.Where(s => s <= second - RateWindowSeconds).ToList())
        {
            _totalSeconds.Remove(old);
        }

        foreach (var app in _apps.Values)
        {
            app.Prune(second);
        }

        var oldestMinute = (second / 60) - TimelineMinutes;
        foreach (var old in _minutes.Keys.Where(m => m <= oldestMinute).ToList())
        {
            _minutes.Remove(old);
        }
    }

    private static void Add(Dictionary<long, (long Down, long Up)> buckets, long second, long down, long up) =>
        buckets[second] = buckets.TryGetValue(second, out var b) ? (b.Down + down, b.Up + up) : (down, up);

    /// <summary>Average bytes per second over the last few whole seconds, including the current one.</summary>
    private static (double Down, double Up) Rate(Dictionary<long, (long Down, long Up)> buckets, long second)
    {
        long down = 0, up = 0;
        foreach (var (s, v) in buckets)
        {
            if (s > second - RateWindowSeconds && s <= second)
            {
                down += v.Down;
                up += v.Up;
            }
        }

        return ((double)down / RateWindowSeconds, (double)up / RateWindowSeconds);
    }

    private sealed class AppState(AppIdentity identity)
    {
        private readonly Dictionary<long, (long Down, long Up)> _seconds = [];

        public AppIdentity Identity { get; } = identity;
        public DateTimeOffset LastActive { get; set; }

        public void Add(long second, long down, long up) => BandwidthTracker.Add(_seconds, second, down, up);

        public (double Down, double Up) Rate(long second) => BandwidthTracker.Rate(_seconds, second);

        public void Prune(long second)
        {
            foreach (var old in _seconds.Keys.Where(s => s <= second - RateWindowSeconds).ToList())
            {
                _seconds.Remove(old);
            }
        }
    }
}
