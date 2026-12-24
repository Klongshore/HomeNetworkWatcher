using System.Net;
using HomeNetworkWatcher.Core.Model;
using HomeNetworkWatcher.Core.Net;

namespace HomeNetworkWatcher.Core.Discovery;

/// <summary>The PC's own connection: the adapter that carries the default route.</summary>
public sealed record NetworkInfo(
    string InterfaceName,
    int InterfaceIndex,
    IPAddress LocalIp,
    int PrefixLength,
    string? LocalMac,
    IPAddress? GatewayIp)
{
    public Ipv4Subnet Subnet => new(LocalIp, PrefixLength);
}

public interface INetworkInfoProvider
{
    /// <summary>The current connection, or null when the PC isn't on a network.</summary>
    NetworkInfo? GetCurrent();
}

public interface IPinger
{
    Task<bool> PingAsync(IPAddress address, TimeSpan timeout, CancellationToken cancellationToken);
}

public enum NeighborState
{
    /// <summary>The table doesn't say (older Windows API).</summary>
    Unknown,

    /// <summary>The device answered an ARP request in the last few seconds.</summary>
    Reachable,

    /// <summary>An old entry that hasn't been confirmed recently.</summary>
    Stale,

    /// <summary>Unreachable, incomplete or otherwise not usable.</summary>
    Unusable,
}

public sealed record NeighborEntry(IPAddress Ip, string Mac, NeighborState State);

/// <summary>The PC's ARP (neighbor) table: which hardware address answered for which IP address.</summary>
public interface INeighborTable
{
    IReadOnlyList<NeighborEntry> Read(int interfaceIndex);
}

/// <summary>A name, and sometimes a model, a device gave about itself.</summary>
public sealed record NameHint(string? Name, string? Model = null, string? Manufacturer = null);

/// <summary>One way of asking devices their names (mDNS, NetBIOS, DNS, UPnP).</summary>
public interface INameSource
{
    NameSource Source { get; }

    /// <summary>Returns hints keyed by IP address text, for the hosts that answered.</summary>
    Task<IReadOnlyDictionary<string, NameHint>> ResolveAsync(
        IReadOnlyList<IPAddress> hosts, NetworkInfo network, CancellationToken cancellationToken);
}

/// <summary>Sends small UDP queries on the local network.</summary>
public interface IUdpExchange
{
    /// <summary>Sends one datagram and returns the first reply from that address, or null on timeout.</summary>
    Task<byte[]?> RequestAsync(IPAddress localIp, IPEndPoint remote, byte[] payload, TimeSpan timeout, CancellationToken cancellationToken);

    /// <summary>Sends one datagram to a multicast group and collects every reply for a while.</summary>
    Task<IReadOnlyList<(IPAddress From, byte[] Data)>> MulticastAsync(
        IPAddress localIp, IPEndPoint group, byte[] payload, TimeSpan listenFor, CancellationToken cancellationToken);
}

public interface IReverseDns
{
    Task<string?> LookupAsync(IPAddress address, TimeSpan timeout, CancellationToken cancellationToken);
}

public interface IHttpFetcher
{
    /// <summary>Fetches a small text document from a device on the local network; null on any failure.</summary>
    Task<string?> GetSmallTextAsync(Uri uri, int maxBytes, TimeSpan timeout, CancellationToken cancellationToken);
}

public sealed record ScanObservation(
    string Mac,
    string Ip,
    bool AnsweredPing,
    IReadOnlyDictionary<NameSource, string> Names,
    string? Model,
    string? Manufacturer);

public sealed record ScanResult(
    NetworkInfo? Network,
    DateTimeOffset StartedAt,
    DateTimeOffset FinishedAt,
    IReadOnlyList<ScanObservation> Devices,
    int AddressesChecked,
    string? Note);

public sealed record ScanProgress(int Done, int Total);
