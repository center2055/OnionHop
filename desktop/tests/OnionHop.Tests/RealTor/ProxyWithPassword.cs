using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace OnionHop.Tests.RealTor;

/// <summary>A SOCKS5 proxy on this computer, as a company has one. It lets nobody through without the right password.</summary>
internal sealed class ProxyWithPassword : IAsyncDisposable
{
    public const string User = "Jane Doe";

    /// <summary>With signs that mean something else in an address.</summary>
    public const string Password = "Word/That:Nobody@Sees #1? 100%\u00e4";

    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _over = new();
    private readonly ConcurrentBag<Task> _guests = [];
    private readonly Task _open;
    private int _letThrough;

    public ProxyWithPassword()
    {
        _listener.Start();
        _open = AcceptAsync();
    }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    public int LetThrough => Volatile.Read(ref _letThrough);

    public async ValueTask DisposeAsync()
    {
        await _over.CancelAsync();
        _listener.Dispose();
        await _open;
        await Task.WhenAll(_guests);
        _over.Dispose();
    }

    private async Task AcceptAsync()
    {
        try
        {
            while (true) _guests.Add(ServeAsync(await _listener.AcceptTcpClientAsync(_over.Token)));
        }
        catch (Exception error) when (error is OperationCanceledException or SocketException or ObjectDisposedException)
        {
            // The test is over.
        }
    }

    private async Task ServeAsync(TcpClient guest)
    {
        using var client = guest;
        using var site = new TcpClient();
        try
        {
            var stream = client.GetStream();
            await ReadAsync((await ReadAsync(2))[1]);
            await stream.WriteAsync(new byte[] { 5, 2 }, _over.Token);
            var user = await ReadAsync((await ReadAsync(2))[1]);
            var password = await ReadAsync((await ReadAsync(1))[0]);
            var known = Encoding.UTF8.GetString(user) == User && Encoding.UTF8.GetString(password) == Password;
            await stream.WriteAsync(new byte[] { 1, (byte)(known ? 0 : 1) }, _over.Token);
            if (!known) return;

            var kind = (await ReadAsync(4))[3];
            var host = kind == 3 ? Encoding.ASCII.GetString(await ReadAsync((await ReadAsync(1))[0])) : $"{new IPAddress(await ReadAsync(kind == 1 ? 4 : 16))}";
            await site.ConnectAsync(host, BinaryPrimitives.ReadUInt16BigEndian(await ReadAsync(2)), _over.Token);
            await stream.WriteAsync(new byte[] { 5, 0, 0, 1, 0, 0, 0, 0, 0, 0 }, _over.Token);
            Interlocked.Increment(ref _letThrough);
            await Task.WhenAny(stream.CopyToAsync(site.GetStream(), _over.Token), site.GetStream().CopyToAsync(stream, _over.Token));

            async Task<byte[]> ReadAsync(int count)
            {
                var bytes = new byte[count];
                await stream.ReadExactlyAsync(bytes, _over.Token);
                return bytes;
            }
        }
        catch (Exception error) when (error is IOException or SocketException or OperationCanceledException)
        {
            // One of the two has gone.
        }
    }
}
