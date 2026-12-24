using System.Net.NetworkInformation;
using System.Net.Sockets;
using HomeNetworkWatcher.Core.Discovery;
using HomeNetworkWatcher.Core.Net;

namespace HomeNetworkWatcher.App.Windows;

/// <summary>Finds the adapter that carries the PC's default route (the one with an IPv4 gateway).</summary>
internal sealed class WindowsNetworkInfo : INetworkInfoProvider
{
    public NetworkInfo? GetCurrent()
    {
        var candidates = new List<(NetworkInfo Info, bool Physical, long Speed)>();
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up
                || nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
            {
                continue;
            }

            IPInterfaceProperties props;
            int index;
            try
            {
                props = nic.GetIPProperties();
                index = props.GetIPv4Properties().Index;
            }
            catch (NetworkInformationException)
            {
                continue;
            }

            var gateway = props.GatewayAddresses
                .Select(g => g.Address)
                .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !a.Equals(System.Net.IPAddress.Any));
            var address = props.UnicastAddresses.FirstOrDefault(u => u.Address.AddressFamily == AddressFamily.InterNetwork);
            if (gateway is null || address is null)
            {
                continue;
            }

            var mac = MacAddress.Format(nic.GetPhysicalAddress().GetAddressBytes());
            var info = new NetworkInfo(nic.Name, index, address.Address, address.PrefixLength, mac, gateway);
            var physical = nic.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211 or NetworkInterfaceType.GigabitEthernet;
            candidates.Add((info, physical, nic.Speed));
        }

        // Prefer real Ethernet or Wi-Fi adapters with a home address over VPN and virtual adapters.
        return candidates
            .OrderByDescending(c => Ipv4Subnet.IsPrivate(c.Info.LocalIp))
            .ThenByDescending(c => c.Physical)
            .ThenByDescending(c => c.Speed)
            .Select(c => c.Info)
            .FirstOrDefault();
    }
}
