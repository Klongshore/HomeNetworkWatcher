using HomeNetworkWatcher.Core.Discovery;
using HomeNetworkWatcher.Core.Model;
using HomeNetworkWatcher.Core.Storage;

namespace HomeNetworkWatcher.Core.Inventory;

public sealed record ScanReport(ScanResult Scan, UpdateOutcome? Outcome, IReadOnlyList<Alert> Alerts);

/// <summary>
/// Runs one scan at a time, folds it into the saved device list, saves it and says what to alert about.
/// The device list is only changed on the caller's thread through <see cref="Edit"/> or inside a scan.
/// </summary>
public sealed class NetworkWatcher
{
    private readonly DeviceScanner _scanner;
    private readonly InventoryUpdater _updater;
    private readonly JsonStore _store;
    private readonly IClock _clock;
    private readonly SemaphoreSlim _oneAtATime = new(1, 1);
    private readonly object _lock = new();

    public NetworkWatcher(DeviceScanner scanner, InventoryUpdater updater, JsonStore store, IClock clock)
    {
        _scanner = scanner;
        _updater = updater;
        _store = store;
        _clock = clock;
        Inventory = store.LoadInventory();
        Settings = store.LoadSettings();
        _scanner.Options.LookUpNames = Settings.LookUpNames;
    }

    public Model.Inventory Inventory { get; }
    public WatcherSettings Settings { get; private set; }

    /// <summary>The network of the latest scan.</summary>
    public string? CurrentNetworkId { get; private set; }

    public bool IsScanning => _oneAtATime.CurrentCount == 0;

    public NetworkProfile? CurrentNetwork
    {
        get
        {
            lock (_lock)
            {
                return CurrentNetworkId is { } id ? Inventory.Find(id) : Inventory.Networks.OrderByDescending(n => n.LastScan).FirstOrDefault();
            }
        }
    }

    /// <summary>Scans now; returns null without scanning if a scan is already running.</summary>
    public async Task<ScanReport?> ScanAsync(IProgress<ScanProgress>? progress, CancellationToken cancellationToken)
    {
        if (!await _oneAtATime.WaitAsync(0, cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        try
        {
            var scan = await _scanner.ScanAsync(progress, cancellationToken).ConfigureAwait(false);
            if (scan.Network is null)
            {
                return new ScanReport(scan, null, []);
            }

            UpdateOutcome outcome;
            lock (_lock)
            {
                outcome = _updater.Apply(Inventory, scan, Settings);
                CurrentNetworkId = outcome.Network.Id;
                _store.SaveInventory(Inventory);
            }

            return new ScanReport(scan, outcome, AlertPolicy.Decide(outcome, Settings, _clock.Now));
        }
        finally
        {
            _oneAtATime.Release();
        }
    }

    /// <summary>Changes a device (rename, mark known, notes) and saves.</summary>
    public void Edit(string networkId, string mac, Action<Device> change)
    {
        lock (_lock)
        {
            if (Inventory.Find(networkId)?.Find(mac) is { } device)
            {
                change(device);
                device.Kind = DeviceClassifier.Classify(device);
                _store.SaveInventory(Inventory);
            }
        }
    }

    public void EditNetwork(string networkId, Action<NetworkProfile> change)
    {
        lock (_lock)
        {
            if (Inventory.Find(networkId) is { } network)
            {
                change(network);
                _store.SaveInventory(Inventory);
            }
        }
    }

    /// <summary>Removes a device from the list. If it's still there, the next scan finds it as new.</summary>
    public void Forget(string networkId, string mac) =>
        EditNetwork(networkId, n => n.Devices.RemoveAll(d => string.Equals(d.Mac, mac, StringComparison.OrdinalIgnoreCase)));

    public void UpdateSettings(WatcherSettings settings)
    {
        Settings = settings.Normalized();
        _scanner.Options.LookUpNames = Settings.LookUpNames;
        _store.SaveSettings(Settings);
    }

    /// <summary>Runs <paramref name="read"/> while no scan is changing the list.</summary>
    public T Read<T>(Func<Model.Inventory, T> read)
    {
        lock (_lock)
        {
            return read(Inventory);
        }
    }
}
