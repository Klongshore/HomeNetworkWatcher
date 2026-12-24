using HomeNetworkWatcher.Core.Discovery;
using HomeNetworkWatcher.Core.Inventory;
using HomeNetworkWatcher.Core.Model;
using HomeNetworkWatcher.Core.Vendors;
using Moq;
using static HomeNetworkWatcher.Core.Tests.TestData;

namespace HomeNetworkWatcher.Core.Tests.Inventory;

[TestClass]
public sealed class InventoryUpdaterTests
{
    private readonly Mock<IVendorLookup> _vendors = new();
    private readonly Model.Inventory _inventory = new();
    private readonly WatcherSettings _settings = new() { OfflineAfterMissedScans = 2 };
    private readonly NetworkInfo _network = HomeNetwork();

    public InventoryUpdaterTests()
    {
        _vendors.Setup(v => v.Lookup(It.IsAny<string>())).Returns("Apple");
    }

    [TestMethod]
    public void FirstScan_Applied_IsBaselineWithoutNewDevices()
    {
        var outcome = Apply(At(9), UsualDevices());

        Assert.IsTrue(outcome.WasFirstScan);
        Assert.IsEmpty(outcome.NewDevices);
        Assert.AreEqual(DeviceEventKind.FirstScan, outcome.Events[0].Kind);
        Assert.AreEqual("First scan of this network found 3 devices", outcome.Events[0].Text);
        Assert.IsFalse(outcome.Events.Any(e => e.Kind == DeviceEventKind.NewDevice));
        Assert.IsTrue(outcome.Network.BaselineDone);
        Assert.HasCount(3, outcome.Network.Devices);
    }

    [TestMethod]
    public void FirstScan_Applied_MarksGatewayAndThisPcKnownOnly()
    {
        var outcome = Apply(At(9), UsualDevices());

        var gateway = outcome.Network.Find(GatewayMac)!;
        var pc = outcome.Network.Find(PcMac)!;
        var phone = outcome.Network.Find(PhoneMac)!;
        Assert.IsTrue(gateway.IsKnown && gateway.IsGateway);
        Assert.AreEqual(DeviceKind.Router, gateway.Kind);
        Assert.IsTrue(pc.IsKnown && pc.IsThisPc);
        Assert.AreEqual(DeviceKind.ThisPc, pc.Kind);
        Assert.IsFalse(phone.IsKnown);
        Assert.AreEqual(DeviceKind.Phone, phone.Kind);
    }

    [TestMethod]
    public void FirstScanThatFoundNothing_Applied_LeavesBaselineForNextScan()
    {
        Apply(At(9));

        var outcome = Apply(At(9, 5), UsualDevices());

        Assert.IsTrue(outcome.WasFirstScan);
        Assert.IsEmpty(outcome.NewDevices);
    }

    [TestMethod]
    public void NewDeviceAfterBaseline_Applied_ReportsNewDeviceAndEvent()
    {
        Apply(At(9), UsualDevices());

        var outcome = Apply(At(9, 5), [.. UsualDevices(), Seen(TvMac, "192.168.1.30", (NameSource.Upnp, "Living Room TV"))]);

        Assert.IsFalse(outcome.WasFirstScan);
        Assert.AreEqual(TvMac, outcome.NewDevices.Single().Mac);
        var added = outcome.Events.Single(e => e.Kind == DeviceEventKind.NewDevice);
        Assert.AreEqual(TvMac, added.Mac);
        Assert.AreEqual("New device: Living Room TV (192.168.1.30)", added.Text);
        Assert.AreEqual(At(9, 5), added.Time);
    }

    [TestMethod]
    public void DeviceMissedOnce_Applied_StaysOnline()
    {
        Apply(At(9), UsualDevices());

        var outcome = Apply(At(9, 5), UsualDevices()[..2]);

        var phone = outcome.Network.Find(PhoneMac)!;
        Assert.IsTrue(phone.IsOnline);
        Assert.AreEqual(1, phone.MissedScans);
        Assert.IsFalse(outcome.Events.Any(e => e.Kind == DeviceEventKind.WentOffline));
    }

    [TestMethod]
    public void DeviceMissingForOfflineAfterMissedScans_Applied_GoesOfflineWithEvent()
    {
        Apply(At(9), UsualDevices());
        Apply(At(9, 5), UsualDevices()[..2]);

        var outcome = Apply(At(9, 10), UsualDevices()[..2]);

        var phone = outcome.Network.Find(PhoneMac)!;
        Assert.IsFalse(phone.IsOnline);
        Assert.AreEqual(At(9), phone.LastSeen);
        var offline = outcome.Events.Single(e => e.Kind == DeviceEventKind.WentOffline);
        Assert.AreEqual("Sams-iPhone (192.168.1.20) went offline", offline.Text);
    }

    [TestMethod]
    public void OfflineDeviceSeenAgain_Applied_IsReturnedWithCameOnlineEvent()
    {
        Apply(At(9), UsualDevices());
        Apply(At(9, 5), UsualDevices()[..2]);
        Apply(At(9, 10), UsualDevices()[..2]);

        var outcome = Apply(At(9, 15), UsualDevices());

        Assert.AreEqual(PhoneMac, outcome.ReturnedDevices.Single().Mac);
        Assert.IsEmpty(outcome.NewDevices);
        Assert.IsTrue(outcome.Events.Any(e => e.Kind == DeviceEventKind.CameOnline && e.Mac == PhoneMac));
        var phone = outcome.Network.Find(PhoneMac)!;
        Assert.IsTrue(phone.IsOnline);
        Assert.AreEqual(0, phone.MissedScans);
    }

