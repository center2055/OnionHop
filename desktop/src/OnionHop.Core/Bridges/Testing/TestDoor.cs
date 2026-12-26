using System.Net;
using System.Net.Sockets;
using OnionHop.Core.Connecting;
using OnionHop.Core.Net;

namespace OnionHop.Core.Bridges.Testing;

/// <summary>
/// The connections of a bridge test. They go past Tor and past the tunnel, which lets everything of OnionHop itself out,
/// and never through the proxy of the system. The proxy of the user is used, because without it nothing gets out there.
/// </summary>
/// <param name="proxy">The proxy of the user.</param>
/// <param name="lookUp">The addresses of a name.</param>
/// <param name="connect">Opens a connection to an address.</param>
/// <param name="mayContact">Normally <see cref="PublicInternet.Holds"/>. A hostile list must not scan the network at home.</param>
internal sealed class TestDoor(
    UpstreamProxy? proxy,
    Func<string, CancellationToken, Task<IPAddress[]>> lookUp,
    Func<IPEndPoint, CancellationToken, Task<Stream>> connect,
    Func<IPAddress, bool> mayContact)
{
    public static TestDoor ToInternet(UpstreamProxy? proxy) => new(
        proxy,
        Dns.GetHostAddressesAsync,
        (place, cancel) => new WebWay.Direct().OpenAsync(new Destination(place.Address.ToString(), place.Port), cancel),
        PublicInternet.Holds);

    /// <summary>Whether the bridge program may be sent there.</summary>
    public bool MayContact(string address) => mayContact(IPAddress.Parse(address));

    /// <exception cref="NotAskedException">Nobody was contacted, so the silence says nothing about the bridge.</exception>
    /// <exception cref="IOException">There is no connection.</exception>
    /// <exception cref="SocketException">There is no connection.</exception>
    public async Task<Stream> OpenAsync(Destination site, CancellationToken cancel)
    {
        if (site.Address is { } known && !mayContact(known)) throw new NotAskedException("It is an address at home");

        // The proxy looks the name up. What it finds cannot be seen here, so at least the names of devices at home stay away.
        if (proxy is not null) return site.IsAtHome ? throw new NotAskedException("It is a name at home") : await new WebWay.ThroughProxy(proxy).OpenAsync(site, cancel).ConfigureAwait(false);

        var found = site.Address is { } address ? [address] : await lookUp(site.Host, cancel).ConfigureAwait(false);

        // While the tunnel runs, a name can turn out to be one of its made-up addresses, which lead nowhere from here.
        if (found.Any(PublicInternet.IsMadeUp)) throw new NotAskedException("The tunnel has made up the address");

        // Many computers have an address of the newer kind that leads nowhere, so the older kind goes first.
        SocketException? problem = null;
        foreach (var place in found.Where(mayContact).OrderBy(place => place.AddressFamily))
        {
            try
            {
                return await connect(new IPEndPoint(place, site.Port), cancel).ConfigureAwait(false);
            }
            catch (SocketException error)
            {
                problem = error;
            }
        }

        // Censors answer with addresses at home. Then the bridge program gets nowhere either.
        throw problem as Exception ?? new IOException("The name has no address in the internet");
    }
}

/// <summary>A bridge or a front that could not be asked at all.</summary>
internal sealed class NotAskedException(string message) : Exception(message);
