using System.Net;
using HomeNetworkWatcher.Core.Net;

namespace HomeNetworkWatcher.Core.Tests.Net;

[TestClass]
public sealed class Ipv4SubnetTests
{
    [TestMethod]
    [DataRow("255.255.255.0", 24, "192.168.1.0/24")]
    [DataRow("255.255.252.0", 22, "192.168.0.0/22")]
    [DataRow("255.255.0.0", 16, "192.168.0.0/16")]
    [DataRow("255.255.255.252", 30, "192.168.1.12/30")]
    public void AddressAndMask_FromMask_GivesPrefixAndNetwork(string mask, int prefix, string text)
    {
        var subnet = Ipv4Subnet.FromMask(IPAddress.Parse("192.168.1.14"), IPAddress.Parse(mask));

        Assert.AreEqual(prefix, subnet.PrefixLength);
        Assert.AreEqual(text, subnet.ToString());
    }

    [TestMethod]
    [DataRow("192.168.1.1", true)]
    [DataRow("192.168.1.255", true)]
    [DataRow("192.168.2.1", false)]
    [DataRow("10.0.0.1", false)]
    public void Ipv4Address_CheckedForMembership_MatchesRange(string ip, bool expected)
    {
        var subnet = new Ipv4Subnet(IPAddress.Parse("192.168.1.10"), 24);

        Assert.AreEqual(expected, subnet.Contains(IPAddress.Parse(ip)));
    }

    [TestMethod]
    public void Ipv6Address_CheckedForMembership_ReturnsFalse()
    {
        var subnet = new Ipv4Subnet(IPAddress.Parse("192.168.1.10"), 24);

        Assert.IsFalse(subnet.Contains(IPAddress.IPv6Loopback));
    }

    [TestMethod]
    public void Slash24_HostsListed_Gives254FromDot1ToDot254()
    {
        var subnet = new Ipv4Subnet(IPAddress.Parse("192.168.1.10"), 24);

        var hosts = subnet.Hosts().ToList();

        Assert.HasCount(254, hosts);
        Assert.AreEqual(254, subnet.HostCount);
        Assert.AreEqual(IPAddress.Parse("192.168.1.1"), hosts[0]);
        Assert.AreEqual(IPAddress.Parse("192.168.1.254"), hosts[^1]);
    }

    [TestMethod]
    public void Slash30_HostsListed_GivesTwoMiddleAddresses()
    {
        var subnet = new Ipv4Subnet(IPAddress.Parse("10.0.0.5"), 30);

        var hosts = subnet.Hosts().ToList();

        Assert.AreEqual(2, subnet.HostCount);
        CollectionAssert.AreEqual(new[] { IPAddress.Parse("10.0.0.5"), IPAddress.Parse("10.0.0.6") }, hosts);
    }

    [TestMethod]
    public void Slash31_HostsListed_GivesBothAddresses()
    {
        var subnet = new Ipv4Subnet(IPAddress.Parse("10.0.0.7"), 31);

        var hosts = subnet.Hosts().ToList();

        Assert.AreEqual(2, subnet.HostCount);
        CollectionAssert.AreEqual(new[] { IPAddress.Parse("10.0.0.6"), IPAddress.Parse("10.0.0.7") }, hosts);
    }

    [TestMethod]
    [DataRow("10.1.2.3", true)]
    [DataRow("172.16.0.1", true)]
    [DataRow("172.31.255.254", true)]
    [DataRow("172.32.0.1", false)]
    [DataRow("172.15.0.1", false)]
    [DataRow("192.168.0.1", true)]
    [DataRow("192.169.0.1", false)]
    [DataRow("8.8.8.8", false)]
    [DataRow("100.64.0.1", false)]
    [DataRow("fd00::1", false)]
    public void Address_CheckedForPrivateRange_MatchesHomeRanges(string ip, bool expected)
    {
        Assert.AreEqual(expected, Ipv4Subnet.IsPrivate(IPAddress.Parse(ip)));
    }

    [TestMethod]
    public void ValidText_Parsed_ReturnsNetwork()
    {
        Assert.IsTrue(Ipv4Subnet.TryParse("10.20.30.40/8", out var subnet));
        Assert.AreEqual("10.0.0.0/8", subnet.ToString());
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("10.0.0.0")]
    [DataRow("10.0.0.0/33")]
    [DataRow("10.0.0.0/-1")]
    [DataRow("10.0.0.0/x")]
    [DataRow("fe80::/64")]
    [DataRow("router/24")]
    [DataRow("10.0.0.0/8/8")]
    public void InvalidText_Parsed_ReturnsFalse(string text)
    {
        Assert.IsFalse(Ipv4Subnet.TryParse(text, out _));
    }

    [TestMethod]
    public void NullText_Parsed_ReturnsFalse()
    {
        Assert.IsFalse(Ipv4Subnet.TryParse(null, out _));
    }

    [TestMethod]
    public void Ipv6Address_Constructed_Throws()
    {
        Assert.ThrowsExactly<ArgumentException>(() => new Ipv4Subnet(IPAddress.IPv6Loopback, 64));
    }
}
