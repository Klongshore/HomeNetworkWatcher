using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;

namespace HomeNetworkWatcher.Core.Discovery;

/// <summary>ICMP echo through .NET's Ping class.</summary>
public sealed class SystemPinger : IPinger
{
    public async Task<bool> PingAsync(IPAddress address, TimeSpan timeout, CancellationToken cancellationToken)
    {
        using var ping = new Ping();
        var reply = await ping.SendPingAsync(address, timeout, null, null, cancellationToken).ConfigureAwait(false);
        return reply.Status == IPStatus.Success;
    }
}

public sealed class SystemReverseDns : IReverseDns
{
    public async Task<string?> LookupAsync(IPAddress address, TimeSpan timeout, CancellationToken cancellationToken)
    {
        try
        {
            var entry = await Dns.GetHostEntryAsync(address.ToString(), cancellationToken).WaitAsync(timeout, cancellationToken).ConfigureAwait(false);
            return entry.HostName == address.ToString() ? null : entry.HostName;
        }
        catch (Exception ex) when (ex is SocketException or TimeoutException or ArgumentException)
        {
            return null;
        }
    }
}

/// <summary>UDP on the PC's own network adapter.</summary>
public sealed class SystemUdpExchange : IUdpExchange
{
    public async Task<byte[]?> RequestAsync(IPAddress localIp, IPEndPoint remote, byte[] payload, TimeSpan timeout, CancellationToken cancellationToken)
    {
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        socket.Bind(new IPEndPoint(localIp, 0));
        await socket.SendToAsync(payload, SocketFlags.None, remote, cancellationToken).ConfigureAwait(false);

        using var timer = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timer.CancelAfter(timeout);
        var buffer = new byte[2048];
        try
        {
            while (true)
            {
                var result = await socket.ReceiveFromAsync(buffer, SocketFlags.None, new IPEndPoint(IPAddress.Any, 0), timer.Token).ConfigureAwait(false);
                if (result.RemoteEndPoint is IPEndPoint from && from.Address.Equals(remote.Address))
                {
                    return buffer[..result.ReceivedBytes];
                }
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }
        catch (SocketException)
        {
            return null; // e.g. "port unreachable" from a device that doesn't speak this protocol
        }
    }

    public async Task<IReadOnlyList<(IPAddress From, byte[] Data)>> MulticastAsync(
        IPAddress localIp, IPEndPoint group, byte[] payload, TimeSpan listenFor, CancellationToken cancellationToken)
    {
        var replies = new List<(IPAddress, byte[])>();
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, localIp.GetAddressBytes());
        socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, 2);
        socket.Bind(new IPEndPoint(localIp, 0));
        await socket.SendToAsync(payload, SocketFlags.None, group, cancellationToken).ConfigureAwait(false);

        using var timer = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timer.CancelAfter(listenFor);
        var buffer = new byte[4096];
        try
        {
            while (replies.Count < 512)
            {
                var result = await socket.ReceiveFromAsync(buffer, SocketFlags.None, new IPEndPoint(IPAddress.Any, 0), timer.Token).ConfigureAwait(false);
                if (result.RemoteEndPoint is IPEndPoint from)
                {
                    replies.Add((from.Address, buffer[..result.ReceivedBytes]));
                }
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // Listening time is up.
        }
        catch (SocketException)
        {
            // Keep what arrived.
        }

        return replies;
    }
}

/// <summary>Reads a small file from a device on the local network, never through a proxy.</summary>
public sealed class SystemHttpFetcher : IHttpFetcher, IDisposable
{
    private readonly HttpClient _client = new(new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false })
    {
        Timeout = Timeout.InfiniteTimeSpan,
    };

    public async Task<string?> GetSmallTextAsync(Uri uri, int maxBytes, TimeSpan timeout, CancellationToken cancellationToken)
    {
        using var timer = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timer.CancelAfter(timeout);
        try
        {
            using var response = await _client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, timer.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            await using var stream = await response.Content.ReadAsStreamAsync(timer.Token).ConfigureAwait(false);
            var buffer = new byte[maxBytes];
            var total = 0;
            int read;
            while (total < maxBytes && (read = await stream.ReadAsync(buffer.AsMemory(total), timer.Token).ConfigureAwait(false)) > 0)
            {
                total += read;
            }

            return Encoding.UTF8.GetString(buffer, 0, total);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException && !cancellationToken.IsCancellationRequested)
        {
            return null;
        }
    }

    public void Dispose() => _client.Dispose();
}
