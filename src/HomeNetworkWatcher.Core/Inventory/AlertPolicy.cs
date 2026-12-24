using HomeNetworkWatcher.Core.Model;

namespace HomeNetworkWatcher.Core.Inventory;

/// <summary>A notification to show. <see cref="Mac"/> says which device to open when it's clicked.</summary>
public sealed record Alert(string Title, string Text, string? Mac);

/// <summary>Decides which changes deserve a pop-up notification.</summary>
public static class AlertPolicy
{
    /// <summary>More new devices than this at once are summed up in one notification.</summary>
    public const int MaxSeparateAlerts = 3;

    public static IReadOnlyList<Alert> Decide(UpdateOutcome outcome, WatcherSettings settings, DateTimeOffset now)
    {
        if (settings.AlertsPausedUntil is { } until && until > now)
        {
            return [];
        }

        var alerts = new List<Alert>();
        if (outcome.WasFirstScan)
        {
            if (settings.AlertOnNewDevice && outcome.Network.Devices.Count > 0)
            {
                alerts.Add(new Alert(
                    "Network watcher is ready",
                    $"I found {outcome.Network.Devices.Count} devices on {outcome.Network.Name}. Mark the ones you recognize as known, and I'll tell you when a new one joins.",
                    null));
            }

            return alerts;
        }

        if (settings.AlertOnNewDevice)
        {
            var fresh = outcome.NewDevices;
            if (fresh.Count > MaxSeparateAlerts)
            {
                alerts.Add(new Alert(
                    $"{fresh.Count} new devices joined your network",
                    string.Join(", ", fresh.Take(5).Select(d => d.DisplayName)) + (fresh.Count > 5 ? " and more" : ""),
                    null));
            }
            else
            {
                alerts.AddRange(fresh.Select(d => new Alert("New device on your network", Describe(d), d.Mac)));
            }
        }

        if (settings.AlertWhenUnknownReturns)
        {
            alerts.AddRange(outcome.ReturnedDevices
                .Where(d => !d.IsKnown)
                .Select(d => new Alert("Unknown device is back online", Describe(d), d.Mac)));
        }

        return alerts;
    }

    private static string Describe(Device device)
    {
        var parts = new List<string> { device.DisplayName };
        if (device.Vendor is not null && !device.DisplayName.Contains(device.Vendor, StringComparison.OrdinalIgnoreCase))
        {
            parts.Add(device.Vendor);
        }
        else if (device.IsRandomizedMac && device.Vendor is null && !device.DisplayName.Contains("private address", StringComparison.OrdinalIgnoreCase))
        {
            parts.Add("private address");
        }

        if (device.IpAddress is not null)
        {
            parts.Add(device.IpAddress);
        }

        return string.Join(" · ", parts);
    }
}
