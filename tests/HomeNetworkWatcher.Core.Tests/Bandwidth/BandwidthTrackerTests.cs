using HomeNetworkWatcher.Core.Bandwidth;
using HomeNetworkWatcher.Core.Storage;
using Moq;
using static HomeNetworkWatcher.Core.Tests.TestData;

namespace HomeNetworkWatcher.Core.Tests.Bandwidth;

[TestClass]
public sealed class BandwidthTrackerTests : IDisposable
{
    private const int ChromeTab1 = 100;
    private const int ChromeTab2 = 101;
    private const int Spotify = 200;
    private const int SvcHost = 300;

    private readonly TempFolder _folder = new();
    private readonly FakeClock _clock = new(At(9));
    private readonly FakeTrafficSource _traffic = new();
    private readonly FakeAdapterCounters _adapters = new();
    private readonly Mock<IConnectionCounter> _connections = new();
    private readonly Mock<IProcessNamer> _namer = new();

    public BandwidthTrackerTests()
    {
        _connections.Setup(c => c.CountByProcess()).Returns(new Dictionary<int, int>());
        _namer.Setup(n => n.Identify(It.IsAny<int>())).Returns((int pid) => new AppIdentity($"pid{pid}", $"Process {pid}", null));
        _namer.Setup(n => n.Identify(It.IsIn(ChromeTab1, ChromeTab2))).Returns(new AppIdentity("chrome", "Google Chrome", "/opt/chrome/chrome"));
        _namer.Setup(n => n.Identify(Spotify)).Returns(new AppIdentity("spotify", "Spotify", "/opt/spotify/spotify"));
        _namer.Setup(n => n.Identify(SvcHost)).Returns(new AppIdentity("svchost", "Service Host", null));
    }

    public void Dispose() => _folder.Dispose();

    [TestMethod]
    public void TrafficEverySecond_Snapshot_AveragesOverFiveSecondWindow()
    {
        var tracker = Tracker();

        for (var i = 0; i < 5; i++)
        {
            _traffic.Enqueue(new ProcessBytes(Spotify, Sent: 200, Received: 1000));
            TickThenAdvance(tracker);
        }

        _clock.Advance(TimeSpan.FromSeconds(-1));
        var spotify = tracker.Snapshot().Apps.Single(a => a.Key == "spotify");
        Assert.AreEqual(1000d, spotify.DownloadPerSecond);
        Assert.AreEqual(200d, spotify.UploadPerSecond);
    }

    [TestMethod]
    public void OneBurst_Snapshot_IsSpreadOverWindow()
    {
        var tracker = Tracker();
        _traffic.Enqueue(new ProcessBytes(Spotify, 0, 5000));

        tracker.Tick();

        Assert.AreEqual(1000d, tracker.Snapshot().Apps.Single(a => a.Key == "spotify").DownloadPerSecond);
    }

    [TestMethod]
    public void TrafficOlderThanWindow_Snapshot_RateFallsToZeroButTodayKeepsIt()
    {
        var tracker = Tracker();
        _traffic.Enqueue(new ProcessBytes(Spotify, 0, 5000));
        tracker.Tick();

        _clock.Advance(TimeSpan.FromSeconds(5));
        tracker.Tick();

        var spotify = tracker.Snapshot().Apps.Single(a => a.Key == "spotify");
        Assert.AreEqual(0d, spotify.DownloadPerSecond);
        Assert.AreEqual(5000, spotify.TodayDownloaded);
    }

    [TestMethod]
    public void TwoProcessesOfOneApp_Ticked_AreGroupedTogether()
    {
        var tracker = Tracker();
        _traffic.Enqueue(
            new ProcessBytes(ChromeTab1, 100, 3000),
            new ProcessBytes(ChromeTab2, 50, 2000),
            new ProcessBytes(Spotify, 0, 500));

        tracker.Tick();

        var apps = tracker.Snapshot().Apps;
        Assert.HasCount(2, apps);
        var chrome = apps[0];
        Assert.AreEqual("Google Chrome", chrome.Name);
        Assert.AreEqual("/opt/chrome/chrome", chrome.Path);
        Assert.AreEqual(5000, chrome.TodayDownloaded);
        Assert.AreEqual(150, chrome.TodayUploaded);
        Assert.AreEqual(1000d, chrome.DownloadPerSecond);
    }

