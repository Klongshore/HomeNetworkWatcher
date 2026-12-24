using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using HomeNetworkWatcher.Core.Bandwidth;
using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.Session;

namespace HomeNetworkWatcher.App.Windows;

/// <summary>
/// Counts bytes per process from Windows' own kernel network events (the Microsoft-Windows-Kernel-Network
/// ETW provider), the same source Resource Monitor uses. Needs administrator; without it the source
/// reports <see cref="TrafficMode.TotalsOnly"/>.
/// </summary>
internal sealed class EtwTrafficSource : ITrafficSource
{
    private const string SessionName = "HomeNetworkWatcher-Network";
    private static readonly Guid KernelNetwork = new("7DD42A49-5329-4832-8DFD-43D979153A88");
    private const ulong KeywordIpv4 = 0x10;
    private const ulong KeywordIpv6 = 0x20;

    private ConcurrentDictionary<int, Counter> _counts = new();
    private TraceEventSession? _session;
    private Thread? _thread;

    public TrafficMode Mode { get; private set; } = TrafficMode.TotalsOnly;
    public string? Problem { get; private set; }

    public void Start()
    {
        if (TraceEventSession.IsElevated() != true)
        {
            Problem = "Per-app numbers need administrator rights. Without them you see the PC's total speed and each app's open connections.";
            return;
        }

        try
        {
            _session = new TraceEventSession(SessionName) { StopOnDispose = true };
            _session.EnableProvider(KernelNetwork, TraceEventLevel.Informational, KeywordIpv4 | KeywordIpv6);
            _session.Source.AllEvents += OnEvent;
            _thread = new Thread(() =>
            {
                try
                {
                    _session.Source.Process();
                }
                catch (Exception ex)
                {
                    Mode = TrafficMode.TotalsOnly;
                    Problem = $"Windows stopped sending network events: {ex.Message}";
                }
            })
            { IsBackground = true, Name = "Network events" };
            _thread.Start();
            Mode = TrafficMode.PerApp;
            Problem = null;
        }
        catch (Exception ex)
        {
            // Any failure here only costs the per-app numbers; the rest of the app must still start.
            _session?.Dispose();
            _session = null;
            Problem = $"Windows wouldn't start counting network use per app: {ex.Message}";
        }
    }

    public IReadOnlyList<ProcessBytes> Drain()
    {
        var old = Interlocked.Exchange(ref _counts, new ConcurrentDictionary<int, Counter>());
        return old.Select(p => new ProcessBytes(p.Key, p.Value.Sent, p.Value.Received)).ToList();
    }

    public void Dispose()
    {
        _session?.Dispose();
        _session = null;
    }

    private unsafe void OnEvent(TraceEvent data)
    {
        if (data.ProviderGuid != KernelNetwork || data.EventDataLength < 8)
        {
            return;
        }

        // TCP/UDP send and receive events for IPv4 and IPv6. Every one starts with the process ID and the
        // number of bytes (the event header's own process ID is often "System" for network traffic).
        var id = (int)data.ID;
        var sent = id is 10 or 26 or 42 or 58;
        var received = id is 11 or 27 or 43 or 59;
        if (!sent && !received)
        {
            return;
        }

        var payload = (uint*)data.DataStart;
        var pid = (int)payload[0];
        var size = payload[1];
        var counter = _counts.GetOrAdd(pid, _ => new Counter());
        if (sent)
        {
            Interlocked.Add(ref counter.Sent, size);
        }
        else
        {
            Interlocked.Add(ref counter.Received, size);
        }
    }

    private sealed class Counter
    {
        public long Sent;
        public long Received;
    }
}

/// <summary>Bytes through all real adapters, from Windows' adapter statistics (no administrator needed).</summary>
internal sealed class WindowsAdapterCounters : IAdapterCounters
{
    public (long Sent, long Received) ReadTotals()
    {
        long sent = 0, received = 0;
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up
                || nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
            {
                continue;
            }

            try
            {
                var stats = nic.GetIPStatistics();
                sent += stats.BytesSent;
                received += stats.BytesReceived;
            }
            catch (NetworkInformationException)
            {
            }
        }

        return (sent, received);
    }
}

/// <summary>Open TCP connections (not listening) and UDP endpoints per process, IPv4 and IPv6.</summary>
internal sealed class WindowsConnectionCounter : IConnectionCounter
{
    private const int TcpTableOwnerPidConnections = 4;
    private const int UdpTableOwnerPid = 1;

    private delegate int TableCall(IntPtr buffer, ref int size);

