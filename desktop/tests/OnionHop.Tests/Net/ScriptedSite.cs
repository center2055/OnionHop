using System.Net;
using System.Net.Sockets;
using System.Text;
using OnionHop.Tests.FakeTorTests;

namespace OnionHop.Tests.Net;

/// <summary>A website on this computer that does for each visitor what the test says.</summary>
internal sealed class ScriptedSite : IAsyncDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly Func<Visitor, Task> _serve;
    private readonly Task _accepting;

    public ScriptedSite(Func<Visitor, Task> serve)
    {
        _serve = serve;
        _listener.Start();
        EndPoint = (IPEndPoint)_listener.LocalEndpoint;
        _accepting = AcceptAsync();
    }

    public IPEndPoint EndPoint { get; }

    public async ValueTask DisposeAsync()
    {
        _listener.Dispose();
        await _accepting.WaitAsync(FakeTorLab.Patience);
    }

    private async Task AcceptAsync()
    {
        var visits = new List<Task>();
        try
        {
            while (true) visits.Add(ServeAsync(await _listener.AcceptSocketAsync()));
        }
        catch (Exception error) when (error is SocketException or InvalidOperationException)
        {
            // The listener was closed, while it waited or just before.
            await Task.WhenAll(visits);
        }
    }

    private async Task ServeAsync(Socket socket)
    {
        using var visitor = new Visitor(socket);
        try
        {
            await _serve(visitor);
        }
        catch (IOException)
        {
            // The visitor is gone, which some tests want.
        }
    }
}

/// <summary>One end of a connection, for a test that wants to see every byte.</summary>
internal sealed class Visitor(Socket socket) : IDisposable
{
    private readonly NetworkStream _stream = new(socket, ownsSocket: true);
    private readonly byte[] _buffer = new byte[64 * 1024];

    /// <summary>What has come, but nobody has asked for yet.</summary>
    private string _ahead = "";

    /// <param name="to">The port to call.</param>
    /// <param name="from">The address of the caller, for tests with several devices.</param>
    public static async Task<Visitor> CallAsync(IPEndPoint to, IPAddress? from = null)
    {
        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        socket.Bind(new IPEndPoint(from ?? IPAddress.Any, 0));
        await socket.ConnectAsync(to, TestContext.Current.CancellationToken);
        return new Visitor(socket);
    }

    public Task SendAsync(string text) => _stream.WriteAsync(Encoding.Latin1.GetBytes(text)).AsTask().WaitAsync(FakeTorLab.Patience);

    /// <summary>Says that nothing more comes, and still listens.</summary>
    public void EndSending() => socket.Shutdown(SocketShutdown.Send);

    /// <summary>Everything up to these words, with them. Fails if the connection ends before.</summary>
    public async Task<string> ReadUntilAsync(string end)
    {
        var from = 0;
        while (true)
        {
            var found = _ahead.IndexOf(end, from, StringComparison.Ordinal);
            if (found >= 0)
            {
                var text = _ahead[..(found + end.Length)];
                _ahead = _ahead[text.Length..];
                return text;
            }

            from = Math.Max(0, _ahead.Length - end.Length);
            if (!await ReadMoreAsync()) throw new EndOfStreamException($"The connection ended after: {_ahead}");
        }
    }

    public Task<string> ReadHeadAsync() => ReadUntilAsync("\r\n\r\n");

    /// <summary>Everything until the other end says that nothing more comes.</summary>
    public async Task<string> ReadToEndAsync()
    {
        while (await ReadMoreAsync())
        {
        }

        return _ahead;
    }

    public async Task<byte[]> ReadBytesAsync(int count)
    {
        while (_ahead.Length < count)
        {
            if (!await ReadMoreAsync()) throw new EndOfStreamException();
        }

        var bytes = Encoding.Latin1.GetBytes(_ahead[..count]);
        _ahead = _ahead[count..];
        return bytes;
    }

    public void Dispose() => _stream.Dispose();

    private async Task<bool> ReadMoreAsync()
    {
        var count = await _stream.ReadAsync(_buffer).AsTask().WaitAsync(FakeTorLab.Patience);
        _ahead += Encoding.Latin1.GetString(_buffer, 0, count);
        return count > 0;
    }
}