    [TestMethod]
    public void TrafficOverManyMinutes_Ticked_AccumulatesTodayTotals()
    {
        var tracker = Tracker();

        for (var i = 0; i < 30; i++)
        {
            _traffic.Enqueue(new ProcessBytes(ChromeTab1, 10, 1000));
            tracker.Tick();
            _clock.Advance(TimeSpan.FromSeconds(10));
        }

        var chrome = tracker.Snapshot().Apps.Single(a => a.Key == "chrome");
        Assert.AreEqual(30_000, chrome.TodayDownloaded);
        Assert.AreEqual(300, chrome.TodayUploaded);
    }

    [TestMethod]
    public void LocalMidnightPassed_Ticked_SavesYesterdayAndStartsTodayAtZero()
    {
        _clock.Now = At(23, 59, 58);
        var store = new JsonStore(_folder.Path);
        var tracker = Tracker(store);
        _traffic.Enqueue(new ProcessBytes(ChromeTab1, 10, 4096));
        tracker.Tick();

        _clock.Now = new DateTimeOffset(2026, 12, 15, 0, 0, 1, Eastern);
        tracker.Tick();

        var chrome = tracker.Snapshot().Apps.Single(a => a.Key == "chrome");
        Assert.AreEqual(0, chrome.TodayDownloaded);
        var yesterday = store.LoadUsage(new DateOnly(2026, 12, 14));
        Assert.IsNotNull(yesterday);
        Assert.AreEqual(4096, yesterday.Apps["chrome"].Received);
        Assert.AreEqual("Google Chrome", yesterday.Apps["chrome"].Name);
    }

    [TestMethod]
    public void UsageSavedEarlierToday_Constructed_ContinuesTodayTotals()
    {
        var store = new JsonStore(_folder.Path);
        store.SaveUsage(new DailyUsage
        {
            Day = new DateOnly(2026, 12, 14),
            Apps = { ["chrome"] = new AppDay { Name = "Google Chrome", Sent = 5, Received = 7000 } },
        });
        var tracker = Tracker(store);
        _traffic.Enqueue(new ProcessBytes(ChromeTab1, 5, 1000));

        tracker.Tick();

        Assert.AreEqual(8000, tracker.Snapshot().Apps.Single(a => a.Key == "chrome").TodayDownloaded);
    }

    [TestMethod]
    public void MinutePassedSinceLastSave_Ticked_SavesUsage()
    {
        var store = new JsonStore(_folder.Path);
        var tracker = Tracker(store);
        _traffic.Enqueue(new ProcessBytes(Spotify, 0, 123));
        tracker.Tick();
        Assert.IsNull(store.LoadUsage(new DateOnly(2026, 12, 14)));

        _clock.Advance(TimeSpan.FromMinutes(1));
        tracker.Tick();

        Assert.AreEqual(123, store.LoadUsage(new DateOnly(2026, 12, 14))!.Apps["spotify"].Received);
    }

    [TestMethod]
    public void TrackerDisposed_Disposed_SavesUsageAndStopsTrafficSource()
    {
        var store = new JsonStore(_folder.Path);
        var tracker = Tracker(store);
        _traffic.Enqueue(new ProcessBytes(Spotify, 0, 321));
        tracker.Tick();

        tracker.Dispose();

        Assert.IsTrue(_traffic.Disposed);
        Assert.AreEqual(321, store.LoadUsage(new DateOnly(2026, 12, 14))!.Apps["spotify"].Received);
    }

    [TestMethod]
    public void AdapterTotalsRising_Snapshot_GivesWholePcRate()
    {
        var tracker = Tracker();
        _adapters.Set(sent: 1000, received: 10_000);
        TickThenAdvance(tracker);
        _adapters.Set(sent: 2000, received: 20_000);
        tracker.Tick();

        var snapshot = tracker.Snapshot();

        Assert.AreEqual(2000d, snapshot.TotalDownloadPerSecond);
        Assert.AreEqual(200d, snapshot.TotalUploadPerSecond);
    }

    [TestMethod]
    public void AdapterCounterReset_Ticked_SmallerValueIsIgnored()
    {
        var tracker = Tracker();
        _adapters.Set(sent: 0, received: 1000);
        TickThenAdvance(tracker);
        _adapters.Set(sent: 0, received: 3000);
        TickThenAdvance(tracker);
        _adapters.Set(sent: 0, received: 500);
        TickThenAdvance(tracker);
        _adapters.Set(sent: 0, received: 1500);
        tracker.Tick();

        var snapshot = tracker.Snapshot();

        Assert.AreEqual((2000 + 1000) / 5d, snapshot.TotalDownloadPerSecond);
        Assert.AreEqual(3000, snapshot.LastHour[^1].Downloaded);
    }