    [TestMethod]
    public void DeviceAtNewAddress_Applied_RaisesAddressChangedEvent()
    {
        Apply(At(9), UsualDevices());

        var outcome = Apply(At(9, 5), [.. UsualDevices()[..2], Seen(PhoneMac, "192.168.1.21")]);

        var moved = outcome.Events.Single(e => e.Kind == DeviceEventKind.AddressChanged);
        Assert.AreEqual("Sams-iPhone moved from 192.168.1.20 to 192.168.1.21", moved.Text);
        Assert.AreEqual("192.168.1.21", outcome.Network.Find(PhoneMac)!.IpAddress);
    }

    [TestMethod]
    public void RandomizedMac_Applied_HasNoVendorAndIsNotLookedUp()
    {
        var outcome = Apply(At(9), [.. UsualDevices(), Seen(RandomizedMac, "192.168.1.40")]);

        var device = outcome.Network.Find(RandomizedMac)!;
        Assert.IsTrue(device.IsRandomizedMac);
        Assert.IsNull(device.Vendor);
        _vendors.Verify(v => v.Lookup(RandomizedMac), Times.Never);
    }

    [TestMethod]
    public void ManufacturerFromUpnp_Applied_FillsMissingVendorAndModel()
    {
        var observation = new ScanObservation(RandomizedMac, "192.168.1.40", true, new Dictionary<NameSource, string>(), "Roku Ultra", "Roku");

        var outcome = Apply(At(9), [.. UsualDevices(), observation]);

        var device = outcome.Network.Find(RandomizedMac)!;
        Assert.AreEqual("Roku", device.Vendor);
        Assert.AreEqual("Roku Ultra", device.Model);
        Assert.AreEqual(DeviceKind.TvOrStreamer, device.Kind);
    }

    [TestMethod]
    public void ScanThatFoundGateway_NetworkIdTaken_UsesGatewayMac()
    {
        Assert.AreEqual($"gw:{GatewayMac}", InventoryUpdater.NetworkId(Scan(_network, At(9), UsualDevices())));
    }

    [TestMethod]
    public void ScanWithoutGatewayDevice_NetworkIdTaken_UsesSubnetAndGatewayIp()
    {
        Assert.AreEqual("net:192.168.1.0/24|192.168.1.1", InventoryUpdater.NetworkId(Scan(_network, At(9), UsualDevices()[1..])));
        Assert.AreEqual("net:192.168.1.0/24|none", InventoryUpdater.NetworkId(Scan(HomeNetwork(gatewayIp: null), At(9))));
    }

    [TestMethod]
    public void ScansBehindTwoRouters_Applied_KeepSeparateNetworks()
    {
        Apply(At(9), UsualDevices());

        var otherRouter = "a0:b5:3c:00:00:99";
        var outcome = Apply(At(9, 5), Seen(otherRouter, "192.168.1.1"), Seen(PcMac, "192.168.1.10"));

        Assert.HasCount(2, _inventory.Networks);
        Assert.IsTrue(outcome.WasFirstScan);
        Assert.AreEqual($"gw:{otherRouter}", outcome.Network.Id);
        Assert.AreEqual("Network 192.168.1.0/24", outcome.Network.Name);
    }

    [TestMethod]
    public void EventListAtLimit_Applied_DropsOldestEvents()
    {
        Apply(At(9), UsualDevices());
        var profile = _inventory.Networks.Single();
        for (var i = profile.Events.Count; i < InventoryUpdater.MaxEvents; i++)
        {
            profile.Events.Add(new DeviceEvent(At(8), DeviceEventKind.CameOnline, PhoneMac, $"old {i}"));
        }

        var outcome = Apply(At(9, 5), [.. UsualDevices(), Seen(TvMac, "192.168.1.30")]);

        Assert.HasCount(InventoryUpdater.MaxEvents, outcome.Network.Events);
        Assert.AreEqual(DeviceEventKind.NewDevice, outcome.Network.Events[^1].Kind);
        Assert.IsFalse(outcome.Network.Events.Any(e => e.Kind == DeviceEventKind.FirstScan), "the oldest event is dropped");
    }

    [TestMethod]
    public void HistoryOlderThanFourteenDays_Applied_IsPruned()
    {
        Apply(At(9), UsualDevices());
        var history = _inventory.Networks.Single().History;
        history.Insert(0, new PresencePoint(At(9).AddDays(-15), 2, 0));
        history.Insert(1, new PresencePoint(At(9).AddDays(-13), 2, 0));

        var outcome = Apply(At(9, 5), UsualDevices());

        CollectionAssert.AreEqual(
            new[] { At(9).AddDays(-13), At(9), At(9, 5) },
            outcome.Network.History.Select(p => p.Time).ToList());
    }

    [TestMethod]
    public void Scan_Applied_RecordsOnlineAndUnknownCounts()
    {
        var outcome = Apply(At(9), UsualDevices());

        Assert.AreEqual(new PresencePoint(At(9), 3, 1), outcome.Network.History.Single());
        Assert.AreEqual(At(9), outcome.Network.LastScan);
    }

    [TestMethod]
    public void ScanWithoutNetwork_Applied_Throws()
    {
        var scan = new ScanResult(null, At(9), At(9), [], 0, null);

        Assert.ThrowsExactly<ArgumentException>(() => Updater().Apply(_inventory, scan, _settings));
    }

    private InventoryUpdater Updater() => new(_vendors.Object);

    private UpdateOutcome Apply(DateTimeOffset at, params ScanObservation[] devices) =>
        Updater().Apply(_inventory, Scan(_network, at, devices), _settings);
}
