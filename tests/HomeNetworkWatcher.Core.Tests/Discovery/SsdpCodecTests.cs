using System.Text;
using HomeNetworkWatcher.Core.Discovery;

namespace HomeNetworkWatcher.Core.Tests.Discovery;

[TestClass]
public sealed class SsdpCodecTests
{
    [TestMethod]
    public void Search_Built_AsksRootDevicesOnMulticastGroup()
    {
        var text = Encoding.ASCII.GetString(SsdpCodec.BuildSearch());

        Assert.StartsWith("M-SEARCH * HTTP/1.1\r\n", text);
        Assert.Contains("HOST: 239.255.255.250:1900\r\n", text);
        Assert.Contains("MAN: \"ssdp:discover\"\r\n", text);
        Assert.Contains("ST: upnp:rootdevice\r\n", text);
        Assert.EndsWith("\r\n\r\n", text);
    }

    [TestMethod]
    public void SuccessfulSearchReply_Parsed_ReturnsHeadersByLowercaseName()
    {
        var reply = Encoding.UTF8.GetBytes(
            "HTTP/1.1 200 OK\r\n" +
            "CACHE-CONTROL: max-age=1800\r\n" +
            "Location: http://192.168.1.30:8060/dial/dd.xml\r\n" +
            "ST: upnp:rootdevice\r\n" +
            "USN: uuid:roku:ecp:X00000000001::upnp:rootdevice\r\n" +
            "\r\n");

        var headers = SsdpCodec.ParseResponse(reply);

        Assert.IsNotNull(headers);
        Assert.AreEqual("http://192.168.1.30:8060/dial/dd.xml", headers["location"]);
        Assert.AreEqual("upnp:rootdevice", headers["st"]);
        Assert.AreEqual("max-age=1800", headers["cache-control"]);
    }

    [TestMethod]
    [DataRow("HTTP/1.1 404 Not Found\r\nLOCATION: http://192.168.1.30/\r\n\r\n")]
    [DataRow("NOTIFY * HTTP/1.1\r\nLOCATION: http://192.168.1.30/\r\n\r\n")]
    [DataRow("")]
    public void ReplyThatIsNotASuccessfulSearchAnswer_Parsed_ReturnsNull(string text)
    {
        Assert.IsNull(SsdpCodec.ParseResponse(Encoding.UTF8.GetBytes(text)));
    }

    [TestMethod]
    public void DescriptionWithNamespace_Parsed_ReturnsFriendlyNameModelAndMaker()
    {
        var hint = SsdpCodec.ParseDescription(Description(
            "<friendlyName>Living Room Roku</friendlyName><manufacturer>Roku</manufacturer><modelName>Roku Ultra</modelName>"));

        Assert.AreEqual(new NameHint("Living Room Roku", "Roku Ultra", "Roku"), hint);
    }

    [TestMethod]
    public void ModelWithoutMakerName_Parsed_PutsMakerFirstWordInFront()
    {
        var hint = SsdpCodec.ParseDescription(Description(
            "<friendlyName>[TV] Samsung 7 Series (55)</friendlyName><manufacturer>Samsung Electronics</manufacturer><modelName>UN55TU7000</modelName>"));

        Assert.IsNotNull(hint);
        Assert.AreEqual("Samsung UN55TU7000", hint.Model);
    }

    [TestMethod]
    public void DescriptionWithoutModelName_Parsed_UsesModelDescription()
    {
        var hint = SsdpCodec.ParseDescription(Description(
            "<friendlyName>Office printer</friendlyName><modelDescription>Color laser printer</modelDescription>"));

        Assert.IsNotNull(hint);
        Assert.AreEqual("Color laser printer", hint.Model);
        Assert.IsNull(hint.Manufacturer);
    }

    [TestMethod]
    public void DescriptionWithDtd_Parsed_IsRefusedWithoutThrowing()
    {
        const string xml =
            "<?xml version=\"1.0\"?><!DOCTYPE root [<!ENTITY name \"Injected\">]>" +
            "<root><device><friendlyName>&name;</friendlyName></device></root>";

        Assert.IsNull(SsdpCodec.ParseDescription(xml));
    }

    [TestMethod]
    [DataRow("<root><specVersion><major>1</major></specVersion></root>")]
    [DataRow("<root><device><deviceType>urn:x</deviceType></device></root>")]
    [DataRow("<root><device><friendlyName>unclosed")]
    [DataRow("not xml at all")]
    public void DescriptionWithoutUsableDevice_Parsed_ReturnsNull(string xml)
    {
        Assert.IsNull(SsdpCodec.ParseDescription(xml));
    }

    private static string Description(string deviceFields) =>
        "<?xml version=\"1.0\"?>" +
        "<root xmlns=\"urn:schemas-upnp-org:device-1-0\">" +
        "<specVersion><major>1</major><minor>0</minor></specVersion>" +
        $"<device><deviceType>urn:roku-com:device:player:1-0</deviceType>{deviceFields}</device>" +
        "</root>";
}
