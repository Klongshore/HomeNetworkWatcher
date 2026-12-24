using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using HomeNetworkWatcher.Core.Model;
using HomeNetworkWatcher.Core.Net;
using HomeNetworkWatcher.Core.Storage;

namespace HomeNetworkWatcher.Core.Discovery;

public sealed class ScanOptions
{
    /// <summary>Most checks in flight at once.</summary>
    public int MaxConcurrent { get; init; } = 16;

    /// <summary>Most new checks started per second; 0 means no limit (tests only).</summary>
    public int MaxPerSecond { get; init; } = 40;

    public TimeSpan PingTimeout { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>How long names found for a device are reused before asking it again.</summary>
    public TimeSpan NameRefresh { get; init; } = TimeSpan.FromHours(1);

    public bool LookUpNames { get; set; } = true;

    /// <summary>How often the ARP table is read while a sweep is running.</summary>
    public TimeSpan NeighborReadInterval { get; init; } = TimeSpan.FromSeconds(4);
}

/// <summary>
/// Finds the devices on the PC's own network. It pings each address of the subnet at a gentle pace (which
/// also makes Windows ask for each address's hardware address with ARP), then reads the ARP table and asks
/// the devices that answered for their names. No ports are scanned.
/// </summary>
public sealed class DeviceScanner
{
    private readonly INetworkInfoProvider _networkInfo;
    private readonly IPinger _pinger;
    private readonly INeighborTable _neighbors;
    private readonly IReadOnlyList<INameSource> _nameSources;
    private readonly IClock _clock;
    private readonly ScanOptions _options;
    private readonly ConcurrentDictionary<string, CachedNames> _nameCache = new();

    public DeviceScanner(
        INetworkInfoProvider networkInfo,
        IPinger pinger,
        INeighborTable neighbors,
        IEnumerable<INameSource> nameSources,
        IClock clock,
        ScanOptions? options = null)
    {
        _networkInfo = networkInfo;
        _pinger = pinger;
        _neighbors = neighbors;
        _nameSources = nameSources.ToList();
        _clock = clock;
        _options = options ?? new ScanOptions();
    }

    public ScanOptions Options => _options;

