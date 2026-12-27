using System.Collections.Immutable;
using System.IO.Pipelines;
using System.Net;
using System.Net.Sockets;

namespace OnionHop.Core.Net;

/// <summary>
/// The HTTP proxy beside the SOCKS port, for programs that know only HTTP (#28). It passes everything on to Tor, and at
/// most devices at home are reached without it. It can go on while Tor starts again, so its port stays the same.
/// </summary>
internal sealed class LocalHttpProxy : IAsyncDisposable
{
    internal static readonly TimeSpan TimeForHead = TimeSpan.FromSeconds(30);

    /// <summary>Tor gives up by itself after two minutes.</summary>
    internal static readonly TimeSpan TimeForTor = TimeSpan.FromMinutes(3);

    private static readonly TimeSpan TimeForGoodbye = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan PauseAfterMistake = TimeSpan.FromMilliseconds(100);

    private readonly int _socksPort;
    private readonly Func<IPAddress, bool> _mayConnect;
    private readonly TimeProvider _time;
    private readonly Action<string> _log;
    private readonly Func<IPEndPoint, CancellationToken, Task<NetworkStream>>? _connectAtHome;
    private readonly CancellationTokenSource _stop = new();
    private readonly Places _places;
    private readonly ImmutableArray<TcpListener> _listeners;
    private readonly Task _accepting;

    /// <param name="listenOn">Addresses of this computer with the port. Port 0 takes any free one.</param>
    /// <param name="socksPort">Where Tor listens on this computer.</param>
    /// <param name="mayConnect">Whether a device may use the proxy.</param>
    /// <param name="time">Gives the time limits.</param>
    /// <param name="log">Gets no address and no name.</param>
    /// <param name="connectAtHome">Connects programs on this computer to a device at home, past Tor. Null: that is not allowed.</param>
    /// <param name="placesForThisComputer">How many connections programs on this computer can have at the same time.</param>
    /// <exception cref="SocketException">A port is in use. Everything else works without this proxy (#28).</exception>
    public LocalHttpProxy(
        IEnumerable<IPEndPoint> listenOn,
        int socksPort,
        Func<IPAddress, bool> mayConnect,
        TimeProvider time,
        Action<string> log,
        Func<IPEndPoint, CancellationToken, Task<NetworkStream>>? connectAtHome = null,
        int placesForThisComputer = Places.ForThisComputer)
    {
        (_socksPort, _mayConnect, _time, _log, _connectAtHome) = (socksPort, mayConnect, time, log, connectAtHome);
        _places = new Places(placesForThisComputer);

        // Otherwise Windows lets two programs have the same port, and the browser could reach the other one.
        _listeners = [.. listenOn.Select(address => new TcpListener(address) { ExclusiveAddressUse = true })];
        try
        {
            foreach (var listener in _listeners) listener.Start();
        }
        catch (SocketException)
        {
            foreach (var listener in _listeners) listener.Dispose();
            throw;
        }

        ListensOn = [.. _listeners.Select(listener => (IPEndPoint)listener.LocalEndpoint)];
        _accepting = Task.WhenAll(_listeners.Select(AcceptAsync));
    }

    public ImmutableArray<IPEndPoint> ListensOn { get; }

    /// <summary>Done when the ports are free and all connections are closed.</summary>
    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync().ConfigureAwait(false);
        await _accepting.ConfigureAwait(false);

