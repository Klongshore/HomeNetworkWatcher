using HomeNetworkWatcher.Core.Bandwidth;
using HomeNetworkWatcher.Core.Model;
using HomeNetworkWatcher.Core.Storage;
using static HomeNetworkWatcher.Core.Tests.TestData;

namespace HomeNetworkWatcher.Core.Tests.Storage;

[TestClass]
public sealed class JsonStoreTests : IDisposable
{
    private static readonly DateOnly Today = new(2026, 12, 14);

    private readonly TempFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [TestMethod]
    public void NewFolder_StoreCreated_MakesUsageFolder()
    {
        var root = Path.Combine(_folder.Path, "nested");

        var store = new JsonStore(root);

        Assert.IsTrue(Directory.Exists(store.UsageFolder));
    }

    [TestMethod]
    public void Inventory_SavedAndLoaded_RoundTrips()
    {
        var device = new Device
        {
            Mac = PhoneMac,
            IpAddress = "192.168.1.20",
            CustomName = "Sam's phone",
            IsKnown = true,
            Vendor = "Apple",
            Kind = DeviceKind.Phone,
            FirstSeen = At(9),
            LastSeen = At(9, 5),
            IsOnline = true,
            DiscoveredNames = { [NameSource.Mdns] = "Sams-iPhone", [NameSource.Dns] = "sams-iphone" },
        };
        var inventory = new Model.Inventory
        {
            Networks =
            [
                new NetworkProfile
                {
                    Id = $"gw:{GatewayMac}",
                    Name = "Home",
                    Subnet = "192.168.1.0/24",
                    FirstSeen = At(9),
                    LastScan = At(9, 5),
                    BaselineDone = true,
                    Devices = [device],
                    Events = [new DeviceEvent(At(9, 5), DeviceEventKind.NewDevice, PhoneMac, "New device: Sams-iPhone")],
                    History = [new PresencePoint(At(9, 5), 3, 1)],
                },
            ],
        };

        new JsonStore(_folder.Path).SaveInventory(inventory);
        var loaded = new JsonStore(_folder.Path).LoadInventory();

        var network = loaded.Networks.Single();
        Assert.AreEqual($"gw:{GatewayMac}", network.Id);
        Assert.AreEqual(At(9, 5), network.LastScan);
        Assert.IsTrue(network.BaselineDone);
        Assert.AreEqual(inventory.Networks[0].Events[0], network.Events.Single());
        Assert.AreEqual(inventory.Networks[0].History[0], network.History.Single());
        var phone = network.Devices.Single();
        Assert.AreEqual("Sam's phone", phone.CustomName);
        Assert.AreEqual(DeviceKind.Phone, phone.Kind);
        Assert.AreEqual(At(9), phone.FirstSeen);
        Assert.AreEqual("Sams-iPhone", phone.DiscoveredNames[NameSource.Mdns]);
        Assert.AreEqual("sams-iphone", phone.DiscoveredNames[NameSource.Dns]);
        Assert.IsFalse(Directory.EnumerateFiles(_folder.Path, "*.tmp").Any());
    }

    [TestMethod]
    public void NothingSaved_Loaded_ReturnsFreshObjects()
    {
        var store = new JsonStore(_folder.Path);

        Assert.IsEmpty(store.LoadInventory().Networks);
        Assert.AreEqual(5, store.LoadSettings().ScanIntervalMinutes);
        Assert.IsNull(store.LoadUsage(Today));
    }

    [TestMethod]
    public void Settings_SavedAndLoaded_RoundTripsAndNormalizes()
    {
        var store = new JsonStore(_folder.Path);
        store.SaveSettings(new WatcherSettings
        {
            ScanIntervalMinutes = 1,
            OfflineAfterMissedScans = 3,
            AlertWhenUnknownReturns = true,
            AlertsPausedUntil = At(18),
        });

        var loaded = new JsonStore(_folder.Path).LoadSettings();

        Assert.AreEqual(WatcherSettings.MinScanIntervalMinutes, loaded.ScanIntervalMinutes);
        Assert.AreEqual(3, loaded.OfflineAfterMissedScans);
        Assert.IsTrue(loaded.AlertWhenUnknownReturns);
        Assert.AreEqual(At(18), loaded.AlertsPausedUntil);
    }

    [TestMethod]
    public void Usage_SavedAndLoaded_RoundTrips()
    {
        var store = new JsonStore(_folder.Path);
        var usage = new DailyUsage { Day = Today, Apps = { ["chrome"] = new AppDay { Name = "Google Chrome", Path = "/opt/chrome", Sent = 10, Received = 2048 } } };

        store.SaveUsage(usage);
        var loaded = store.LoadUsage(Today)!;

        Assert.AreEqual(Today, loaded.Day);
        var chrome = loaded.Apps["chrome"];
        Assert.AreEqual("Google Chrome", chrome.Name);
        Assert.AreEqual(10, chrome.Sent);
        Assert.AreEqual(2048, chrome.Received);
        Assert.IsTrue(File.Exists(Path.Combine(store.UsageFolder, "2026-12-14.json")));
    }

    [TestMethod]
    public void DamagedInventoryFile_Loaded_IsMovedAsideAndFreshInventoryReturned()
    {
        var file = Path.Combine(_folder.Path, "inventory.json");
        File.WriteAllText(file, "{ \"Networks\": [ {\"Id\": ");
        var store = new JsonStore(_folder.Path);

        var inventory = store.LoadInventory();

        Assert.IsEmpty(inventory.Networks);
        Assert.IsFalse(File.Exists(file));
        Assert.AreEqual("{ \"Networks\": [ {\"Id\": ", File.ReadAllText(file + ".damaged"));
    }

    [TestMethod]
    public void DamagedSettingsFile_Loaded_ReturnsDefaults()
    {
        File.WriteAllText(Path.Combine(_folder.Path, "settings.json"), "not json");

        var settings = new JsonStore(_folder.Path).LoadSettings();

        Assert.AreEqual(5, settings.ScanIntervalMinutes);
        Assert.IsTrue(File.Exists(Path.Combine(_folder.Path, "settings.json.damaged")));
    }

    [TestMethod]
    public void UsageFilesOlderThanSixtyDays_UsageSaved_AreDeleted()
    {
        var store = new JsonStore(_folder.Path);
        var tooOld = Path.Combine(store.UsageFolder, "2026-10-14.json");
        var oldestKept = Path.Combine(store.UsageFolder, "2026-10-15.json");
        var notUsage = Path.Combine(store.UsageFolder, "notes.json");
        foreach (var file in new[] { tooOld, oldestKept, notUsage })
        {
            File.WriteAllText(file, "{}");
        }

        store.SaveUsage(new DailyUsage { Day = Today });

        Assert.IsFalse(File.Exists(tooOld));
        Assert.IsTrue(File.Exists(oldestKept));
        Assert.IsTrue(File.Exists(notUsage));
    }
}
