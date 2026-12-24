using System.Net;
using HomeNetworkWatcher.Core.Discovery;
using HomeNetworkWatcher.Core.Model;
using Moq;

namespace HomeNetworkWatcher.Core.Tests.Discovery;

[TestClass]
public sealed class DeviceScannerTests
{
    private readonly Mock<INetworkInfoProvider> _networkInfo = new();
    private readonly Mock<IPinger> _pinger = new();
    private readonly Mock<INeighborTable> _neighbors = new();
    private readonly FakeClock _clock = new(TestData.At(9));
    private readonly List<NeighborEntry> _table = [];

    public DeviceScannerTests()
    {
        _networkInfo.Setup(n => n.GetCurrent()).Returns(TestData.HomeNetwork());
        _pinger.Setup(p => p.PingAsync(It.IsAny<IPAddress>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);
        _neighbors.Setup(n => n.Read(7)).Returns(() => _table.ToList());
    }

    [TestMethod]
    public async Task NoNetwork_Scanned_ReturnsNoteAndNoDevices()
    {
        _networkInfo.Setup(n => n.GetCurrent()).Returns((NetworkInfo?)null);

        var result = await Scanner().ScanAsync(null, CancellationToken.None);

        Assert.IsNull(result.Network);
        Assert.IsEmpty(result.Devices);
        Assert.AreEqual("Your PC isn't connected to a network.", result.Note);
        _neighbors.Verify(n => n.Read(It.IsAny<int>()), Times.Never);
    }

    [TestMethod]
    public async Task StaleEntryWithoutPingAnswer_Scanned_IsNotListed()
    {
        Neighbor("192.168.1.20", TestData.PhoneMac, NeighborState.Stale);

        var result = await Scanner().ScanAsync(null, CancellationToken.None);

        Assert.IsNull(result.Devices.FirstOrDefault(d => d.Mac == TestData.PhoneMac));
    }

    [TestMethod]
    public async Task StaleEntryThatAnsweredPing_Scanned_IsListedAsPinged()
    {
        Neighbor("192.168.1.20", TestData.PhoneMac, NeighborState.Stale);
        AnswersPing("192.168.1.20");

        var result = await Scanner().ScanAsync(null, CancellationToken.None);

        var phone = result.Devices.Single(d => d.Mac == TestData.PhoneMac);
        Assert.AreEqual("192.168.1.20", phone.Ip);
        Assert.IsTrue(phone.AnsweredPing);
    }

    [TestMethod]
    [DataRow(NeighborState.Reachable)]
    [DataRow(NeighborState.Unknown)]
    public async Task FreshEntryWithoutPingAnswer_Scanned_IsListedAsOnline(NeighborState state)
    {
        Neighbor("192.168.1.20", TestData.PhoneMac, state);

        var result = await Scanner().ScanAsync(null, CancellationToken.None);

        var phone = result.Devices.Single(d => d.Mac == TestData.PhoneMac);
        Assert.IsFalse(phone.AnsweredPing);
    }

    [TestMethod]
    public async Task UnusableEntry_Scanned_IsNotListed()
    {
        Neighbor("192.168.1.20", TestData.PhoneMac, NeighborState.Unusable);

        var result = await Scanner().ScanAsync(null, CancellationToken.None);

        Assert.IsNull(result.Devices.FirstOrDefault(d => d.Mac == TestData.PhoneMac));
    }

    [TestMethod]
    public async Task OwnPc_Scanned_IsAddedFromLocalMacNotFromTable()
    {
        Neighbor("192.168.1.10", "aa:aa:aa:00:00:01", NeighborState.Reachable);

        var result = await Scanner().ScanAsync(null, CancellationToken.None);

        var pc = result.Devices.Single(d => d.Ip == "192.168.1.10");
        Assert.AreEqual(TestData.PcMac, pc.Mac);
        Assert.IsTrue(pc.AnsweredPing);
    }

    [TestMethod]
    public async Task NeighborsOutsideSubnetOrNotUnicast_Scanned_AreIgnored()
    {
        Neighbor("10.0.0.5", "00:11:22:33:44:55", NeighborState.Reachable);
        Neighbor("192.168.1.255", "ff:ff:ff:ff:ff:ff", NeighborState.Reachable);
        Neighbor("224.0.0.251", "01:00:5e:00:00:fb", NeighborState.Reachable);
        Neighbor("192.168.1.40", "00:00:00:00:00:00", NeighborState.Reachable);
        Neighbor("192.168.1.20", TestData.PhoneMac, NeighborState.Reachable);

        var result = await Scanner().ScanAsync(null, CancellationToken.None);

        CollectionAssert.AreEquivalent(new[] { TestData.PcMac, TestData.PhoneMac }, result.Devices.Select(d => d.Mac).ToList());
    }

    [TestMethod]
    public async Task DevicesAtSeveralAddresses_Scanned_AreOrderedByAddressNumber()
    {
        Neighbor("192.168.1.100", TestData.TvMac, NeighborState.Reachable);
        Neighbor("192.168.1.2", TestData.GatewayMac, NeighborState.Reachable);
        Neighbor("192.168.1.20", TestData.PhoneMac, NeighborState.Reachable);

        var result = await Scanner().ScanAsync(null, CancellationToken.None);

        CollectionAssert.AreEqual(
            new[] { "192.168.1.2", "192.168.1.10", "192.168.1.20", "192.168.1.100" },
            result.Devices.Select(d => d.Ip).ToList());
    }

    [TestMethod]
    public async Task SameMacAtTwoAddresses_Scanned_KeepsTheOneThatAnsweredPing()
    {
        Neighbor("192.168.1.20", TestData.PhoneMac, NeighborState.Reachable);
        Neighbor("192.168.1.21", TestData.PhoneMac, NeighborState.Stale);
        AnswersPing("192.168.1.21");

        var result = await Scanner().ScanAsync(null, CancellationToken.None);

        Assert.AreEqual("192.168.1.21", result.Devices.Single(d => d.Mac == TestData.PhoneMac).Ip);
    }

    [TestMethod]
    public async Task PrivateSlash24_Scanned_PingsEveryOtherAddressAndReportsProgress()
    {
        var progress = new RecordingProgress<ScanProgress>();

        var result = await Scanner().ScanAsync(progress, CancellationToken.None);

        Assert.AreEqual(253, result.AddressesChecked);
        _pinger.Verify(p => p.PingAsync(It.IsAny<IPAddress>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()), Times.Exactly(253));
        Assert.HasCount(253, progress.Reports);
        Assert.IsTrue(progress.Reports.All(r => r.Total == 253));
        Assert.AreEqual(253, progress.Reports.Max(r => r.Done));
    }

    [TestMethod]
    public async Task PublicAddressNetwork_Scanned_PingsNothingButListsKnownNeighbors()
    {
        _networkInfo.Setup(n => n.GetCurrent()).Returns(TestData.HomeNetwork("203.0.113.5", gatewayIp: "203.0.113.1"));
        Neighbor("203.0.113.1", TestData.GatewayMac, NeighborState.Reachable);

        var result = await Scanner().ScanAsync(null, CancellationToken.None);

        _pinger.Verify(p => p.PingAsync(It.IsAny<IPAddress>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()), Times.Never);
        Assert.AreEqual(0, result.AddressesChecked);
        Assert.IsNotNull(result.Note);
        Assert.IsTrue(result.Devices.Any(d => d.Mac == TestData.GatewayMac));
    }

    [TestMethod]
    public async Task NamesFromSeveralSources_Scanned_AreCleanedAndMerged()
    {
        Neighbor("192.168.1.30", TestData.TvMac, NeighborState.Reachable);
        var mdns = TestData.NameSourceReturning(NameSource.Mdns, ("192.168.1.30", new NameHint("Living-Room-TV.local.")));
        var dns = TestData.NameSourceReturning(NameSource.Dns, ("192.168.1.30", new NameHint("living-room-tv.myrouter.net")));
        var upnp = TestData.NameSourceReturning(NameSource.Upnp, ("192.168.1.30", new NameHint("[TV] Living Room", "Samsung UN55TU7000", "Samsung Electronics")));

        var result = await Scanner(mdns.Object, dns.Object, upnp.Object).ScanAsync(null, CancellationToken.None);

        var tv = result.Devices.Single(d => d.Mac == TestData.TvMac);
        Assert.AreEqual("Living-Room-TV", tv.Names[NameSource.Mdns]);
        Assert.AreEqual("living-room-tv", tv.Names[NameSource.Dns]);
        Assert.AreEqual("[TV] Living Room", tv.Names[NameSource.Upnp]);
        Assert.AreEqual("Samsung UN55TU7000", tv.Model);
        Assert.AreEqual("Samsung Electronics", tv.Manufacturer);
    }

    [TestMethod]
    public async Task SecondScanWithinNameRefresh_Scanned_ReusesNamesWithoutAsking()
    {
        Neighbor("192.168.1.20", TestData.PhoneMac, NeighborState.Reachable);
        var mdns = TestData.NameSourceReturning(NameSource.Mdns, ("192.168.1.20", new NameHint("Sams-iPhone.local")));
        var scanner = Scanner(mdns.Object);

        await scanner.ScanAsync(null, CancellationToken.None);
        _clock.Advance(TimeSpan.FromMinutes(30));
        var second = await scanner.ScanAsync(null, CancellationToken.None);

        mdns.Verify(s => s.ResolveAsync(It.IsAny<IReadOnlyList<IPAddress>>(), It.IsAny<NetworkInfo>(), It.IsAny<CancellationToken>()), Times.Once);
        Assert.AreEqual("Sams-iPhone", second.Devices.Single(d => d.Mac == TestData.PhoneMac).Names[NameSource.Mdns]);
    }

    [TestMethod]
    public async Task ScanAfterNameRefresh_Scanned_AsksSourcesAgain()
    {
        Neighbor("192.168.1.20", TestData.PhoneMac, NeighborState.Reachable);
        var mdns = TestData.NameSourceReturning(NameSource.Mdns, ("192.168.1.20", new NameHint("Sams-iPhone.local")));
        var scanner = Scanner(mdns.Object);

        await scanner.ScanAsync(null, CancellationToken.None);
        _clock.Advance(TimeSpan.FromMinutes(61));
        await scanner.ScanAsync(null, CancellationToken.None);

        mdns.Verify(s => s.ResolveAsync(It.IsAny<IReadOnlyList<IPAddress>>(), It.IsAny<NetworkInfo>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [TestMethod]
    public async Task ThrowingNameSource_Scanned_StillReturnsDevicesAndOtherNames()
    {
        Neighbor("192.168.1.20", TestData.PhoneMac, NeighborState.Reachable);
        var broken = new Mock<INameSource>();
        broken.SetupGet(s => s.Source).Returns(NameSource.NetBios);
        broken.Setup(s => s.ResolveAsync(It.IsAny<IReadOnlyList<IPAddress>>(), It.IsAny<NetworkInfo>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("socket gone"));
        var mdns = TestData.NameSourceReturning(NameSource.Mdns, ("192.168.1.20", new NameHint("Sams-iPhone.local")));

        var result = await Scanner(broken.Object, mdns.Object).ScanAsync(null, CancellationToken.None);

        var phone = result.Devices.Single(d => d.Mac == TestData.PhoneMac);
        Assert.AreEqual("Sams-iPhone", phone.Names[NameSource.Mdns]);
        Assert.IsFalse(phone.Names.ContainsKey(NameSource.NetBios));
    }

    [TestMethod]
    public async Task NameLookupTurnedOff_Scanned_AsksNoSource()
    {
        Neighbor("192.168.1.20", TestData.PhoneMac, NeighborState.Reachable);
        var mdns = TestData.NameSourceReturning(NameSource.Mdns, ("192.168.1.20", new NameHint("Sams-iPhone.local")));
        var scanner = Scanner(mdns.Object);
        scanner.Options.LookUpNames = false;

        var result = await scanner.ScanAsync(null, CancellationToken.None);

        mdns.Verify(s => s.ResolveAsync(It.IsAny<IReadOnlyList<IPAddress>>(), It.IsAny<NetworkInfo>(), It.IsAny<CancellationToken>()), Times.Never);
        Assert.IsEmpty(result.Devices.Single(d => d.Mac == TestData.PhoneMac).Names);
    }

    [TestMethod]
    public async Task EntryReachableOnlyDuringSweep_Scanned_IsStillListed()
    {
        // The table says "reachable" while the sweep runs, and "stale" by the time the sweep ends.
        var reads = 0;
        _neighbors.Setup(n => n.Read(7)).Returns(() =>
        {
            var state = Interlocked.Increment(ref reads) == 1 ? NeighborState.Reachable : NeighborState.Stale;
            return [new NeighborEntry(IPAddress.Parse("192.168.1.20"), TestData.PhoneMac, state)];
        });
        _pinger.Setup(p => p.PingAsync(It.IsAny<IPAddress>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
            .Returns(async () =>
            {
                await Task.Delay(30);
                return false;
            });
        var scanner = new DeviceScanner(_networkInfo.Object, _pinger.Object, _neighbors.Object, [], _clock,
            new ScanOptions { MaxPerSecond = 0, MaxConcurrent = 64, NeighborReadInterval = TimeSpan.FromMilliseconds(20) });

        var result = await scanner.ScanAsync(null, CancellationToken.None);

        Assert.IsTrue(reads >= 2);
        var phone = result.Devices.Single(d => d.Mac == TestData.PhoneMac);
        Assert.AreEqual("192.168.1.20", phone.Ip);
        Assert.IsFalse(phone.AnsweredPing);
    }

    private DeviceScanner Scanner(params INameSource[] sources) =>
        new(_networkInfo.Object, _pinger.Object, _neighbors.Object, sources, _clock, new ScanOptions { MaxPerSecond = 0 });

    private void Neighbor(string ip, string mac, NeighborState state) => _table.Add(new NeighborEntry(IPAddress.Parse(ip), mac, state));

    private void AnswersPing(string ip)
    {
        var address = IPAddress.Parse(ip);
        _pinger.Setup(p => p.PingAsync(It.Is<IPAddress>(a => a.Equals(address)), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
    }
}
