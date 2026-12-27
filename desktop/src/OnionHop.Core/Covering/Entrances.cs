using System.Collections.Immutable;
using System.Net;
using System.Net.Sockets;
using OnionHop.Core.Connecting;
using OnionHop.Core.Net;

namespace OnionHop.Core.Covering;

/// <summary>
/// The ports of a connection. They are chosen once and stay open while Tor starts again, so that no program has to be told
/// a new one. Tor opens its own port itself. The HTTP proxy beside it is only an extra: without it SOCKS still works (#28).
/// </summary>
internal sealed class Entrances(Func<IReadOnlyCollection<NetworkCard>> readCards, TimeProvider time, Action<string> log) : IAsyncDisposable
{
    /// <summary>As far as 3.x looked for a free one.</summary>
    private const int MostStepsForHttp = 30;

    private LocalHttpProxy? _http;
    private Wish? _wish;

    /// <summary>What decides about the ports.</summary>
    private sealed record Wish(int SocksPort, int HttpPort, LanShare? Share, bool LeadsHome);

    public LocalPorts? Ports { get; private set; }

    /// <summary>Opens what this request needs. Does nothing if it is open already.</summary>
    /// <exception cref="ReasonException">The address for sharing is gone. To go on without it would look shared and not be (#89).</exception>
    public async Task<LocalPorts> OpenAsync(ConnectionRequest request)
    {
        // Whoever points a program at the ports by hand wants Tor for all of it, and a tunnel has its own rule for the home network.
        var leadsHome = request is { Coverage: Coverage.Browser, AllowHomeNetwork: true };
        var wish = new Wish(request.Expert.SocksPort, request.Expert.HttpPort, request.Share, leadsHome);
        if (Ports is not null && _wish == wish) return Ports;

        var access = SharedAccess.For(request.Share, request.Share is null ? [] : readCards());
        await DisposeAsync().ConfigureAwait(false);
        _http = OpenHttp(access, wish);
        _wish = wish;
        return Ports = new LocalPorts(wish.SocksPort, _http?.ListensOn[0].Port, [.. access.Shown.Select(address => new IPEndPoint(address, wish.SocksPort))]);
    }

    public async ValueTask DisposeAsync()
    {
        if (_http is not null) await _http.DisposeAsync().ConfigureAwait(false);
        (_http, _wish, Ports) = (null, null, null);
    }

    /// <summary>The wanted port or the next free one. Null: there is none.</summary>
    private LocalHttpProxy? OpenHttp(SharedAccess access, Wish wish)
    {
        for (var port = wish.HttpPort; port <= Math.Min(wish.HttpPort + MostStepsForHttp, IPEndPoint.MaxPort); port++)
        {
            if (port == wish.SocksPort) continue;
            try
            {
                var listenOn = access.ListenOn.Select(address => new IPEndPoint(address, port)).ToImmutableArray();
                var proxy = new LocalHttpProxy(listenOn, wish.SocksPort, access.MayConnect, time, log, wish.LeadsHome ? HomeNetwork.ConnectAsync : null);
                if (port != wish.HttpPort) log($"The HTTP port {wish.HttpPort} is in use, so it is {proxy.ListensOn[0].Port} now");
                return proxy;
            }
            catch (SocketException error)
            {
                // Windows also refuses ports that it keeps for itself.
                if (error.SocketErrorCode is not (SocketError.AddressAlreadyInUse or SocketError.AccessDenied)) break;
            }
        }

        log("There is no port for the HTTP proxy. SOCKS works without it");
        return null;
    }
}
