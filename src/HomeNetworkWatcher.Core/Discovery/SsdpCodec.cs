using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace HomeNetworkWatcher.Core.Discovery;

/// <summary>UPnP discovery (SSDP) messages and the device description XML they point to.</summary>
public static class SsdpCodec
{
    public const string MulticastAddress = "239.255.255.250";
    public const int Port = 1900;

    /// <summary>Asks only root devices to answer, so each box replies once rather than once per service.</summary>
    public static byte[] BuildSearch() => Encoding.ASCII.GetBytes(
        "M-SEARCH * HTTP/1.1\r\n" +
        $"HOST: {MulticastAddress}:{Port}\r\n" +
        "MAN: \"ssdp:discover\"\r\n" +
        "MX: 2\r\n" +
        "ST: upnp:rootdevice\r\n" +
        "\r\n");

    /// <summary>Headers of a search reply (names in lower case), or null if it isn't one.</summary>
    public static IReadOnlyDictionary<string, string>? ParseResponse(ReadOnlySpan<byte> data)
    {
        var text = Encoding.UTF8.GetString(data);
        var lines = text.Split(["\r\n", "\n"], StringSplitOptions.None);
        if (lines.Length == 0 || !lines[0].StartsWith("HTTP/1.", StringComparison.OrdinalIgnoreCase) || !lines[0].Contains(" 200", StringComparison.Ordinal))
        {
            return null;
        }

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines.Skip(1))
        {
            var colon = line.IndexOf(':');
            if (colon > 0)
            {
                headers[line[..colon].Trim().ToLowerInvariant()] = line[(colon + 1)..].Trim();
            }
        }

        return headers;
    }

    /// <summary>Reads friendlyName, manufacturer and modelName from a device description.</summary>
    public static NameHint? ParseDescription(string xml)
    {
        try
        {
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 256 * 1024 };
            using var reader = XmlReader.Create(new StringReader(xml), settings);
            var doc = XDocument.Load(reader);
            var device = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "device");
            if (device is null)
            {
                return null;
            }

            string? Field(string name) => device.Elements().FirstOrDefault(e => e.Name.LocalName == name)?.Value.Trim() is { Length: > 0 } v ? v : null;

            var manufacturer = Field("manufacturer");
            var model = Field("modelName");
            if (model is not null && manufacturer is not null && !model.Contains(manufacturer.Split(' ')[0], StringComparison.OrdinalIgnoreCase))
            {
                model = $"{manufacturer.Split(' ')[0]} {model}";
            }

            var hint = new NameHint(Field("friendlyName"), model ?? Field("modelDescription"), manufacturer);
            return hint.Name is null && hint.Model is null ? null : hint;
        }
        catch (XmlException)
        {
            return null;
        }
    }
}
