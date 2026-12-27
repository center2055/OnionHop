using System.Net.Sockets;
using System.Text;

namespace OnionHop.Core.Net;

/// <summary>
/// What goes along with a SOCKS request. Tor never shares a route between two logins, and a bridge program finds the
/// settings of the bridge in it.
/// </summary>
/// <param name="User">At most 255 bytes.</param>
/// <param name="Password">At most 255 bytes.</param>
/// <param name="IsNeeded">False: a server that asks for no login is fine too.</param>
internal sealed record SocksLogin(ReadOnlyMemory<byte> User, ReadOnlyMemory<byte> Password, bool IsNeeded = true)
{
    public static SocksLogin Of(string user, string password, bool isNeeded = true) =>
        new(Encoding.UTF8.GetBytes(user), Encoding.UTF8.GetBytes(password), isNeeded);
}

/// <summary>The server is no SOCKS server, or did not reach the site.</summary>
/// <param name="answer">The code of the server. Null: it did not come that far.</param>
internal sealed class SocksException(byte? answer = null) : IOException("The SOCKS server refuses")
{
    /// <summary>The site did not answer in time.</summary>
    public const byte TimedOut = 6;

    public byte? Answer { get; } = answer;
}

/// <summary>The proxy itself lets nobody through with this login, so it says nothing about the site.</summary>
internal sealed class LoginRefusedException() : IOException("It refuses the login");

/// <summary>
/// The client side of SOCKS5 (RFC 1928 and 1929), for Tor, for a proxy of the user and for a bridge program. Names go there
/// as names: to look one up here would tell the network which site is visited.
/// </summary>
internal static class Socks5
{
    private const byte Version = 5;
    private const byte NoLogin = 0;
    private const byte WithLogin = 2;

    /// <summary>Its length has to fit into one byte.</summary>
    private const int MostBytes = 255;

    /// <summary>Asks for the site. Afterwards the connection carries its bytes.</summary>
    /// <exception cref="SocksException">The server says no.</exception>
    /// <exception cref="LoginRefusedException">It wants another login.</exception>
    /// <exception cref="IOException">It hung up.</exception>
    public static async Task ConnectAsync(Stream server, Destination site, SocksLogin? login, CancellationToken cancel)
    {
        await GreetAsync(server, login, cancel).ConfigureAwait(false);
        await server.WriteAsync(Request(site), cancel).ConfigureAwait(false);
        var answer = await ReadAsync(server, 4, cancel).ConfigureAwait(false);
        if (answer[0] != Version) throw new SocksException();
        if (answer[1] != 0) throw new SocksException(answer[1]);

        // The address of the other end and its port. Nobody needs them, but they have to be out of the way.
        var length = answer[3] switch
        {
            1 => 4,
            3 => (await ReadAsync(server, 1, cancel).ConfigureAwait(false))[0],
            _ => 16,
        };
        await ReadAsync(server, length + 2, cancel).ConfigureAwait(false);
    }

    private static async Task GreetAsync(Stream server, SocksLogin? login, CancellationToken cancel)
    {
        byte[] methods = login switch
        {
            null => [NoLogin],
            { IsNeeded: true } => [WithLogin],
            _ => [NoLogin, WithLogin],
        };
        await server.WriteAsync((byte[])[Version, (byte)methods.Length, .. methods], cancel).ConfigureAwait(false);
        var answer = await ReadAsync(server, 2, cancel).ConfigureAwait(false);
        if (answer[0] != Version) throw new SocksException();
        if (!methods.Contains(answer[1])) throw new LoginRefusedException();
        if (login is null || answer[1] == NoLogin) return;

        if (login.User.Length > MostBytes || login.Password.Length > MostBytes) throw new LoginRefusedException();
        await server.WriteAsync((byte[])[1, .. WithLength(login.User.Span), .. WithLength(login.Password.Span)], cancel).ConfigureAwait(false);
        answer = await ReadAsync(server, 2, cancel).ConfigureAwait(false);
        if (answer[1] != 0) throw new LoginRefusedException();
    }

    private static byte[] Request(Destination site)
    {
        const byte connect = 1, version4 = 1, name = 3, version6 = 4;
        byte[] host = site.Address is { } address
            ? [address.AddressFamily == AddressFamily.InterNetwork ? version4 : version6, .. address.GetAddressBytes()]
            : [name, .. WithLength(Encoding.ASCII.GetBytes(site.Host))];
        return [Version, connect, 0, .. host, (byte)(site.Port >> 8), (byte)site.Port];
    }

    private static async Task<byte[]> ReadAsync(Stream server, int count, CancellationToken cancel)
    {
        var bytes = new byte[count];
        await server.ReadExactlyAsync(bytes, cancel).ConfigureAwait(false);
        return bytes;
    }

    private static byte[] WithLength(ReadOnlySpan<byte> text) => [checked((byte)text.Length), .. text];
}
