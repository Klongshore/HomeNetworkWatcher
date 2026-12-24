namespace HomeNetworkWatcher.Core.Bandwidth;

public enum TrafficMode
{
    /// <summary>Bytes per app are measured (Windows' kernel network events; needs administrator).</summary>
    PerApp,

    /// <summary>Only the PC's total and each app's open connections are known.</summary>
    TotalsOnly,
}

/// <summary>Bytes one process sent and received since the last <see cref="ITrafficSource.Drain"/>.</summary>
public readonly record struct ProcessBytes(int ProcessId, long Sent, long Received);

/// <summary>Counts network bytes per process.</summary>
public interface ITrafficSource : IDisposable
{
    TrafficMode Mode { get; }

    /// <summary>Why per-app numbers aren't available, when they aren't.</summary>
    string? Problem { get; }

    void Start();

    /// <summary>Returns what was counted since the last call, and starts counting afresh.</summary>
    IReadOnlyList<ProcessBytes> Drain();
}

/// <summary>Total bytes through the PC's network adapters since they started.</summary>
public interface IAdapterCounters
{
    (long Sent, long Received) ReadTotals();
}

/// <summary>Open TCP connections and UDP endpoints, counted per process.</summary>
public interface IConnectionCounter
{
    IReadOnlyDictionary<int, int> CountByProcess();
}

/// <summary>An app as shown in the list. <see cref="Key"/> groups processes of the same program.</summary>
public sealed record AppIdentity(string Key, string Name, string? Path);

public interface IProcessNamer
{
    AppIdentity Identify(int processId);
}
