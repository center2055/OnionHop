using System.Net;
using System.Net.Sockets;

namespace OnionHop.Core.Net;

/// <summary>Opens connections through the SOCKS port of Tor for the HTTP proxy.</summary>
internal static class TorSocks
{
    /// <param name="port">The port of Tor on this computer.</param>
    /// <param name="site">A name or an address in the internet.</param>
    /// <param name="device">
    /// Another device whose request this is. For Tor everything here comes from this computer, so the device goes along as
    /// a login: Tor never shares a route between two logins (#89).
    /// </param>
    /// <param name="cancel">Closes the connection as well.</param>
    /// <exception cref="RefusedException">Tor is not there or did not reach the site.</exception>
    public static async Task<NetworkStream> ConnectAsync(int port, Destination site, IPAddress? device, CancellationToken cancel)
    {
        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(new IPEndPoint(IPAddress.Loopback, port), cancel).ConfigureAwait(false);
            var tor = new NetworkStream(socket, ownsSocket: true);
            await Socks5.ConnectAsync(tor, site, device is null ? null : SocksLogin.Of("device", device.ToString()), cancel).ConfigureAwait(false);
            return tor;
        }
        catch (Exception error)
        {
            socket.Dispose();
            if (error is SocksException { Answer: { } answer }) throw new RefusedException(answer == SocksException.TimedOut ? ErrorPage.NoAnswer : ErrorPage.NotReached);
            if (error is SocketException or IOException) throw new RefusedException(ErrorPage.NoTor);
            throw;
        }
    }
}
