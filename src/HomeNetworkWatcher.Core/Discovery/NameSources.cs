using System.Collections.Concurrent;
using System.Net;
using HomeNetworkWatcher.Core.Model;

namespace HomeNetworkWatcher.Core.Discovery;

/// <summary>Asks each host in turn, a few at a time.</summary>
public abstract class PerHostNameSource : INameSource
{
    private readonly int _parallel;

    protected PerHostNameSource(int parallel = 8) => _parallel = parallel;

    public abstract NameSource Source { get; }

    public async Task<IReadOnlyDictionary<string, NameHint>> ResolveAsync(
        IReadOnlyList<IPAddress> hosts, NetworkInfo network, CancellationToken cancellationToken)
    {
        var results = new ConcurrentDictionary<string, NameHint>();
        await Parallel.ForEachAsync(
            hosts,
            new ParallelOptions { MaxDegreeOfParallelism = _parallel, CancellationToken = cancellationToken },
            async (host, ct) =>
            {
                try
                {
                    if (await AskAsync(host, network, ct).ConfigureAwait(false) is { } hint)
                    {
                        results[host.ToString()] = hint;
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // No answer from this host.
                }
            }).ConfigureAwait(false);
        return results;
    }

    protected abstract Task<NameHint?> AskAsync(IPAddress host, NetworkInfo network, CancellationToken cancellationToken);
}

/// <summary>Asks the router's DNS for the name it has on record (usually the device's DHCP host name).</summary>
public sealed class ReverseDnsNameSource(IReverseDns dns) : PerHostNameSource
{
    public override NameSource Source => NameSource.Dns;

    protected override async Task<NameHint?> AskAsync(IPAddress host, NetworkInfo network, CancellationToken cancellationToken) =>
        await dns.LookupAsync(host, TimeSpan.FromSeconds(2), cancellationToken).ConfigureAwait(false) is { } name ? new NameHint(name) : null;
}

/// <summary>Asks the device itself over Bonjour / mDNS (port 5353). Apple devices, printers and many others answer.</summary>
public sealed class MdnsNameSource(IUdpExchange udp) : PerHostNameSource
{
    public override NameSource Source => NameSource.Mdns;

    protected override async Task<NameHint?> AskAsync(IPAddress host, NetworkInfo network, CancellationToken cancellationToken)
    {
        var id = (ushort)Random.Shared.Next(1, ushort.MaxValue);
        var reply = await udp.RequestAsync(network.LocalIp, new IPEndPoint(host, 5353), DnsCodec.BuildPtrQuery(host, id), TimeSpan.FromSeconds(1.5), cancellationToken).ConfigureAwait(false);
        return reply is not null && DnsCodec.ParsePtrAnswer(reply, host) is { } name ? new NameHint(name) : null;
    }
}

/// <summary>Asks Windows PCs and file servers for their computer name (NetBIOS, UDP 137).</summary>
public sealed class NetBiosNameSource(IUdpExchange udp) : PerHostNameSource
{
    public override NameSource Source => NameSource.NetBios;

    protected override async Task<NameHint?> AskAsync(IPAddress host, NetworkInfo network, CancellationToken cancellationToken)
    {
        var id = (ushort)Random.Shared.Next(1, ushort.MaxValue);
        var reply = await udp.RequestAsync(network.LocalIp, new IPEndPoint(host, 137), NetBiosCodec.BuildNodeStatusRequest(id), TimeSpan.FromSeconds(1.5), cancellationToken).ConfigureAwait(false);
        return reply is not null && NetBiosCodec.ParseComputerName(reply) is { } name ? new NameHint(name) : null;
    }
}

/// <summary>
/// One UPnP search on the local network, then a read of each answering device's description file
/// (TVs, streamers, speakers, printers, game consoles and routers usually answer).
/// </summary>
public sealed class UpnpNameSource(IUdpExchange udp, IHttpFetcher http) : INameSource
{
    private readonly ConcurrentDictionary<string, NameHint?> _descriptions = new();

    public NameSource Source => NameSource.Upnp;

    public async Task<IReadOnlyDictionary<string, NameHint>> ResolveAsync(
        IReadOnlyList<IPAddress> hosts, NetworkInfo network, CancellationToken cancellationToken)
    {
        var wanted = hosts.Select(h => h.ToString()).ToHashSet();
        var replies = await udp.MulticastAsync(
            network.LocalIp,
            new IPEndPoint(IPAddress.Parse(SsdpCodec.MulticastAddress), SsdpCodec.Port),
            SsdpCodec.BuildSearch(),
            TimeSpan.FromSeconds(3),
            cancellationToken).ConfigureAwait(false);

        var locations = new Dictionary<string, Uri>();
        foreach (var (from, data) in replies)
        {
            var ip = from.ToString();
            if (!wanted.Contains(ip) || locations.ContainsKey(ip) || SsdpCodec.ParseResponse(data) is not { } headers)
            {
                continue;
            }

            // Only follow a description link that points back at the device that answered.
            if (headers.TryGetValue("location", out var location)
                && Uri.TryCreate(location, UriKind.Absolute, out var uri)
                && uri.Scheme is "http" or "https"
                && IPAddress.TryParse(uri.Host, out var hostIp)
                && hostIp.Equals(from))
            {
                locations[ip] = uri;
            }
        }

        var results = new ConcurrentDictionary<string, NameHint>();
        await Parallel.ForEachAsync(
            locations,
            new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = cancellationToken },
            async (pair, ct) =>
            {
                var key = pair.Value.ToString();
                if (!_descriptions.TryGetValue(key, out var hint))
                {
                    var xml = await http.GetSmallTextAsync(pair.Value, 64 * 1024, TimeSpan.FromSeconds(3), ct).ConfigureAwait(false);
                    hint = xml is null ? null : SsdpCodec.ParseDescription(xml);
                    _descriptions[key] = hint;
                }

                if (hint is not null)
                {
                    results[pair.Key] = hint;
                }
            }).ConfigureAwait(false);
        return results;
    }
}
