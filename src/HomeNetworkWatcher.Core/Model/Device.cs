using System.Text.Json.Serialization;

namespace HomeNetworkWatcher.Core.Model;

public enum DeviceKind
{
    Unknown,
    ThisPc,
    Router,
    Computer,
    Phone,
    Tablet,
    TvOrStreamer,
    Speaker,
    Printer,
    Camera,
    GameConsole,
    SmartHome,
    Storage,
}

/// <summary>Where a device's name came from. The order is the order of preference.</summary>
public enum NameSource
{
    /// <summary>The UPnP "friendly name" a device announces (TVs, speakers, printers, media servers).</summary>
    Upnp,

    /// <summary>Bonjour / mDNS name, e.g. "Sams-iPhone.local".</summary>
    Mdns,

    /// <summary>Windows file-sharing (NetBIOS) computer name.</summary>
    NetBios,

    /// <summary>Name the router's DNS knows the device by (usually its DHCP host name).</summary>
    Dns,
}

/// <summary>One device on a network, identified by its hardware (MAC) address.</summary>
public sealed class Device
{
    public string Mac { get; set; } = "";
    public string? IpAddress { get; set; }

    /// <summary>The name the user gave it. Wins over every discovered name.</summary>
    public string? CustomName { get; set; }

    /// <summary>The user said they recognize it. Unknown devices are the ones the app warns about.</summary>
    public bool IsKnown { get; set; }

    public string? Notes { get; set; }
    public string? Vendor { get; set; }
    public bool IsRandomizedMac { get; set; }
    public bool IsThisPc { get; set; }
    public bool IsGateway { get; set; }
    public Dictionary<NameSource, string> DiscoveredNames { get; set; } = [];

    /// <summary>Model text from the device's UPnP description, e.g. "Roku Ultra".</summary>
    public string? Model { get; set; }

    public DeviceKind Kind { get; set; }
    public DateTimeOffset FirstSeen { get; set; }
    public DateTimeOffset LastSeen { get; set; }
    public bool IsOnline { get; set; }

    /// <summary>Scans in a row that didn't find it.</summary>
    public int MissedScans { get; set; }

    /// <summary>The best name to show: the user's own, then a discovered one, then the maker.</summary>
    [JsonIgnore]
    public string DisplayName
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(CustomName))
            {
                return CustomName;
            }

            if (BestDiscoveredName is { } discovered)
            {
                return discovered;
            }

            if (IsThisPc)
            {
                return "This PC";
            }

            if (!string.IsNullOrWhiteSpace(Model))
            {
                return Model;
            }

            if (!string.IsNullOrWhiteSpace(Vendor))
            {
                return $"{Vendor} device";
            }

            return IsRandomizedMac ? "Device with a private address" : "Unnamed device";
        }
    }

    [JsonIgnore]
    public string? BestDiscoveredName =>
        Enum.GetValues<NameSource>()
            .Select(s => DiscoveredNames.TryGetValue(s, out var n) ? n : null)
            .FirstOrDefault(n => !string.IsNullOrWhiteSpace(n));
}
