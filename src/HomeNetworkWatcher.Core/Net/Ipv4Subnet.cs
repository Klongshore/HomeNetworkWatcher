using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;

namespace HomeNetworkWatcher.Core.Net;

/// <summary>An IPv4 network such as 192.168.1.0/24.</summary>
public readonly record struct Ipv4Subnet
{
    public Ipv4Subnet(IPAddress address, int prefixLength)
    {
        if (address.AddressFamily != AddressFamily.InterNetwork)
        {
            throw new ArgumentException("Only IPv4 is supported.", nameof(address));
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(prefixLength, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(prefixLength, 32);

        PrefixLength = prefixLength;
        NetworkValue = ToUInt(address) & Mask(prefixLength);
    }

    public uint NetworkValue { get; }
    public int PrefixLength { get; }

    public IPAddress Network => FromUInt(NetworkValue);
    public uint BroadcastValue => NetworkValue | ~Mask(PrefixLength);

    /// <summary>Number of usable host addresses (all addresses for /31 and /32).</summary>
    public long HostCount => PrefixLength >= 31 ? 1L << (32 - PrefixLength) : (1L << (32 - PrefixLength)) - 2;

    public bool Contains(IPAddress address) =>
        address.AddressFamily == AddressFamily.InterNetwork && (ToUInt(address) & Mask(PrefixLength)) == NetworkValue;

    public IEnumerable<IPAddress> Hosts()
    {
        if (PrefixLength >= 31)
        {
            for (var v = (ulong)NetworkValue; v <= BroadcastValue; v++)
            {
                yield return FromUInt((uint)v);
            }

            yield break;
        }

        for (var v = (ulong)NetworkValue + 1; v < BroadcastValue; v++)
        {
            yield return FromUInt((uint)v);
        }
    }

    public override string ToString() => $"{Network}/{PrefixLength}";

    public static Ipv4Subnet FromMask(IPAddress address, IPAddress mask)
    {
        var m = ToUInt(mask);
        var prefix = 0;
        while (prefix < 32 && (m & (0x80000000u >> prefix)) != 0)
        {
            prefix++;
        }

        return new Ipv4Subnet(address, prefix);
    }

    public static bool TryParse(string? text, out Ipv4Subnet subnet)
    {
        subnet = default;
        var parts = text?.Split('/');
        if (parts is not { Length: 2 }
            || !IPAddress.TryParse(parts[0], out var ip)
            || ip.AddressFamily != AddressFamily.InterNetwork
            || !int.TryParse(parts[1], out var prefix)
            || prefix is < 0 or > 32)
        {
            return false;
        }

        subnet = new Ipv4Subnet(ip, prefix);
        return true;
    }

    /// <summary>
    /// True for the address ranges set aside for private networks (10.x, 172.16–31.x, 192.168.x),
    /// which is what home routers hand out.
    /// </summary>
    public static bool IsPrivate(IPAddress address)
    {
        if (address.AddressFamily != AddressFamily.InterNetwork)
        {
            return false;
        }

        var b = address.GetAddressBytes();
        return b[0] == 10
            || (b[0] == 172 && b[1] is >= 16 and <= 31)
            || (b[0] == 192 && b[1] == 168);
    }

    public static uint ToUInt(IPAddress address) => BinaryPrimitives.ReadUInt32BigEndian(address.GetAddressBytes());

    public static IPAddress FromUInt(uint value)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
        return new IPAddress(bytes);
    }

    private static uint Mask(int prefix) => prefix == 0 ? 0u : uint.MaxValue << (32 - prefix);
}
