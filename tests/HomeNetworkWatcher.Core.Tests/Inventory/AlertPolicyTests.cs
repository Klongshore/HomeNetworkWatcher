using HomeNetworkWatcher.Core.Inventory;
using HomeNetworkWatcher.Core.Model;
using static HomeNetworkWatcher.Core.Tests.TestData;

namespace HomeNetworkWatcher.Core.Tests.Inventory;

[TestClass]
public sealed class AlertPolicyTests
{
    private readonly WatcherSettings _settings = new();

    [TestMethod]
    public void FirstScanWithDevices_Decided_GivesOneReadyAlert()
    {
        var outcome = Outcome(firstScan: true, devices: [Phone(), Tv(), Device(GatewayMac, "192.168.1.1")]);

        var alert = AlertPolicy.Decide(outcome, _settings, At(9)).Single();

        Assert.AreEqual("Network watcher is ready", alert.Title);
        Assert.Contains("I found 3 devices on Home", alert.Text);
        Assert.IsNull(alert.Mac);
    }

    [TestMethod]
    public void FirstScanWithNewDeviceAlertsOff_Decided_GivesNoAlert()
    {
        _settings.AlertOnNewDevice = false;

        Assert.IsEmpty(AlertPolicy.Decide(Outcome(firstScan: true, devices: [Phone()]), _settings, At(9)));
    }

    [TestMethod]
    public void FirstScanThatFoundNothing_Decided_GivesNoAlert()
    {
        Assert.IsEmpty(AlertPolicy.Decide(Outcome(firstScan: true), _settings, At(9)));
    }

    [TestMethod]
    public void SingleNewDevice_Decided_AlertNamesDeviceMakerAndAddress()
    {
        var phone = Phone();

        var alert = AlertPolicy.Decide(Outcome(newDevices: [phone]), _settings, At(9)).Single();

        Assert.AreEqual("New device on your network", alert.Title);
        Assert.AreEqual("Sams-iPhone · Apple · 192.168.1.20", alert.Text);
        Assert.AreEqual(PhoneMac, alert.Mac);
    }

    [TestMethod]
    public void NewDeviceNamedAfterItsMaker_Decided_DoesNotRepeatMaker()
    {
        var device = Device(TvMac, "192.168.1.30");
        device.Vendor = "Roku";

        var alert = AlertPolicy.Decide(Outcome(newDevices: [device]), _settings, At(9)).Single();

        Assert.AreEqual("Roku device · 192.168.1.30", alert.Text);
    }

    [TestMethod]
    public void UnnamedNewDeviceWithPrivateAddress_Decided_DoesNotRepeatPrivateAddress()
    {
        var device = Device(RandomizedMac, "192.168.1.40");
        device.IsRandomizedMac = true;

        var alert = AlertPolicy.Decide(Outcome(newDevices: [device]), _settings, At(9)).Single();

        Assert.AreEqual("Device with a private address · 192.168.1.40", alert.Text);
    }

    [TestMethod]
    public void NamedNewDeviceWithPrivateAddress_Decided_MentionsPrivateAddress()
    {
        var phone = Phone();
        phone.Vendor = null;
        phone.IsRandomizedMac = true;

        var alert = AlertPolicy.Decide(Outcome(newDevices: [phone]), _settings, At(9)).Single();

        Assert.AreEqual("Sams-iPhone · private address · 192.168.1.20", alert.Text);
    }

    [TestMethod]
    public void ThreeNewDevices_Decided_GivesSeparateAlerts()
    {
        var alerts = AlertPolicy.Decide(Outcome(newDevices: Many(3)), _settings, At(9));

        Assert.HasCount(3, alerts);
        Assert.IsTrue(alerts.All(a => a.Title == "New device on your network" && a.Mac is not null));
    }

    [TestMethod]
    public void FourNewDevices_Decided_SumsThemInOneAlert()
    {
        var alert = AlertPolicy.Decide(Outcome(newDevices: Many(4)), _settings, At(9)).Single();

        Assert.AreEqual("4 new devices joined your network", alert.Title);
        Assert.AreEqual("Gadget 1, Gadget 2, Gadget 3, Gadget 4", alert.Text);
        Assert.IsNull(alert.Mac);
    }

    [TestMethod]
    public void SevenNewDevices_Decided_ListsFiveAndMore()
    {
        var alert = AlertPolicy.Decide(Outcome(newDevices: Many(7)), _settings, At(9)).Single();

        Assert.AreEqual("7 new devices joined your network", alert.Title);
        Assert.AreEqual("Gadget 1, Gadget 2, Gadget 3, Gadget 4, Gadget 5 and more", alert.Text);
    }

    [TestMethod]
    public void AlertsPausedUntilLater_Decided_GivesNoAlert()
    {
        _settings.AlertsPausedUntil = At(10);
        _settings.AlertWhenUnknownReturns = true;

        Assert.IsEmpty(AlertPolicy.Decide(Outcome(newDevices: [Phone()], returned: [Tv()]), _settings, At(9)));
        Assert.IsEmpty(AlertPolicy.Decide(Outcome(firstScan: true, devices: [Phone()]), _settings, At(9)));
    }

    [TestMethod]
    public void PauseThatHasEnded_Decided_AlertsAgain()
    {
        _settings.AlertsPausedUntil = At(8);

        Assert.HasCount(1, AlertPolicy.Decide(Outcome(newDevices: [Phone()]), _settings, At(9)));
    }

    [TestMethod]
    public void NewDeviceAlertsOff_Decided_GivesNoNewDeviceAlert()
    {
        _settings.AlertOnNewDevice = false;

        Assert.IsEmpty(AlertPolicy.Decide(Outcome(newDevices: [Phone()]), _settings, At(9)));
    }

    [TestMethod]
    public void UnknownAndKnownDevicesReturnWithSettingOn_Decided_AlertsOnlyForUnknown()
    {
        _settings.AlertWhenUnknownReturns = true;
        var known = Phone();
        known.IsKnown = true;

        var alert = AlertPolicy.Decide(Outcome(returned: [known, Tv()]), _settings, At(9)).Single();

        Assert.AreEqual("Unknown device is back online", alert.Title);
        Assert.AreEqual(TvMac, alert.Mac);
    }

    [TestMethod]
    public void UnknownDeviceReturnsWithSettingOff_Decided_GivesNoAlert()
    {
        Assert.IsEmpty(AlertPolicy.Decide(Outcome(returned: [Tv()]), _settings, At(9)));
    }

    private static Device Device(string mac, string ip) => new() { Mac = mac, IpAddress = ip };

    private static Device Phone()
    {
        var phone = Device(PhoneMac, "192.168.1.20");
        phone.Vendor = "Apple";
        phone.DiscoveredNames[NameSource.Mdns] = "Sams-iPhone";
        return phone;
    }

    private static Device Tv()
    {
        var tv = Device(TvMac, "192.168.1.30");
        tv.DiscoveredNames[NameSource.Upnp] = "Living Room TV";
        return tv;
    }

    private static Device[] Many(int count) =>
        Enumerable.Range(1, count).Select(i => new Device { Mac = $"00:11:22:33:44:{i:x2}", CustomName = $"Gadget {i}" }).ToArray();

    private static UpdateOutcome Outcome(
        bool firstScan = false, Device[]? devices = null, Device[]? newDevices = null, Device[]? returned = null)
    {
        var network = new NetworkProfile { Id = "gw:test", Name = "Home", Devices = [.. devices ?? [], .. newDevices ?? [], .. returned ?? []] };
        return new UpdateOutcome(network, firstScan, newDevices ?? [], returned ?? [], []);
    }
}
