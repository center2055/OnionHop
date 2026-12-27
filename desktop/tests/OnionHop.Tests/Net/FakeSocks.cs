using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace OnionHop.Tests.Net;

/// <summary>What somebody asked a SOCKS server for.</summary>
internal sealed record SocksQuestion(string Host, int Port, bool IsName, byte[] User, byte[] Password)
{
    /// <summary>Both halves of the login together, as a bridge program reads them.</summary>
    public string Settings => Encoding.UTF8.GetString([.. User, .. Password is [0] ? [] : Password]);
}

/// <summary>
/// A SOCKS server on this computer that notes what it is asked for. It stands in for Tor, for a proxy of the user and for the
/// bridge program.
/// </summary>
internal sealed class FakeSocks : IAsyncDisposable
{
    private readonly LocalService _service;
    private readonly Func<SocksQuestion, CancellationToken, Task<Stream?>> _open;
    private readonly byte? _method;

    /// <param name="open">Gives the connection behind it. Null: it says no.</param>
    /// <param name="method">2 wants a login, 0 wants none. Null: as Tor, which takes one from whoever has one.</param>
    public FakeSocks(Func<SocksQuestion, CancellationToken, Task<Stream?>> open, byte? method = 2)
    {
        (_open, _method) = (open, method);
        _service = new LocalService(ServeAsync);
    }

    public FakeSocks(Func<SocksQuestion, IPEndPoint?> find, byte? method = 2)
        : this(async (question, over) => find(question) is { } place ? await ConnectAsync(place, over) : null, method)
    {
    }

    public int Port => _service.EndPoint.Port;

    public ConcurrentQueue<SocksQuestion> Questions { get; } = new();

    public static async Task<Stream> ConnectAsync(IPEndPoint place, CancellationToken cancel)
    {
        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        await socket.ConnectAsync(place, cancel);
        return new NetworkStream(socket, ownsSocket: true);
    }

    /// <summary>Passes the bytes on in both directions until one side ends.</summary>
    public static async Task JoinAsync(Stream one, Stream other, CancellationToken over)
    {
        await await Task.WhenAny(one.CopyToAsync(other, over), other.CopyToAsync(one, over));
    }

    public ValueTask DisposeAsync() => _service.DisposeAsync();

    private async Task ServeAsync(NetworkStream app, CancellationToken over)
    {
        var greeting = await ReadAsync(app, 2, over);
        var methods = await ReadAsync(app, greeting[1], over);
        var method = _method ?? (methods.Contains((byte)2) ? (byte)2 : (byte)0);
        var isFine = methods.Contains(method);
        await app.WriteAsync((byte[])[5, isFine ? method : (byte)255], over);
        if (!isFine) return;

        byte[] user = [], password = [];
        if (method == 2)
        {
            Assert.Equal(1, (await ReadAsync(app, 1, over))[0]);
            user = await ReadAsync(app, (await ReadAsync(app, 1, over))[0], over);
            password = await ReadAsync(app, (await ReadAsync(app, 1, over))[0], over);
            await app.WriteAsync((byte[])[1, 0], over);
        }

        var head = await ReadAsync(app, 4, over);
        var isName = head[3] == 3;
        var length = head[3] switch { 1 => 4, 3 => (await ReadAsync(app, 1, over))[0], _ => 16 };
        var host = await ReadAsync(app, length, over);
        var port = await ReadAsync(app, 2, over);
        var question = new SocksQuestion(isName ? Encoding.ASCII.GetString(host) : new IPAddress(host).ToString(), (port[0] << 8) + port[1], isName, user, password);
        Questions.Enqueue(question);

        await using var target = await _open(question, over);
        await app.WriteAsync((byte[])[5, target is null ? (byte)1 : (byte)0, 0, 1, 0, 0, 0, 0, 0, 0], over);
        if (target is not null) await JoinAsync(app, target, over);
    }

    private static async Task<byte[]> ReadAsync(NetworkStream app, int count, CancellationToken over)
    {
        var bytes = new byte[count];
        await app.ReadExactlyAsync(bytes, over);
        return bytes;
    }
}
