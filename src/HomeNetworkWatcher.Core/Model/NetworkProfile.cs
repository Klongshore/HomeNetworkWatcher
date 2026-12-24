namespace HomeNetworkWatcher.Core.Model;

/// <summary>
/// One network the PC has been on, told apart by the router's hardware address, so a laptop that visits a
/// café doesn't mix the café's devices into the home list.
/// </summary>
public sealed class NetworkProfile
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Subnet { get; set; } = "";
    public string? GatewayIp { get; set; }
    public DateTimeOffset FirstSeen { get; set; }
    public DateTimeOffset? LastScan { get; set; }

    /// <summary>Set after the first scan, whose devices are recorded without a "new device" alert each.</summary>
    public bool BaselineDone { get; set; }

    public List<Device> Devices { get; set; } = [];
    public List<DeviceEvent> Events { get; set; } = [];
    public List<PresencePoint> History { get; set; } = [];

    public Device? Find(string mac) => Devices.FirstOrDefault(d => string.Equals(d.Mac, mac, StringComparison.OrdinalIgnoreCase));
}

public sealed class Inventory
{
    public int Version { get; set; } = 1;
    public List<NetworkProfile> Networks { get; set; } = [];

    public NetworkProfile? Find(string id) => Networks.FirstOrDefault(n => n.Id == id);
}

public enum DeviceEventKind
{
    FirstScan,
    NewDevice,
    CameOnline,
    WentOffline,
    AddressChanged,
}

public sealed record DeviceEvent(DateTimeOffset Time, DeviceEventKind Kind, string Mac, string Text);

/// <summary>How many devices were online after one scan, for the history chart.</summary>
public sealed record PresencePoint(DateTimeOffset Time, int Online, int UnknownOnline);
