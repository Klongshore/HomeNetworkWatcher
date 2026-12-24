using System.Net;
using HomeNetworkWatcher.Core.Discovery;
using HomeNetworkWatcher.Core.Inventory;
using HomeNetworkWatcher.Core.Model;
using HomeNetworkWatcher.Core.Storage;
using HomeNetworkWatcher.Core.Vendors;
using Moq;
using static HomeNetworkWatcher.Core.Tests.TestData;

namespace HomeNetworkWatcher.Core.Tests.Inventory;

[TestClass]
public sealed class NetworkWatcherTests : IDisposable
{
    private readonly TempFolder _folder = new();
    private readonly Mock<INetworkInfoProvider> _networkInfo = new();
    private readonly Mock<IPinger> _pinger = new();
    private readonly Mock<INeighborTable> _neighbors = new();
    private readonly Mock<IVendorLookup> _vendors = new();
    private readonly FakeClock _clock = new(At(9));
    private readonly DeviceScanner _scanner;

    public NetworkWatcherTests()
    {
        _networkInfo.Setup(n => n.GetCurrent()).Returns(HomeNetwork());
        _pinger.Setup(p => p.PingAsync(It.IsAny<IPAddress>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);
        _neighbors.Setup(n => n.Read(It.IsAny<int>())).Returns(
        [
            new NeighborEntry(IPAddress.Parse("192.168.1.1"), GatewayMac, NeighborState.Reachable),
            new NeighborEntry(IPAddress.Parse("192.168.1.30"), TvMac, NeighborState.Reachable),
        ]);
        _scanner = new DeviceScanner(_networkInfo.Object, _pinger.Object, _neighbors.Object, [], _clock, new ScanOptions { MaxPerSecond = 0 });
    }

    public void Dispose() => _folder.Dispose();

    [TestMethod]
    public async Task NetworkWithDevices_Scanned_SavesInventoryAndReportsFirstScan()
    {
        var watcher = Watcher();

        var report = await watcher.ScanAsync(null, CancellationToken.None);

        Assert.IsNotNull(report?.Outcome);
        Assert.IsTrue(report.Outcome.WasFirstScan);
        Assert.AreEqual("Network watcher is ready", report.Alerts.Single().Title);
        Assert.AreEqual($"gw:{GatewayMac}", watcher.CurrentNetworkId);
        Assert.AreSame(report.Outcome.Network, watcher.CurrentNetwork);
        var saved = new JsonStore(_folder.Path).LoadInventory();
        CollectionAssert.AreEquivalent(new[] { GatewayMac, PcMac, TvMac }, saved.Networks.Single().Devices.Select(d => d.Mac).ToList());
    }

    [TestMethod]
    public async Task NoNetwork_Scanned_ReportsScanWithoutSaving()
    {
        _networkInfo.Setup(n => n.GetCurrent()).Returns((NetworkInfo?)null);
        var watcher = Watcher();

        var report = await watcher.ScanAsync(null, CancellationToken.None);

        Assert.IsNotNull(report);
        Assert.IsNull(report.Outcome);
        Assert.IsEmpty(report.Alerts);
        Assert.IsFalse(File.Exists(Path.Combine(_folder.Path, "inventory.json")));
    }

    [TestMethod]
    public async Task ScanAlreadyRunning_ScannedAgain_ReturnsNullWithoutScanning()
    {
        var pingStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _pinger.Setup(p => p.PingAsync(It.IsAny<IPAddress>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
            .Returns(async () =>
            {
                pingStarted.TrySetResult();
                await release.Task;
                return false;
            });
        var watcher = Watcher();

        var first = watcher.ScanAsync(null, CancellationToken.None);
        await pingStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var second = await watcher.ScanAsync(null, CancellationToken.None);
        var wasScanning = watcher.IsScanning;
        release.SetResult();
        var firstReport = await first.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.IsNull(second);
        Assert.IsTrue(wasScanning);
        Assert.IsNotNull(firstReport);
        Assert.IsFalse(watcher.IsScanning);
        _networkInfo.Verify(n => n.GetCurrent(), Times.Once);
    }

    [TestMethod]
    public async Task ScannedDevice_Edited_IsRenamedReclassifiedAndSaved()
    {
        var watcher = Watcher();
        await watcher.ScanAsync(null, CancellationToken.None);
        var networkId = watcher.CurrentNetworkId!;

        watcher.Edit(networkId, TvMac.ToUpperInvariant(), d =>
        {
            d.CustomName = "Living Room Roku";
            d.IsKnown = true;
        });

        var tv = new JsonStore(_folder.Path).LoadInventory().Find(networkId)!.Find(TvMac)!;
        Assert.AreEqual("Living Room Roku", tv.CustomName);
        Assert.IsTrue(tv.IsKnown);
        Assert.AreEqual(DeviceKind.TvOrStreamer, tv.Kind);
    }

    [TestMethod]
    public async Task UnknownDevice_Edited_ChangesNothing()
    {
        var watcher = Watcher();
        await watcher.ScanAsync(null, CancellationToken.None);
        var called = false;

        watcher.Edit(watcher.CurrentNetworkId!, "00:00:00:00:00:99", _ => called = true);
        watcher.Edit("gw:nowhere", TvMac, _ => called = true);

        Assert.IsFalse(called);
    }

    [TestMethod]
    public async Task ScannedDevice_Forgotten_IsRemovedAndSaved()
    {
        var watcher = Watcher();
        await watcher.ScanAsync(null, CancellationToken.None);
        var networkId = watcher.CurrentNetworkId!;

        watcher.Forget(networkId, TvMac);

        Assert.IsNull(watcher.Read(i => i.Find(networkId)!.Find(TvMac)));
        Assert.IsNull(new JsonStore(_folder.Path).LoadInventory().Find(networkId)!.Find(TvMac));
    }

    [TestMethod]
    public void NewSettings_Updated_AreNormalizedSavedAndPassedToScanner()
    {
        var watcher = Watcher();

        watcher.UpdateSettings(new WatcherSettings { ScanIntervalMinutes = 1, LookUpNames = false });

        Assert.AreEqual(WatcherSettings.MinScanIntervalMinutes, watcher.Settings.ScanIntervalMinutes);
        Assert.IsFalse(_scanner.Options.LookUpNames);
        var saved = new JsonStore(_folder.Path).LoadSettings();
        Assert.AreEqual(WatcherSettings.MinScanIntervalMinutes, saved.ScanIntervalMinutes);
        Assert.IsFalse(saved.LookUpNames);
    }

    [TestMethod]
    public void SavedSettingsWithoutNameLookup_Constructed_TurnsScannerLookupOff()
    {
        new JsonStore(_folder.Path).SaveSettings(new WatcherSettings { LookUpNames = false });

        Watcher();

        Assert.IsFalse(_scanner.Options.LookUpNames);
    }

    private NetworkWatcher Watcher() =>
        new(_scanner, new InventoryUpdater(_vendors.Object), new JsonStore(_folder.Path), _clock);
}
