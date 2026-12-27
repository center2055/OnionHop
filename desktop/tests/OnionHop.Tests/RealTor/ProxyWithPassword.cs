using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;
using OnionHop.Tests.Net;

namespace OnionHop.Tests.RealTor;

/// <summary>A SOCKS5 proxy on this computer, as a company has one. It lets nobody through without the right password.</summary>
internal sealed class ProxyWithPassword : IAsyncDisposable
{
    public const string User = "Jane Doe";

    /// <summary>With signs that mean something else in an address.</summary>
    public const string Password = "Word/That:Nobody@Sees #1? 100%\u00e4";

    private readonly LocalService _service;
    private int _letThrough;

    public ProxyWithPassword() => _service = new LocalService(ServeAsync);

    public int Port => _service.EndPoint.Port;

    public int LetThrough => Volatile.Read(ref _letThrough);

    public ValueTask DisposeAsync() => _service.DisposeAsync();

    private async Task ServeAsync(NetworkStream stream, CancellationToken over)
    {
        using var site = new TcpClient();
        await ReadAsync((await ReadAsync(2))[1]);
        await stream.WriteAsync(new byte[] { 5, 2 }, over);
        var user = await ReadAsync((await ReadAsync(2))[1]);
        var password = await ReadAsync((await ReadAsync(1))[0]);
        var known = Encoding.UTF8.GetString(user) == User && Encoding.UTF8.GetString(password) == Password;
        await stream.WriteAsync(new byte[] { 1, (byte)(known ? 0 : 1) }, over);
        if (!known) return;

        var kind = (await ReadAsync(4))[3];
        var host = kind == 3 ? Encoding.ASCII.GetString(await ReadAsync((await ReadAsync(1))[0])) : $"{new IPAddress(await ReadAsync(kind == 1 ? 4 : 16))}";
        await site.ConnectAsync(host, BinaryPrimitives.ReadUInt16BigEndian(await ReadAsync(2)), over);
        await stream.WriteAsync(new byte[] { 5, 0, 0, 1, 0, 0, 0, 0, 0, 0 }, over);
        Interlocked.Increment(ref _letThrough);
        await Task.WhenAny(stream.CopyToAsync(site.GetStream(), over), site.GetStream().CopyToAsync(stream, over));

        async Task<byte[]> ReadAsync(int count)
        {
            var bytes = new byte[count];
            await stream.ReadExactlyAsync(bytes, over);
            return bytes;
        }
    }
}