        // Only when nobody accepts there any more. .NET on Windows can otherwise forget the program that calls at just this
        // moment: its connection stays open, and it waits for good (measured, about one in a hundred).
        foreach (var listener in _listeners) listener.Dispose();
    }

    private async Task AcceptAsync(TcpListener listener)
    {
        var open = new List<Task>();
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                var client = await listener.AcceptSocketAsync(_stop.Token).ConfigureAwait(false);
                open.RemoveAll(connection => connection.IsCompleted);
                open.Add(ServeAsync(client));
            }
            catch (SocketException)
            {
                // A program that hung up while it waited, or no free handle at the moment. Neither ends the proxy.
                await Task.Delay(PauseAfterMistake, _time, _stop.Token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }

        await Task.WhenAll(open).ConfigureAwait(false);
    }

    /// <summary>One connection from its first byte to its last. Never fails.</summary>
    private async Task ServeAsync(Socket socket)
    {
        using var client = new NetworkStream(socket, ownsSocket: true);
        IPAddress? device = null;
        try
        {
            var caller = ((IPEndPoint)socket.RemoteEndPoint!).Address;
            if (!_mayConnect(caller) || !_places.TryTake(caller)) return;
            device = caller;
            socket.NoDelay = true;

            // Finds out within minutes that a device has left without a word, as phones do.
            socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
            socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveTime, 60);
            try
            {
                await AnswerAsync(client, device).ConfigureAwait(false);
            }
            catch (RefusedException refused)
            {
                await client.WriteAsync(refused.Page.ToBytes(), _stop.Token).ConfigureAwait(false);
            }

            await SayGoodbyeAsync(client).ConfigureAwait(false);
        }
        catch (Exception error) when (error is IOException or SocketException or OperationCanceledException)
        {
            // The program is gone, or the proxy ends.
        }
        catch (Exception error)
        {
            _log($"Unexpected in the HTTP proxy: {error.GetType().Name}");
        }
        finally
        {
            if (device is not null) _places.Free(device);
        }
    }

    private async Task AnswerAsync(NetworkStream client, IPAddress device)
    {
        var fromClient = PipeReader.Create(client, new StreamPipeReaderOptions(bufferSize: 16 * 1024, leaveOpen: true));
        var head = await InTimeAsync(TimeForHead, ErrorPage.TooSlow, cancel => RequestHead.ReadAsync(fromClient, cancel)).ConfigureAwait(false);
        if (head is null) return;

        var request = head.Method == "CONNECT" ? null : SiteRequest.From(head);
        var site = request?.Site ?? Destination.Parse(head.Target, usualPort: 443);
        var otherDevice = IPAddress.IsLoopback(device) ? null : device;
        var far = await InTimeAsync(TimeForTor, ErrorPage.NoAnswer, cancel => ConnectAsync(site, otherDevice, cancel)).ConfigureAwait(false);
        await using (far.ConfigureAwait(false))
        {
            var relay = new TcpRelay(client, fromClient, far, _time);
            if (request is null) await client.WriteAsync("HTTP/1.1 200 Connection established\r\n\r\n"u8.ToArray(), _stop.Token).ConfigureAwait(false);
            await relay.RunAsync(request is null ? relay.SendAllAsync : SendAsync, _stop.Token).ConfigureAwait(false);

            async Task SendAsync(CancellationToken cancel)
            {
                await relay.SendAsync(request!.Head, cancel).ConfigureAwait(false);
                await request.Body.CopyAsync(fromClient, relay.SendAsync, cancel).ConfigureAwait(false);

                // What comes now would be a request for somebody else. It is not for this site.
                await DropAsync(client, cancel).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// A name at home is refused although it could be looked up: any website can give a name of its own the address of a
    /// router, and would then get a browser past Tor. A device that shares this proxy finds the others by itself.
    /// </summary>
    private Task<NetworkStream> ConnectAsync(Destination site, IPAddress? otherDevice, CancellationToken cancel)
    {
        if (!site.IsAtHome) return TorSocks.ConnectAsync(_socksPort, site, otherDevice, cancel);
        if (_connectAtHome is null || otherDevice is not null || site.Address is not { } address || !HomeNetwork.IsPrivate(address)) throw new RefusedException(ErrorPage.AtHome);
        return _connectAtHome(new IPEndPoint(address, site.Port), cancel);
    }

    private async Task<T> InTimeAsync<T>(TimeSpan limit, ErrorPage ifTooSlow, Func<CancellationToken, Task<T>> step)
    {
        using var late = new CancellationTokenSource(limit, _time);
        using var over = CancellationTokenSource.CreateLinkedTokenSource(late.Token, _stop.Token);
        try
        {
            return await step(over.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!_stop.IsCancellationRequested)
        {
            throw new RefusedException(ifTooSlow);
        }
    }

    /// <summary>
    /// A connection that is closed while something unread waits in it is torn down, and the other side can lose the end of
    /// the answer. So first we say that nothing more comes and let the program hang up.
    /// </summary>
    private async Task SayGoodbyeAsync(NetworkStream client)
    {
        client.Socket.Shutdown(SocketShutdown.Send);
        using var late = new CancellationTokenSource(TimeForGoodbye, _time);
        using var over = CancellationTokenSource.CreateLinkedTokenSource(late.Token, _stop.Token);
        await DropAsync(client, over.Token).ConfigureAwait(false);
    }

    private static async Task DropAsync(NetworkStream client, CancellationToken cancel)
    {
        var rest = new byte[4096];
        while (await client.ReadAsync(rest, cancel).ConfigureAwait(false) > 0)
        {
        }
    }
}
