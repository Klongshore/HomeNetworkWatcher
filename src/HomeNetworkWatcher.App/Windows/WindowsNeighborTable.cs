using System.Net;
using System.Runtime.InteropServices;
using HomeNetworkWatcher.Core.Discovery;
using HomeNetworkWatcher.Core.Net;

namespace HomeNetworkWatcher.App.Windows;

/// <summary>
/// Reads Windows' ARP (neighbor) table with GetIpNetTable2, which also says whether each entry was
/// confirmed recently. Falls back to the older GetIpNetTable, which doesn't.
/// </summary>
internal sealed class WindowsNeighborTable : INeighborTable
{
    // MIB_IPNET_ROW2 layout (x64 and x86 alike): SOCKADDR_INET Address (28), InterfaceIndex (4),
    // InterfaceLuid (8), PhysicalAddress[32], PhysicalAddressLength (4), State (4), Flags (1 + 3 padding),
    // ReachabilityTime (4) = 88 bytes. MIB_IPNET_TABLE2 is NumEntries then 4 bytes padding, then the rows.
    private const int Row2Size = 88;
    private const int Row2InterfaceIndex = 28;
    private const int Row2Physical = 40;
    private const int Row2PhysicalLength = 72;
    private const int Row2State = 76;

    // MIB_IPNETROW: dwIndex, dwPhysAddrLen, bPhysAddr[8], dwAddr, dwType = 24 bytes.
    private const int Row1Size = 24;

    public IReadOnlyList<NeighborEntry> Read(int interfaceIndex)
    {
        try
        {
            return ReadModern(interfaceIndex);
        }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException or InvalidOperationException)
        {
            return ReadLegacy(interfaceIndex);
        }
    }

    private static List<NeighborEntry> ReadModern(int interfaceIndex)
    {
        var result = Native.GetIpNetTable2(Native.AF_INET, out var table);
        if (result != Native.NO_ERROR)
        {
            throw new InvalidOperationException($"GetIpNetTable2 failed ({result}).");
        }

        try
        {
            var count = Marshal.ReadInt32(table);
            var entries = new List<NeighborEntry>(count);
            for (var i = 0; i < count; i++)
            {
                var row = table + 8 + (i * Row2Size);
                var family = (ushort)Marshal.ReadInt16(row);
                if (family != Native.AF_INET || Marshal.ReadInt32(row + Row2InterfaceIndex) != interfaceIndex)
                {
                    continue;
                }

                var ip = new IPAddress(ReadBytes(row + 4, 4));
                var length = Marshal.ReadInt32(row + Row2PhysicalLength);
                var mac = length == 6 ? MacAddress.Format(ReadBytes(row + Row2Physical, 6)) : null;
                if (mac is null)
                {
                    continue;
                }

                // NL_NEIGHBOR_STATE: 0 Unreachable, 1 Incomplete, 2 Probe, 3 Delay, 4 Stale, 5 Reachable, 6 Permanent.
                var state = Marshal.ReadInt32(row + Row2State) switch
                {
                    5 => NeighborState.Reachable,
                    2 or 3 or 4 or 6 => NeighborState.Stale,
                    _ => NeighborState.Unusable,
                };
                entries.Add(new NeighborEntry(ip, mac, state));
            }

            return entries;
        }
        finally
        {
            Native.FreeMibTable(table);
        }
    }

    private static List<NeighborEntry> ReadLegacy(int interfaceIndex)
    {
        var size = 0;
        Native.GetIpNetTable(IntPtr.Zero, ref size, false);
        var buffer = Marshal.AllocHGlobal(Math.Max(size, 4));
        try
        {
            if (Native.GetIpNetTable(buffer, ref size, false) != Native.NO_ERROR)
            {
                return [];
            }

            var count = Marshal.ReadInt32(buffer);
            var entries = new List<NeighborEntry>(count);
            for (var i = 0; i < count; i++)
            {
                var row = buffer + 4 + (i * Row1Size);
                var type = Marshal.ReadInt32(row + 20); // 2 = invalid
                if (Marshal.ReadInt32(row) != interfaceIndex || type == 2 || Marshal.ReadInt32(row + 4) != 6)
                {
                    continue;
                }

                var mac = MacAddress.Format(ReadBytes(row + 8, 6));
                if (mac is not null)
                {
                    entries.Add(new NeighborEntry(new IPAddress(ReadBytes(row + 16, 4)), mac, NeighborState.Unknown));
                }
            }

            return entries;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static byte[] ReadBytes(IntPtr at, int count)
    {
        var bytes = new byte[count];
        Marshal.Copy(at, bytes, 0, count);
        return bytes;
    }
}
