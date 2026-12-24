using System.Net;
using HomeNetworkWatcher.Core.Discovery;
using HomeNetworkWatcher.Core.Model;
using HomeNetworkWatcher.Core.Storage;
using Moq;

[assembly: Parallelize(Scope = ExecutionScope.MethodLevel)]

namespace HomeNetworkWatcher.Core.Tests;

/// <summary>A clock the test moves by hand.</summary>
internal sealed class FakeClock(DateTimeOffset now) : IClock
{
    public DateTimeOffset Now { get; set; } = now;

    public void Advance(TimeSpan by) => Now += by;
}

/// <summary>Reports progress on the calling thread, unlike <see cref="Progress{T}"/>.</summary>
internal sealed class RecordingProgress<T> : IProgress<T>
{
    private readonly List<T> _reports = [];

    public IReadOnlyList<T> Reports
    {
        get
        {
            lock (_reports)
            {
                return _reports.ToList();
            }
        }
    }

    public void Report(T value)
    {
        lock (_reports)
        {
            _reports.Add(value);
        }
    }
}

/// <summary>A folder under the temp path that is deleted when the test ends.</summary>
internal sealed class TempFolder : IDisposable
{
    public TempFolder()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "hnw-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}

internal static class TestData
{
    public static readonly TimeSpan Eastern = TimeSpan.FromHours(-5);

    public const string PcMac = "3c:2e:f9:00:00:10";
    public const string GatewayMac = "a0:b5:3c:00:00:01";
    public const string PhoneMac = "3c:2e:f9:00:00:20";
    public const string TvMac = "b0:a7:37:00:00:30";
    public const string RandomizedMac = "da:a1:19:00:00:40";

    /// <summary>2026-12-14 at the given Eastern time.</summary>
    public static DateTimeOffset At(int hour, int minute = 0, int second = 0) =>
        new(2026, 12, 14, hour, minute, second, Eastern);

    public static NetworkInfo HomeNetwork(
        string localIp = "192.168.1.10",
        int prefixLength = 24,
        string? localMac = PcMac,
        string? gatewayIp = "192.168.1.1") =>
        new("Wi-Fi", 7, IPAddress.Parse(localIp), prefixLength, localMac, gatewayIp is null ? null : IPAddress.Parse(gatewayIp));

    public static ScanObservation Seen(string mac, string ip, params (NameSource Source, string Name)[] names) =>
        new(mac, ip, true, names.ToDictionary(n => n.Source, n => n.Name), null, null);

    public static ScanResult Scan(NetworkInfo network, DateTimeOffset at, params ScanObservation[] devices) =>
        new(network, at, at, devices, 253, null);

    /// <summary>The PC, the router and a phone, as a scan of <see cref="HomeNetwork"/> finds them.</summary>
    public static ScanObservation[] UsualDevices() =>
    [
        Seen(GatewayMac, "192.168.1.1"),
        Seen(PcMac, "192.168.1.10"),
        Seen(PhoneMac, "192.168.1.20", (NameSource.Mdns, "Sams-iPhone")),
    ];

    public static Mock<INameSource> NameSourceReturning(NameSource source, params (string Ip, NameHint Hint)[] hints)
    {
        var mock = new Mock<INameSource>();
        mock.SetupGet(s => s.Source).Returns(source);
        mock.Setup(s => s.ResolveAsync(It.IsAny<IReadOnlyList<IPAddress>>(), It.IsAny<NetworkInfo>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyDictionary<string, NameHint>)hints.ToDictionary(h => h.Ip, h => h.Hint));
        return mock;
    }
}