    public IReadOnlyDictionary<int, int> CountByProcess()
    {
        var counts = new Dictionary<int, int>();

        // MIB_TCPROW_OWNER_PID: state, local addr, local port, remote addr, remote port, pid = 24 bytes.
        Count(counts, (IntPtr b, ref int s) => Native.GetExtendedTcpTable(b, ref s, false, Native.AF_INET, TcpTableOwnerPidConnections, 0), 24, 20);

        // MIB_TCP6ROW_OWNER_PID: local addr 16, scope 4, port 4, remote 16, scope 4, port 4, state 4, pid 4 = 56.
        Count(counts, (IntPtr b, ref int s) => Native.GetExtendedTcpTable(b, ref s, false, Native.AF_INET6, TcpTableOwnerPidConnections, 0), 56, 52);

        // MIB_UDPROW_OWNER_PID: local addr, local port, pid = 12 bytes.
        Count(counts, (IntPtr b, ref int s) => Native.GetExtendedUdpTable(b, ref s, false, Native.AF_INET, UdpTableOwnerPid, 0), 12, 8);

        // MIB_UDP6ROW_OWNER_PID: local addr 16, scope 4, port 4, pid 4 = 28.
        Count(counts, (IntPtr b, ref int s) => Native.GetExtendedUdpTable(b, ref s, false, Native.AF_INET6, UdpTableOwnerPid, 0), 28, 24);
        return counts;
    }

    private static void Count(Dictionary<int, int> counts, TableCall call, int rowSize, int pidOffset)
    {
        // The first call, with no buffer, says how big the table is; retry if it grew in between.
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var size = 0;
            call(IntPtr.Zero, ref size);
            if (size <= 0)
            {
                return;
            }

            size += rowSize * 16;
            var buffer = Marshal.AllocHGlobal(size);
            try
            {
                var result = call(buffer, ref size);
                if (result == Native.ERROR_INSUFFICIENT_BUFFER)
                {
                    continue;
                }

                if (result != Native.NO_ERROR)
                {
                    return;
                }

                var rows = Marshal.ReadInt32(buffer);
                for (var i = 0; i < rows; i++)
                {
                    var pid = Marshal.ReadInt32(buffer + 4 + (i * rowSize) + pidOffset);
                    counts[pid] = counts.TryGetValue(pid, out var c) ? c + 1 : 1;
                }

                return;
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
    }
}

/// <summary>Names a process by its program's description ("Google Chrome") and groups processes by program.</summary>
internal sealed class WindowsProcessNamer : IProcessNamer
{
    private static readonly TimeSpan Keep = TimeSpan.FromSeconds(30);
    private readonly ConcurrentDictionary<int, (AppIdentity Id, DateTime At)> _cache = new();
    private readonly ConcurrentDictionary<string, string> _descriptions = new(StringComparer.OrdinalIgnoreCase);

    public AppIdentity Identify(int processId)
    {
        if (processId is 0 or 4)
        {
            return new AppIdentity("system", "Windows (system)", null);
        }

        var now = DateTime.UtcNow;
        if (_cache.TryGetValue(processId, out var cached) && now - cached.At < Keep)
        {
            return cached.Id;
        }

        var identity = Lookup(processId);
        _cache[processId] = (identity, now);
        if (_cache.Count > 2000)
        {
            foreach (var old in _cache.Where(p => now - p.Value.At > Keep).Select(p => p.Key).ToList())
            {
                _cache.TryRemove(old, out _);
            }
        }

        return identity;
    }

    private AppIdentity Lookup(int processId)
    {
        var path = ImagePath(processId);
        if (path is null)
        {
            string? processName = null;
            try
            {
                using var process = Process.GetProcessById(processId);
                processName = process.ProcessName;
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
            {
            }

            var name = processName ?? $"Process {processId}";
            return new AppIdentity("name:" + name.ToLowerInvariant(), name, null);
        }

        var description = _descriptions.GetOrAdd(path, p =>
        {
            try
            {
                var info = FileVersionInfo.GetVersionInfo(p);
                return string.IsNullOrWhiteSpace(info.FileDescription) ? Path.GetFileNameWithoutExtension(p) : info.FileDescription.Trim();
            }
            catch (Exception ex) when (ex is FileNotFoundException or IOException or UnauthorizedAccessException)
            {
                return Path.GetFileNameWithoutExtension(p);
            }
        });

        if (string.Equals(Path.GetFileName(path), "svchost.exe", StringComparison.OrdinalIgnoreCase))
        {
            description = "Windows services (svchost)";
        }

        return new AppIdentity("path:" + path.ToLowerInvariant(), description, path);
    }

    private static string? ImagePath(int processId)
    {
        var handle = Native.OpenProcess(Native.PROCESS_QUERY_LIMITED_INFORMATION, false, processId);
        if (handle == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            var buffer = new char[1024];
            var size = buffer.Length;
            return Native.QueryFullProcessImageName(handle, 0, buffer, ref size) ? new string(buffer, 0, size) : null;
        }
        finally
        {
            Native.CloseHandle(handle);
        }
    }
}