    public async Task<ScanResult> ScanAsync(IProgress<ScanProgress>? progress, CancellationToken cancellationToken)
    {
        var started = _clock.Now;
        var network = _networkInfo.GetCurrent();
        if (network is null)
        {
            return new ScanResult(null, started, _clock.Now, [], 0, "Your PC isn't connected to a network.");
        }

        var plan = SweepPlanner.Plan(network);
        var subnet = network.Subnet;

        // ARP entries only stay "reachable" for 15–45 seconds, so on a long sweep the table is also read
        // part-way through, to catch devices that answered early but ignore pings.
        var earlyReachable = new ConcurrentDictionary<string, string>();
        using var sweepDone = new CancellationTokenSource();
        var watcher = plan.Targets.Count > 0 ? WatchNeighborsAsync(network, earlyReachable, sweepDone.Token) : Task.CompletedTask;
        HashSet<string> answered;
        try
        {
            answered = await SweepAsync(plan.Targets, progress, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            await sweepDone.CancelAsync().ConfigureAwait(false);
            await watcher.ConfigureAwait(false);
        }

        var byIp = new Dictionary<string, (string Mac, bool Pinged)>();
        foreach (var (ip, mac) in earlyReachable)
        {
            byIp[ip] = (mac, answered.Contains(ip));
        }

        foreach (var entry in _neighbors.Read(network.InterfaceIndex))
        {
            if (!subnet.Contains(entry.Ip) || !MacAddress.IsUsableUnicast(entry.Mac) || entry.Ip.Equals(network.LocalIp))
            {
                continue;
            }

            var ip = entry.Ip.ToString();
            var pinged = answered.Contains(ip);
            var online = pinged || entry.State is NeighborState.Reachable or NeighborState.Unknown;
            if (online)
            {
                byIp[ip] = (entry.Mac, pinged);
            }
        }

        if (network.LocalMac is { } localMac && MacAddress.IsUsableUnicast(localMac))
        {
            byIp[network.LocalIp.ToString()] = (localMac, true);
        }

        var names = _options.LookUpNames
            ? await ResolveNamesAsync(network, byIp, cancellationToken).ConfigureAwait(false)
            : new Dictionary<string, CachedNames>();

        var devices = byIp
            .GroupBy(p => p.Value.Mac)
            .Select(g => g.OrderByDescending(p => p.Value.Pinged).First())
            .Select(p =>
            {
                names.TryGetValue(p.Key, out var found);
                return new ScanObservation(
                    p.Value.Mac,
                    p.Key,
                    p.Value.Pinged,
                    found?.Names ?? new Dictionary<NameSource, string>(),
                    found?.Model,
                    found?.Manufacturer);
            })
            .OrderBy(o => Ipv4Subnet.ToUInt(IPAddress.Parse(o.Ip)))
            .ToList();

        return new ScanResult(network, started, _clock.Now, devices, plan.Targets.Count, plan.Note);
    }

    private async Task WatchNeighborsAsync(NetworkInfo network, ConcurrentDictionary<string, string> found, CancellationToken stop)
    {
        try
        {
            while (true)
            {
                await Task.Delay(_options.NeighborReadInterval, stop).ConfigureAwait(false);
                foreach (var entry in _neighbors.Read(network.InterfaceIndex))
                {
                    if (entry.State == NeighborState.Reachable
                        && network.Subnet.Contains(entry.Ip)
                        && !entry.Ip.Equals(network.LocalIp)
                        && MacAddress.IsUsableUnicast(entry.Mac))
                    {
                        found[entry.Ip.ToString()] = entry.Mac;
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            // The sweep finished.
        }
    }

    private async Task<HashSet<string>> SweepAsync(
        IReadOnlyList<IPAddress> targets, IProgress<ScanProgress>? progress, CancellationToken cancellationToken)
    {
        var answered = new ConcurrentDictionary<string, bool>();
        if (targets.Count == 0)
        {
            return [];
        }

        using var gate = new SemaphoreSlim(Math.Max(1, _options.MaxConcurrent));
        var pacer = new Pacer(_options.MaxPerSecond);
        var done = 0;
        var tasks = new List<Task>(targets.Count);
        foreach (var target in targets)
        {
            await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            await pacer.WaitTurnAsync(cancellationToken).ConfigureAwait(false);
            tasks.Add(Task.Run(async () =>
            {
                try
                {
                    if (await _pinger.PingAsync(target, _options.PingTimeout, cancellationToken).ConfigureAwait(false))
                    {
                        answered[target.ToString()] = true;
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // A failed ping is just "no answer".
                }
                finally
                {
                    gate.Release();
                    progress?.Report(new ScanProgress(Interlocked.Increment(ref done), targets.Count));
                }
            }, cancellationToken));
        }

        await Task.WhenAll(tasks).ConfigureAwait(false);
        return answered.Keys.ToHashSet();
    }

    private async Task<Dictionary<string, CachedNames>> ResolveNamesAsync(
        NetworkInfo network, Dictionary<string, (string Mac, bool Pinged)> hosts, CancellationToken cancellationToken)
    {
        var now = _clock.Now;
        var result = new Dictionary<string, CachedNames>();
        var toAsk = new List<IPAddress>();
        foreach (var (ip, info) in hosts)
        {
            var key = $"{ip}|{info.Mac}";
            if (_nameCache.TryGetValue(key, out var cached) && now - cached.At < _options.NameRefresh)
            {
                result[ip] = cached;
            }
            else
            {
                toAsk.Add(IPAddress.Parse(ip));
            }
        }

        if (toAsk.Count == 0)
        {
            return result;
        }

        var lookups = _nameSources.Select(async source =>
        {
            try
            {
                return (source.Source, Hints: await source.ResolveAsync(toAsk, network, cancellationToken).ConfigureAwait(false));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return (source.Source, Hints: (IReadOnlyDictionary<string, NameHint>)new Dictionary<string, NameHint>());
            }
        });

        var answers = await Task.WhenAll(lookups).ConfigureAwait(false);
        foreach (var ip in toAsk.Select(a => a.ToString()))
        {
            var names = new Dictionary<NameSource, string>();
            string? model = null;
            string? manufacturer = null;
            foreach (var (source, hints) in answers)
            {
                if (!hints.TryGetValue(ip, out var hint))
                {
                    continue;
                }

                if (NameCleaner.Clean(hint.Name, source) is { } name)
                {
                    names[source] = name;
                }

                model ??= NameCleaner.Clean(hint.Model, NameSource.Upnp);
                manufacturer ??= NameCleaner.Clean(hint.Manufacturer, NameSource.Upnp);
            }

            var entry = new CachedNames(now, names, model, manufacturer);
            _nameCache[$"{ip}|{hosts[ip].Mac}"] = entry;
            result[ip] = entry;
        }

        return result;
    }

    private sealed record CachedNames(
        DateTimeOffset At, IReadOnlyDictionary<NameSource, string> Names, string? Model, string? Manufacturer);

    /// <summary>Spaces out the start of each check so no more than N start per second.</summary>
    private sealed class Pacer(int perSecond)
    {
        private readonly Stopwatch _watch = Stopwatch.StartNew();
        private long _count;

        public Task WaitTurnAsync(CancellationToken cancellationToken)
        {
            if (perSecond <= 0)
            {
                return Task.CompletedTask;
            }

            var due = TimeSpan.FromSeconds((double)_count++ / perSecond);
            var wait = due - _watch.Elapsed;
            return wait > TimeSpan.Zero ? Task.Delay(wait, cancellationToken) : Task.CompletedTask;
        }
    }
}
