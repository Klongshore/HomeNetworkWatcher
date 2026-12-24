using HomeNetworkWatcher.App.Windows;
using HomeNetworkWatcher.Core.Bandwidth;
using HomeNetworkWatcher.Core.Discovery;
using HomeNetworkWatcher.Core.Inventory;
using HomeNetworkWatcher.Core.Storage;
using HomeNetworkWatcher.Core.Vendors;

namespace HomeNetworkWatcher.App.Ui;

/// <summary>Wires the Windows pieces to the core logic.</summary>
internal sealed class AppServices : IDisposable
{
    private readonly SystemHttpFetcher _http;

    private AppServices(NetworkWatcher watcher, BandwidthTracker bandwidth, JsonStore store, SystemHttpFetcher http)
    {
        Watcher = watcher;
        Bandwidth = bandwidth;
        Store = store;
        _http = http;
    }

    public NetworkWatcher Watcher { get; }
    public BandwidthTracker Bandwidth { get; }
    public JsonStore Store { get; }
    public bool IsAdministrator { get; } = WindowsSystem.IsAdministrator();

    public static AppServices Create()
    {
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HomeNetworkWatcher");
        var store = new JsonStore(root);
        var clock = new SystemClock();
        var udp = new SystemUdpExchange();
        var http = new SystemHttpFetcher();
        INameSource[] names =
        [
            new UpnpNameSource(udp, http),
            new MdnsNameSource(udp),
            new NetBiosNameSource(udp),
            new ReverseDnsNameSource(new SystemReverseDns()),
        ];
        var scanner = new DeviceScanner(new WindowsNetworkInfo(), new SystemPinger(), new WindowsNeighborTable(), names, clock);
        var watcher = new NetworkWatcher(scanner, new InventoryUpdater(OuiDatabase.LoadBundled()), store, clock);

        var traffic = new EtwTrafficSource();
        traffic.Start();
        var bandwidth = new BandwidthTracker(traffic, new WindowsAdapterCounters(), new WindowsConnectionCounter(), new WindowsProcessNamer(), clock, store);
        return new AppServices(watcher, bandwidth, store, http);
    }

    public void Dispose()
    {
        Bandwidth.Dispose();
        _http.Dispose();
    }
}
