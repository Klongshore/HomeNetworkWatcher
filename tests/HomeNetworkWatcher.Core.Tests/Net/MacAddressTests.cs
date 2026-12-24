using HomeNetworkWatcher.Core.Net;

namespace HomeNetworkWatcher.Core.Tests.Net;

[TestClass]
public sealed class MacAddressTests
{
    [TestMethod]
    [DataRow("3C:2E:F9:00:00:01")]
    [DataRow("3C-2E-F9-00-00-01")]
    [DataRow("3c2ef9000001")]
    [DataRow("3c2e.f900.0001")]
    [DataRow("  3c:2e:f9:00:00:01  ")]
    public void AcceptedSpelling_Normalized_ReturnsLowercaseColonForm(string text)
    {
        Assert.AreEqual("3c:2e:f9:00:00:01", MacAddress.Normalize(text));
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("   ")]
    [DataRow("3c:2e:f9:00:00")]
    [DataRow("3c:2e:f9:00:00:01:02")]
    [DataRow("zz:2e:f9:00:00:01")]
    [DataRow("3c 2e f9 00 00 01")]
    [DataRow("3c:2e:f9:00:00:01/x")]
    public void MalformedText_Normalized_ReturnsNull(string text)
    {
        Assert.IsNull(MacAddress.Normalize(text));
    }

    [TestMethod]
    public void NullText_Normalized_ReturnsNull()
    {
        Assert.IsNull(MacAddress.Normalize(null));
    }

    [TestMethod]
    public void SixBytes_Formatted_ReturnsColonForm()
    {
        Assert.AreEqual("00:1a:2b:3c:4d:5e", MacAddress.Format([0x00, 0x1A, 0x2B, 0x3C, 0x4D, 0x5E]));
    }

    [TestMethod]
    public void FiveBytes_Formatted_ReturnsNull()
    {
        Assert.IsNull(MacAddress.Format([1, 2, 3, 4, 5]));
    }

    [TestMethod]
    [DataRow("da:a1:19:00:00:40", true)]
    [DataRow("02:00:00:00:00:01", true)]
    [DataRow("3c:2e:f9:00:00:01", false)]
    [DataRow("00:00:00:00:00:01", false)]
    public void LocallyAdministeredBit_CheckedForRandomization_MatchesBit(string mac, bool expected)
    {
        Assert.AreEqual(expected, MacAddress.IsRandomized(mac));
    }

    [TestMethod]
    [DataRow("3c:2e:f9:00:00:01", true)]
    [DataRow("da:a1:19:00:00:40", true)]
    [DataRow("00:00:00:00:00:00", false)]
    [DataRow("ff:ff:ff:ff:ff:ff", false)]
    [DataRow("01:00:5e:00:00:fb", false)]
    [DataRow("33:33:00:00:00:01", false)]
    public void Address_CheckedForUnicast_RejectsZeroBroadcastAndMulticast(string mac, bool expected)
    {
        Assert.AreEqual(expected, MacAddress.IsUsableUnicast(mac));
    }

    [TestMethod]
    public void NullAddress_CheckedForUnicast_ReturnsFalse()
    {
        Assert.IsFalse(MacAddress.IsUsableUnicast(null));
    }

    [TestMethod]
    public void LowercaseAddress_OuiTaken_ReturnsFirstThreeBytesUppercase()
    {
        Assert.AreEqual("3C2EF9", MacAddress.Oui("3c:2e:f9:12:34:56"));
    }
}
