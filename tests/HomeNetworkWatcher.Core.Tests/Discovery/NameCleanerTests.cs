using HomeNetworkWatcher.Core.Discovery;
using HomeNetworkWatcher.Core.Model;

namespace HomeNetworkWatcher.Core.Tests.Discovery;

[TestClass]
public sealed class NameCleanerTests
{
    [TestMethod]
    [DataRow("Sams-iPhone.local", "Sams-iPhone")]
    [DataRow("Sams-iPhone.local.", "Sams-iPhone")]
    [DataRow("Office-Printer.LOCAL", "Office-Printer")]
    [DataRow("living-room-tv.home.arpa", "living-room-tv")]
    public void MdnsName_Cleaned_DropsLocalSuffix(string raw, string expected)
    {
        Assert.AreEqual(expected, NameCleaner.Clean(raw, NameSource.Mdns));
    }

    [TestMethod]
    [DataRow("laptop.lan", "laptop")]
    [DataRow("laptop.myrouter.net", "laptop")]
    [DataRow("Galaxy-S24.", "Galaxy-S24")]
    public void DnsName_Cleaned_KeepsFirstLabel(string raw, string expected)
    {
        Assert.AreEqual(expected, NameCleaner.Clean(raw, NameSource.Dns));
    }

    [TestMethod]
    public void UpnpNameWithDots_Cleaned_KeepsDots()
    {
        Assert.AreEqual("Mr. Coffee 2.0", NameCleaner.Clean("Mr. Coffee 2.0", NameSource.Upnp));
    }

    [TestMethod]
    [DataRow("192.168.1.20", NameSource.Dns)]
    [DataRow("192-168-1-20", NameSource.Dns)]
    [DataRow("ip-192-168-1-20.lan", NameSource.Dns)]
    [DataRow("fe80::1", NameSource.Mdns)]
    [DataRow(".local", NameSource.Mdns)]
    [DataRow("   ", NameSource.NetBios)]
    public void AddressLikeOrEmptyName_Cleaned_ReturnsNull(string raw, NameSource source)
    {
        Assert.IsNull(NameCleaner.Clean(raw, source));
    }

    [TestMethod]
    public void NullName_Cleaned_ReturnsNull()
    {
        Assert.IsNull(NameCleaner.Clean(null, NameSource.NetBios));
    }

    [TestMethod]
    public void NameWithControlCharacters_Cleaned_RemovesThem()
    {
        Assert.AreEqual("OFFICE-PC", NameCleaner.Clean("OFFICE-\0PC\r\n", NameSource.NetBios));
    }

    [TestMethod]
    public void VeryLongName_Cleaned_IsCutTo64Characters()
    {
        var cleaned = NameCleaner.Clean(new string('x', 100), NameSource.Upnp);

        Assert.AreEqual(new string('x', 64), cleaned);
    }
}
