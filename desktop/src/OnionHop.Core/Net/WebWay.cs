using System.Net;
using System.Net.Sockets;
using OnionHop.Core.Connecting;

namespace OnionHop.Core.Net;

/// <summary>
/// How a request of OnionHop itself leaves this computer. Whoever sends one has to name the way, so nothing goes out
/// where nobody has thought about it. The proxy of the system is no way: it can be Tor, or somebody else's.
/// </summary>
public abstract record WebWay
{
    private WebWay() { }

    /// <summary>
    /// The way for bridges that the user has asked for just now. Null: the connection does not stand right now, and nothing
    /// may go past Tor meanwhile.
    /// </summary>
    /// <param name="now">The connection.</param>
    /// <param name="proxy">The one of the user, for as long as there is no connection.</param>
    public static WebWay? ForBridges(Snapshot now, UpstreamProxy? proxy) => now switch
    {
        { State: ConnectionState.Connected, Ports: { } ports } => ThroughTor.ForLists(ports.Socks),
        { State: ConnectionState.Off or ConnectionState.Failed } => WithoutTor(proxy),
        _ => null,
    };

    /// <summary>What a request uses while there is no connection to Tor. The provider can see where it goes.</summary>
    public static WebWay WithoutTor(UpstreamProxy? proxy) => proxy is null ? new Direct() : new ThroughProxy(proxy);

    /// <summary>Nobody but the last relay sees where it goes, and that one does not know who asks.</summary>
    /// <param name="SocksPort">The port of Tor on this computer.</param>
    /// <param name="User">Tor never shares a route between two logins, so one purpose does not show another.</param>
    /// <param name="Password">The other half of the login.</param>
    public sealed record ThroughTor(int SocksPort, string User, string Password) : WebWay
    {
        /// <summary>For the lists of bridges, by whoever asks for them.</summary>
        public static ThroughTor ForLists(int socksPort) => new(socksPort, "onionhop", "lists");

        /// <summary>For the lists of the sites of a country or a kind.</summary>
        public static ThroughTor ForSiteLists(int socksPort) => new(socksPort, "onionhop", "sites");

        /// <summary>For the question whether there is a newer OnionHop.</summary>
        public static ThroughTor ForUpdates(int socksPort) => new(socksPort, "onionhop", "updates");

        public override string ToString() => "Through Tor";

        internal override Task<Stream> OpenAsync(Destination site, CancellationToken cancel) => WithAsync(
            IPAddress.Loopback.ToString(), SocksPort, server => Socks5.ConnectAsync(server, site, SocksLogin.Of(User, Password), cancel), cancel);
    }

    /// <summary>
    /// Through Tor without a login, so by the relays that a browser has right now. Only for the check that finds out where
    /// a browser comes out: everything else of ours has a login, so that a website never sees both together.
    /// </summary>
    internal sealed record AsBrowser(int SocksPort) : WebWay
    {
        internal override Task<Stream> OpenAsync(Destination site, CancellationToken cancel) => WithAsync(
            IPAddress.Loopback.ToString(), SocksPort, server => Socks5.ConnectAsync(server, site, login: null, cancel), cancel);
    }

    /// <summary>Through the proxy that the user has set for Tor, because without it nothing gets out there.</summary>
    public sealed record ThroughProxy(UpstreamProxy Proxy) : WebWay
    {
        internal override Task<Stream> OpenAsync(Destination site, CancellationToken cancel) => WithAsync(
            Proxy.Host,
            Proxy.Port,
            server => Proxy.Kind == UpstreamProxyKind.Https
                ? HttpConnect.ConnectAsync(server, site, Proxy.User, Proxy.Password, cancel)
                : Socks5.ConnectAsync(server, site, Proxy.User is null ? null : SocksLogin.Of(Proxy.User, Proxy.Password ?? "", isNeeded: false), cancel),
            cancel);
    }

    public sealed record Direct : WebWay
    {
        internal override Task<Stream> OpenAsync(Destination site, CancellationToken cancel) => WithAsync(site.Host, site.Port, _ => Task.CompletedTask, cancel);
    }

    /// <summary>
    /// As any other program, for the check of the tunnel. That one knows a site by a made-up address. With a real one nothing
    /// is sent, because it would go out past Tor. All that a tunnel of OnionHop ever gives out count: the helper changes them
    /// at each start of its program.
    /// </summary>
    internal sealed record IntoTunnel(Func<IPAddress, bool> IsMadeUp) : WebWay
    {
        internal override async Task<Stream> OpenAsync(Destination site, CancellationToken cancel)
        {
            var addresses = await NameLookup.FindAsync(Dns.GetHostAddressesAsync, site.Host, cancel).ConfigureAwait(false);
            if (!addresses.All(IsMadeUp)) throw new ReasonException(new Reason(ReasonCode.TunnelNotCarrying, "Names do not come from the tunnel"));
            return await WithAsync(addresses[0].ToString(), site.Port, _ => Task.CompletedTask, cancel).ConfigureAwait(false);
        }
    }

    /// <summary>Hidden behind a large website by the bridge program. It always ends at the same service, whatever is asked for.</summary>
    internal sealed record BehindFront(Func<CancellationToken, Task<Stream>> Open) : WebWay
    {
        internal override Task<Stream> OpenAsync(Destination site, CancellationToken cancel) => Open(cancel);
    }

    /// <summary>An open connection to the site.</summary>
    /// <exception cref="IOException">There is none.</exception>
    /// <exception cref="SocketException">There is none.</exception>
    internal abstract Task<Stream> OpenAsync(Destination site, CancellationToken cancel);

    /// <summary>Connects to a server and lets it be asked for the rest of the way.</summary>
    internal static async Task<Stream> WithAsync(string host, int port, Func<Stream, Task> ask, CancellationToken cancel)
    {
        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(await NameLookup.FindAsync(Dns.GetHostAddressesAsync, host, cancel).ConfigureAwait(false), port, cancel).ConfigureAwait(false);
            var server = new NetworkStream(socket, ownsSocket: true);
            await ask(server).ConfigureAwait(false);
            return server;
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}
