using HomeNetworkWatcher.Core.Inventory;
using HomeNetworkWatcher.Core.Model;

namespace HomeNetworkWatcher.Core.Tests.Inventory;

[TestClass]
public sealed class DeviceClassifierTests
{
    [TestMethod]
    public void MdnsNameWithIphone_Classified_IsPhone()
    {
        Assert.AreEqual(DeviceKind.Phone, DeviceClassifier.Classify(Named(NameSource.Mdns, "Sams-iPhone")));
    }

    [TestMethod]
    public void NameEndingInRoku_Classified_IsTvOrStreamer()
    {
        Assert.AreEqual(DeviceKind.TvOrStreamer, DeviceClassifier.Classify(Named(NameSource.Dns, "Living-Room-Roku")));
    }

    [TestMethod]
    public void EspressifVendor_Classified_IsSmartHome()
    {
        Assert.AreEqual(DeviceKind.SmartHome, DeviceClassifier.Classify(new Device { Vendor = "Espressif" }));
    }

    [TestMethod]
    public void WordContainingRing_Classified_IsNotCamera()
    {
        var device = Named(NameSource.NetBios, "STRING-THEORY");

        Assert.AreNotEqual(DeviceKind.Camera, DeviceClassifier.Classify(device));
    }

    [TestMethod]
    public void RingAsWholeWord_Classified_IsCamera()
    {
        Assert.AreEqual(DeviceKind.Camera, DeviceClassifier.Classify(new Device { Vendor = "Ring" }));
    }

    [TestMethod]
    public void GatewayWithStreamerName_Classified_IsRouter()
    {
        var device = Named(NameSource.Dns, "Living-Room-Roku");
        device.IsGateway = true;

        Assert.AreEqual(DeviceKind.Router, DeviceClassifier.Classify(device));
    }

    [TestMethod]
    public void ThisPc_Classified_IsThisPc()
    {
        Assert.AreEqual(DeviceKind.ThisPc, DeviceClassifier.Classify(new Device { IsThisPc = true, IsGateway = true }));
    }

    [TestMethod]
    [DataRow("HP LaserJet Pro M404", DeviceKind.Printer)]
    [DataRow("Xbox Series X", DeviceKind.GameConsole)]
    [DataRow("Sonos One", DeviceKind.Speaker)]
    [DataRow("Synology DiskStation", DeviceKind.Storage)]
    [DataRow("iPad Air", DeviceKind.Tablet)]
    [DataRow("MacBook Pro", DeviceKind.Computer)]
    public void ModelText_Classified_MatchesKind(string model, DeviceKind expected)
    {
        Assert.AreEqual(expected, DeviceClassifier.Classify(new Device { Model = model }));
    }

    [TestMethod]
    public void NameWithPcSuffix_Classified_IsComputer()
    {
        Assert.AreEqual(DeviceKind.Computer, DeviceClassifier.Classify(Named(NameSource.NetBios, "OFFICE-PC")));
    }

    [TestMethod]
    public void CustomName_Classified_IsConsidered()
    {
        Assert.AreEqual(DeviceKind.TvOrStreamer, DeviceClassifier.Classify(new Device { CustomName = "Bedroom Chromecast" }));
    }

    [TestMethod]
    public void NothingKnown_Classified_IsUnknown()
    {
        Assert.AreEqual(DeviceKind.Unknown, DeviceClassifier.Classify(new Device()));
    }

    [TestMethod]
    [DataRow(DeviceKind.TvOrStreamer, "TV or streamer")]
    [DataRow(DeviceKind.SmartHome, "Smart home")]
    [DataRow(DeviceKind.Unknown, "")]
    public void Kind_Described_ReturnsLabel(DeviceKind kind, string expected)
    {
        Assert.AreEqual(expected, DeviceClassifier.Describe(kind));
    }

    private static Device Named(NameSource source, string name) => new() { DiscoveredNames = { [source] = name } };
}
