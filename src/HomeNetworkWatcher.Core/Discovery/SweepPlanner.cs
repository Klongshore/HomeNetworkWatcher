using System.Net;
using HomeNetworkWatcher.Core.Net;

namespace HomeNetworkWatcher.Core.Discovery;

public sealed record SweepPlan(IReadOnlyList<IPAddress> Targets, Ipv4Subnet Range, string? Note);

/// <summary>
/// Decides which addresses a scan may check. Only the PC's own subnet, only private (home) address
/// ranges, and never more than about a thousand addresses.
/// </summary>
public static class SweepPlanner
{
    /// <summary>Largest subnet swept in full (/22 = 1,022 addresses). Bigger ones sweep only the PC's own /24.</summary>
    public const int SmallestPrefixSwept = 22;

    public static SweepPlan Plan(NetworkInfo network)
    {
        if (!Ipv4Subnet.IsPrivate(network.LocalIp))
        {
            return new SweepPlan([], network.Subnet,
                $"{network.LocalIp} isn't a private home address, so I won't check other addresses. Only devices your PC has already talked to are listed.");
        }

        var range = network.Subnet;
        string? note = null;
        if (range.PrefixLength < SmallestPrefixSwept)
        {
            range = new Ipv4Subnet(network.LocalIp, 24);
            note = $"Your network ({network.Subnet}) is large, so only {range} is checked.";
        }

        var targets = range.Hosts().Where(ip => !ip.Equals(network.LocalIp)).ToList();
        if (network.GatewayIp is { } gateway && !range.Contains(gateway) && network.Subnet.Contains(gateway))
        {
            targets.Insert(0, gateway);
        }

        return new SweepPlan(targets, range, note);
    }
}