    [TestMethod]
    public void TrafficAcrossMinutes_Snapshot_TimelineHasSixtyMinutePoints()
    {
        var tracker = Tracker();
        _adapters.Set(sent: 0, received: 0);
        tracker.Tick();
        _clock.Advance(TimeSpan.FromSeconds(30));
        _adapters.Set(sent: 100, received: 1000);
        tracker.Tick();
        _clock.Advance(TimeSpan.FromMinutes(2));
        _adapters.Set(sent: 300, received: 4000);
        tracker.Tick();

        var timeline = tracker.Snapshot().LastHour;

        Assert.HasCount(BandwidthTracker.TimelineMinutes, timeline);
        Assert.AreEqual(At(9, 2), timeline[^1].Minute);
        Assert.AreEqual(At(8, 3), timeline[0].Minute);
        Assert.AreEqual(Eastern, timeline[^1].Minute.Offset);
        Assert.AreEqual(new TimelinePoint(At(9, 0), 1000, 100), timeline[^3]);
        Assert.AreEqual(new TimelinePoint(At(9, 1), 0, 0), timeline[^2]);
        Assert.AreEqual(new TimelinePoint(At(9, 2), 3000, 200), timeline[^1]);
    }

    [TestMethod]
    public void AppsWithOnlyConnections_Snapshot_AreListedWithConnectionCount()
    {
        _connections.Setup(c => c.CountByProcess()).Returns(new Dictionary<int, int> { [SvcHost] = 4, [ChromeTab1] = 2, [ChromeTab2] = 3 });
        var tracker = Tracker();

        tracker.Tick();

        var apps = tracker.Snapshot().Apps;
        var svchost = apps.Single(a => a.Key == "svchost");
        Assert.AreEqual("Service Host", svchost.Name);
        Assert.AreEqual(4, svchost.Connections);
        Assert.AreEqual(0, svchost.TodayDownloaded);
        Assert.AreEqual(5, apps.Single(a => a.Key == "chrome").Connections);
    }

    [TestMethod]
    public void AppsWithDifferentRates_Snapshot_FastestFirst()
    {
        var tracker = Tracker();
        _traffic.Enqueue(new ProcessBytes(ChromeTab1, 0, 100), new ProcessBytes(Spotify, 0, 9000));

        tracker.Tick();

        CollectionAssert.AreEqual(new[] { "spotify", "chrome" }, tracker.Snapshot().Apps.Select(a => a.Key).ToList());
    }

    [TestMethod]
    public void TotalsOnlySource_Snapshot_PassesModeAndProblemThrough()
    {
        _traffic.Mode = TrafficMode.TotalsOnly;
        _traffic.Problem = "Per-app numbers need administrator rights.";

        var snapshot = Tracker().Snapshot();

        Assert.AreEqual(TrafficMode.TotalsOnly, snapshot.Mode);
        Assert.AreEqual("Per-app numbers need administrator rights.", snapshot.Problem);
    }

    private BandwidthTracker Tracker(JsonStore? store = null) =>
        new(_traffic, _adapters, _connections.Object, _namer.Object, _clock, store);

    private void TickThenAdvance(BandwidthTracker tracker)
    {
        tracker.Tick();
        _clock.Advance(TimeSpan.FromSeconds(1));
    }

    private sealed class FakeTrafficSource : ITrafficSource
    {
        private readonly Queue<IReadOnlyList<ProcessBytes>> _drains = new();

        public TrafficMode Mode { get; set; } = TrafficMode.PerApp;
        public string? Problem { get; set; }
        public bool Disposed { get; private set; }

        public void Enqueue(params ProcessBytes[] bytes) => _drains.Enqueue(bytes);

        public void Start()
        {
        }

        public IReadOnlyList<ProcessBytes> Drain() => _drains.TryDequeue(out var next) ? next : [];

        public void Dispose() => Disposed = true;
    }

    private sealed class FakeAdapterCounters : IAdapterCounters
    {
        private (long Sent, long Received) _totals;

        public void Set(long sent, long received) => _totals = (sent, received);

        public (long Sent, long Received) ReadTotals() => _totals;
    }
}
