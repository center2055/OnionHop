using System.Net;
using System.Net.Sockets;
using System.Text;

namespace OnionHop.Core.Net;

/// <summary>
/// Opens connections through the SOCKS port of Tor. Names go there as names: to look one up here would tell the network
/// which site is visited.
/// </summary>
internal static class TorSocks
{
    private const byte Version = 5;
    private const byte NoLogin = 0;
    private const byte WithLogin = 2;
    private const byte TimedOut = 6;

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
            await GreetAsync(tor, device, cancel).ConfigureAwait(false);
            await tor.WriteAsync(Request(site), cancel).ConfigureAwait(false);
            await ReadAnswerAsync(tor, cancel).ConfigureAwait(false);
            return tor;
        }
        catch (Exception error)
        {
            socket.Dispose();
            if (error is SocketException or IOException) throw new RefusedException(ErrorPage.NoTor);
            throw;
        }
    }

    private static async Task GreetAsync(NetworkStream tor, IPAddress? device, CancellationToken cancel)
    {
        var method = device is null ? NoLogin : WithLogin;
        await tor.WriteAsync(new byte[] { Version, 1, method }, cancel).ConfigureAwait(false);
        var answer = await ReadAsync(tor, 2, cancel).ConfigureAwait(false);
        if (answer[0] != Version || answer[1] != method) throw new RefusedException(ErrorPage.NoTor);
        if (device is null) return;

        await tor.WriteAsync((byte[])[1, .. Text("device"), .. Text(device.ToString())], cancel).ConfigureAwait(false);
        answer = await ReadAsync(tor, 2, cancel).ConfigureAwait(false);
        if (answer[1] != 0) throw new RefusedException(ErrorPage.NoTor);
    }

    private static byte[] Request(Destination site)
    {
        const byte connect = 1, version4 = 1, name = 3, version6 = 4;
        byte[] host = site.Address is { } address
            ? [address.AddressFamily == AddressFamily.InterNetwork ? version4 : version6, .. address.GetAddressBytes()]
            : [name, .. Text(site.Host)];
        return [Version, connect, 0, .. host, (byte)(site.Port >> 8), (byte)site.Port];
    }

    private static async Task ReadAnswerAsync(NetworkStream tor, CancellationToken cancel)
    {
        var answer = await ReadAsync(tor, 4, cancel).ConfigureAwait(false);
        if (answer[0] != Version) throw new RefusedException(ErrorPage.NoTor);
        if (answer[1] != 0) throw new RefusedException(answer[1] == TimedOut ? ErrorPage.NoAnswer : ErrorPage.NotReached);

        // The address of the other end and its port. Nobody needs them, but they have to be out of the way.
        var length = answer[3] switch
        {
            1 => 4,
            3 => (await ReadAsync(tor, 1, cancel).ConfigureAwait(false))[0],
            _ => 16,
        };
        await ReadAsync(tor, length + 2, cancel).ConfigureAwait(false);
    }

    private static async Task<byte[]> ReadAsync(NetworkStream tor, int count, CancellationToken cancel)
    {
        var bytes = new byte[count];
        await tor.ReadExactlyAsync(bytes, cancel).ConfigureAwait(false);
        return bytes;
    }

    private static byte[] Text(string text) => [(byte)text.Length, .. Encoding.ASCII.GetBytes(text)];
}
