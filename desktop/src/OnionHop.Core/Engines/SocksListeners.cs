using System.Collections.Immutable;
using System.Net;
using System.Net.Sockets;
using OnionHop.Core.Connecting;

namespace OnionHop.Core.Engines;

/// <summary>
/// Where an engine takes connections. For sharing, Tor listens there itself: a relay in front of it would make all devices
/// look like one, and they would share their routes (#85).
/// </summary>
internal static class SocksListeners
{
    public static ImmutableArray<IPEndPoint> Of(EngineStart start) => start.Share switch
    {
        null => [new(IPAddress.Loopback, start.SocksPort)],
        // Includes this computer. Both together cannot be opened on Linux.
        { OnlyOn: null } => [new(IPAddress.Any, start.SocksPort)],
        { OnlyOn: { } address } => [new(IPAddress.Loopback, start.SocksPort), new(address, start.SocksPort)],
    };

    /// <summary>
    /// Whether the ports can be opened, before the engine is started: Tor only says that it could not bind and goes. An
    /// address that is gone must stop the connect, or it would look shared and not be (#89). Null: they can.
    /// </summary>
    public static Reason? WhyNot(EngineStart start)
    {
        if (start.SocksPort is < 1 or > 65535) return new Reason(ReasonCode.ConfigRefused, "The SOCKS port has to be between 1 and 65535");

        // 127.0.0.1 always: while another program has that, Windows and macOS still give us all addresses together, and the apps
        // here would reach the other program.
        foreach (var listener in Of(start).Prepend(new IPEndPoint(IPAddress.Loopback, start.SocksPort)).Distinct())
        {
            try
            {
                using var probe = new Socket(listener.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
                // Not Listen: that would already make the Windows firewall ask.
                probe.Bind(listener);
            }
            catch (SocketException error)
            {
                return error.SocketErrorCode is SocketError.AddressNotAvailable or SocketError.AddressFamilyNotSupported
                    ? new Reason(ReasonCode.ShareAddressGone, "This computer does not have the address any more")
                    : new Reason(ReasonCode.PortBusy, $"Port {listener.Port}: {error.SocketErrorCode}");
            }
        }

        return null;
    }
}
