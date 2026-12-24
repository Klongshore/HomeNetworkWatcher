using System.Net;
using System.Text;
using HomeNetworkWatcher.Core.Discovery;
using Moq;

namespace HomeNetworkWatcher.Core.Tests.Discovery;

[TestClass]
public sealed class UpnpNameSourceTests
{
    private const string RokuXml =
        "<root xmlns=\"urn:schemas-upnp-org:device-1-0\"><device>" +
        "<friendlyName>Living Room Roku</friendlyName><manufacturer>Roku</manufacturer><modelName>Roku Ultra</modelName>" +
        "</device></root>";

    private static readonly IPAddress Roku = IPAddress.Parse("192.168.1.30");
    private static readonly IPAddress Other = IPAddress.Parse("192.168.1.31");

    private readonly Mock<IUdpExchange> _udp = new();
    private readonly Mock<IHttpFetcher> _http = new();
    private readonly List<(IPAddress From, byte[] Data)> _replies = [];

    public UpnpNameSourceTests()
    {
        _udp.Setup(u => u.MulticastAsync(It.IsAny<IPAddress>(), It.IsAny<IPEndPoint>(), It.IsAny<byte[]>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => (IReadOnlyList<(IPAddress From, byte[] Data)>)_replies.ToList());
        _http.Setup(h => h.GetSmallTextAsync(It.IsAny<Uri>(), It.IsAny<int>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(RokuXml);
    }

    [TestMethod]
    public async Task ReplyWithLocationOnSameDevice_Resolved_ReturnsDescriptionNames()
    {
        Reply(Roku, "http://192.168.1.30:8060/dial/dd.xml");

        var hints = await Source().ResolveAsync([Roku], TestData.HomeNetwork(), CancellationToken.None);

        Assert.AreEqual(new NameHint("Living Room Roku", "Roku Ultra", "Roku"), hints["192.168.1.30"]);
        _http.Verify(h => h.GetSmallTextAsync(new Uri("http://192.168.1.30:8060/dial/dd.xml"), 64 * 1024, It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()), Times.Once);
        _udp.Verify(u => u.MulticastAsync(
            IPAddress.Parse("192.168.1.10"),
            new IPEndPoint(IPAddress.Parse("239.255.255.250"), 1900),
            It.IsAny<byte[]>(),
            It.IsAny<TimeSpan>(),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [TestMethod]
    [DataRow("http://192.168.1.99:8060/dd.xml")]
    [DataRow("http://evil.example.com/dd.xml")]
    [DataRow("file:///192.168.1.30/dd.xml")]
    [DataRow("not a url")]
    public async Task LocationPointingElsewhere_Resolved_IsNotFetched(string location)
    {
        Reply(Roku, location);

        var hints = await Source().ResolveAsync([Roku], TestData.HomeNetwork(), CancellationToken.None);

        Assert.IsEmpty(hints);
        _http.Verify(h => h.GetSmallTextAsync(It.IsAny<Uri>(), It.IsAny<int>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestMethod]
    public async Task ReplyFromHostNotAskedAbout_Resolved_IsIgnored()
    {
        Reply(Other, "http://192.168.1.31/dd.xml");

        var hints = await Source().ResolveAsync([Roku], TestData.HomeNetwork(), CancellationToken.None);

        Assert.IsEmpty(hints);
        _http.Verify(h => h.GetSmallTextAsync(It.IsAny<Uri>(), It.IsAny<int>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestMethod]
    public async Task SameLocationOnLaterSearch_Resolved_UsesCachedDescription()
    {
        Reply(Roku, "http://192.168.1.30:8060/dial/dd.xml");
        var source = Source();

        await source.ResolveAsync([Roku], TestData.HomeNetwork(), CancellationToken.None);
        var second = await source.ResolveAsync([Roku], TestData.HomeNetwork(), CancellationToken.None);

        Assert.AreEqual("Living Room Roku", second["192.168.1.30"].Name);
        _http.Verify(h => h.GetSmallTextAsync(It.IsAny<Uri>(), It.IsAny<int>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [TestMethod]
    public async Task DescriptionThatFailsToLoad_Resolved_GivesNoHintAndIsNotRetried()
    {
        _http.Setup(h => h.GetSmallTextAsync(It.IsAny<Uri>(), It.IsAny<int>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string?)null);
        Reply(Roku, "http://192.168.1.30:8060/dial/dd.xml");
        var source = Source();

        var first = await source.ResolveAsync([Roku], TestData.HomeNetwork(), CancellationToken.None);
        await source.ResolveAsync([Roku], TestData.HomeNetwork(), CancellationToken.None);

        Assert.IsEmpty(first);
        _http.Verify(h => h.GetSmallTextAsync(It.IsAny<Uri>(), It.IsAny<int>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [TestMethod]
    public async Task RepeatedRepliesFromOneDevice_Resolved_FetchesOnce()
    {
        Reply(Roku, "http://192.168.1.30:8060/dial/dd.xml");
        Reply(Roku, "http://192.168.1.30:8060/dial/dd.xml");

        await Source().ResolveAsync([Roku], TestData.HomeNetwork(), CancellationToken.None);

        _http.Verify(h => h.GetSmallTextAsync(It.IsAny<Uri>(), It.IsAny<int>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    private UpnpNameSource Source() => new(_udp.Object, _http.Object);

    private void Reply(IPAddress from, string location) =>
        _replies.Add((from, Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nLOCATION: {location}\r\nST: upnp:rootdevice\r\n\r\n")));
}
