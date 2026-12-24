using HomeNetworkWatcher.Core.Discovery;
using HomeNetworkWatcher.Core.Model;
using HomeNetworkWatcher.Core.Net;
using HomeNetworkWatcher.Core.Vendors;

namespace HomeNetworkWatcher.Core.Inventory;

public sealed record UpdateOutcome(
    NetworkProfile Network,
    bool WasFirstScan,
    IReadOnlyList<Device> NewDevices,
    IReadOnlyList<Device> ReturnedDevices,
    IReadOnlyList<DeviceEvent> Events);

/// <summary>Folds one scan into the saved list of devices and works out what changed.</summary>
public sealed class InventoryUpdater
{
    public const int MaxEvents = 1000;
    public static readonly TimeSpan HistoryKept = TimeSpan.FromDays(14);

    private readonly IVendorLookup _vendors;

    public InventoryUpdater(IVendorLookup vendors) => _vendors = vendors;

    /// <summary>
    /// The router's hardware address identifies the network; if it isn't known yet, the router's IP
    /// address and the subnet do.
    /// </summary>
    public static string NetworkId(ScanResult scan)
    {
        var network = scan.Network ?? throw new ArgumentException("The scan has no network.", nameof(scan));
        var gatewayIp = network.GatewayIp?.ToString();
        var gatewayMac = gatewayIp is null ? null : scan.Devices.FirstOrDefault(d => d.Ip == gatewayIp)?.Mac;
        return gatewayMac is not null ? $"gw:{gatewayMac}" : $"net:{network.Subnet}|{gatewayIp ?? "none"}";
    }

    public UpdateOutcome Apply(Model.Inventory inventory, ScanResult scan, WatcherSettings settings)
    {
        var network = scan.Network ?? throw new ArgumentException("The scan has no network.", nameof(scan));
        var now = scan.FinishedAt;
        var id = NetworkId(scan);
        var profile = inventory.Find(id);
        if (profile is null)
        {
            profile = new NetworkProfile
            {
                Id = id,
                FirstSeen = now,
                Name = $"Network {network.Subnet}",
            };
            inventory.Networks.Add(profile);
        }

        profile.Subnet = network.Subnet.ToString();
        profile.GatewayIp = network.GatewayIp?.ToString();
        var firstScan = !profile.BaselineDone;
        var events = new List<DeviceEvent>();
        var newDevices = new List<Device>();
        var returned = new List<Device>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var observation in scan.Devices)
        {
            seen.Add(observation.Mac);
            var isThisPc = observation.Ip == network.LocalIp.ToString();
            var isGateway = observation.Ip == network.GatewayIp?.ToString();
            var device = profile.Find(observation.Mac);
            if (device is null)
            {
                var randomized = MacAddress.IsRandomized(observation.Mac);
                device = new Device
                {
                    Mac = observation.Mac,
                    FirstSeen = now,
                    IsRandomizedMac = randomized,
                    Vendor = randomized ? null : _vendors.Lookup(observation.Mac),
                    IsKnown = isThisPc || isGateway,
                };
                profile.Devices.Add(device);
                if (!firstScan && !device.IsKnown)
                {
                    newDevices.Add(device);
                }
            }
            else
            {
                if (!device.IsOnline)
                {
                    returned.Add(device);
                }

                if (device.IpAddress is { } oldIp && oldIp != observation.Ip)
                {
                    events.Add(new DeviceEvent(now, DeviceEventKind.AddressChanged, device.Mac, $"{device.DisplayName} moved from {oldIp} to {observation.Ip}"));
                }
            }

            device.IpAddress = observation.Ip;
            device.IsThisPc = isThisPc;
            device.IsGateway = isGateway;
            device.LastSeen = now;
            device.IsOnline = true;
            device.MissedScans = 0;
            foreach (var (source, name) in observation.Names)
            {
                device.DiscoveredNames[source] = name;
            }

            if (observation.Model is not null)
            {
                device.Model = observation.Model;
            }

            if (device.Vendor is null && observation.Manufacturer is not null)
            {
                device.Vendor = observation.Manufacturer;
            }

            device.Kind = DeviceClassifier.Classify(device);
        }

        foreach (var device in newDevices)
        {
            events.Add(new DeviceEvent(now, DeviceEventKind.NewDevice, device.Mac, $"New device: {Label(device)}"));
        }

        foreach (var device in returned)
        {
            events.Add(new DeviceEvent(now, DeviceEventKind.CameOnline, device.Mac, $"{Label(device)} came online"));
        }

        foreach (var device in profile.Devices.Where(d => !seen.Contains(d.Mac)))
        {
            device.MissedScans++;
            if (device.IsOnline && device.MissedScans >= settings.OfflineAfterMissedScans)
            {
                device.IsOnline = false;
                events.Add(new DeviceEvent(now, DeviceEventKind.WentOffline, device.Mac, $"{Label(device)} went offline"));
            }
        }

        if (firstScan)
        {
            events.Insert(0, new DeviceEvent(now, DeviceEventKind.FirstScan, "", $"First scan of this network found {scan.Devices.Count} devices"));
            profile.BaselineDone = scan.Devices.Count > 0;
        }

        profile.LastScan = now;
        profile.Events.AddRange(events);
        if (profile.Events.Count > MaxEvents)
        {
            profile.Events.RemoveRange(0, profile.Events.Count - MaxEvents);
        }

        profile.History.Add(new PresencePoint(now, profile.Devices.Count(d => d.IsOnline), profile.Devices.Count(d => d.IsOnline && !d.IsKnown)));
        profile.History.RemoveAll(p => now - p.Time > HistoryKept);

        return new UpdateOutcome(profile, firstScan, newDevices, returned, events);
    }

    private static string Label(Device device) =>
        device.IpAddress is null ? device.DisplayName : $"{device.DisplayName} ({device.IpAddress})";
}
