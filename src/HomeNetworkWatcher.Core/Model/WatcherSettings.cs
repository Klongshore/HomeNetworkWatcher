namespace HomeNetworkWatcher.Core.Model;

public sealed class WatcherSettings
{
    public const int MinScanIntervalMinutes = 2;

    public int ScanIntervalMinutes { get; set; } = 5;

    /// <summary>A device counts as offline after this many scans in a row miss it (phones doze on Wi-Fi).</summary>
    public int OfflineAfterMissedScans { get; set; } = 2;

    public bool AlertOnNewDevice { get; set; } = true;

    /// <summary>Also alert each time a device you haven't marked as known comes back online.</summary>
    public bool AlertWhenUnknownReturns { get; set; }

    public bool LookUpNames { get; set; } = true;
    public bool StartWithWindows { get; set; }
    public bool StartMinimized { get; set; }
    public DateTimeOffset? AlertsPausedUntil { get; set; }

    public WatcherSettings Normalized()
    {
        ScanIntervalMinutes = Math.Clamp(ScanIntervalMinutes, MinScanIntervalMinutes, 24 * 60);
        OfflineAfterMissedScans = Math.Clamp(OfflineAfterMissedScans, 1, 20);
        return this;
    }
}
