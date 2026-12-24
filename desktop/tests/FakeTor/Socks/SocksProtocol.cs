using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace FakeTor.Socks;

/// <summary>The bytes of SOCKS5 as Tor reads and writes them.</summary>
internal static class SocksProtocol
{
    public const byte Succeeded = 0;
    public const byte GeneralFailure = 1;
    public const byte CommandNotSupported = 7;
    public const byte AddressNotSupported = 8;

    private const byte Version = 5;
    private const byte LoginVersion = 1;
    private const byte NoLogin = 0;
    private const byte WithLogin = 2;
    private const byte IPv4 = 1;
    private const byte Name = 3;
    private const byte IPv6 = 4;

    /// <summary>
    /// Reads up to the request. Null if the connection has to end without a reply. Otherwise the code is
    /// <see cref="Succeeded"/>, or the error that Tor sends at once.
    /// </summary>
    public static async Task<(byte Code, SocksRequest Request)?> ReadRequestAsync(Stream stream, byte firstByte, bool preferNoLogin, CancellationToken cancel)
    {
        if (firstByte != Version)
            return null;
        byte[] methods = await ReadAsync(stream, await ReadByteAsync(stream, cancel), cancel);
        bool login = methods.Contains(WithLogin) && !(preferNoLogin && methods.Contains(NoLogin));
        if (!login && !methods.Contains(NoLogin))
        {
            await stream.WriteAsync(new byte[] { Version, 0xFF }, cancel);
            return null;
        }
        await stream.WriteAsync(new[] { Version, login ? WithLogin : NoLogin }, cancel);

        (string? user, string? password) = (null, null);
        if (login)
        {
            if (await ReadByteAsync(stream, cancel) != LoginVersion)
                return null;
            user = Encoding.UTF8.GetString(await ReadAsync(stream, await ReadByteAsync(stream, cancel), cancel));
            password = Encoding.UTF8.GetString(await ReadAsync(stream, await ReadByteAsync(stream, cancel), cancel));
            // Tor takes every login. It only keeps apps with different ones apart.
            await stream.WriteAsync(new byte[] { LoginVersion, 0 }, cancel);
        }

        byte[] head = await ReadAsync(stream, 4, cancel);
        if (head[0] != Version)
            return null;
        string? host = head[3] switch
        {
            IPv4 => new IPAddress(await ReadAsync(stream, 4, cancel)).ToString(),
            IPv6 => new IPAddress(await ReadAsync(stream, 16, cancel)).ToString(),
            Name => Encoding.UTF8.GetString(await ReadAsync(stream, await ReadByteAsync(stream, cancel), cancel)),
            _ => null,
        };
        if (host is null)
            return (AddressNotSupported, new(SocksCommand.Connect, "", 0, user, password));
        int port = BinaryPrimitives.ReadUInt16BigEndian(await ReadAsync(stream, 2, cancel));

        var request = new SocksRequest((SocksCommand)head[1], host, port, user, password);
        if (!Enum.IsDefined(request.Command))
            return (CommandNotSupported, request);
        if (request.IsByName && request.Command == SocksCommand.ResolvePtr)
            return (AddressNotSupported, request);
        return (request.IsByName && !IsGoodName(host) ? GeneralFailure : Succeeded, request);
    }

    /// <summary>The reply to CONNECT, good or bad. Tor never tells the address, only its kind.</summary>
    public static byte[] Reply(byte code, SocksRequest request)
    {
        bool v6 = IPAddress.TryParse(request.Host, out var address) && address.AddressFamily == AddressFamily.InterNetworkV6;
        return [Version, code, 0, v6 ? IPv6 : IPv4, .. new byte[v6 ? 18 : 6]];
    }

    /// <summary>The good reply to RESOLVE (an address) or RESOLVE_PTR (a name).</summary>
    public static byte[] ReplyResolved(string answer)
    {
        if (IPAddress.TryParse(answer, out var address))
            return [Version, Succeeded, 0, address.AddressFamily == AddressFamily.InterNetworkV6 ? IPv6 : IPv4, .. address.GetAddressBytes(), 0, 0];
        byte[] name = Encoding.ASCII.GetBytes(answer);
        return [Version, Succeeded, 0, Name, (byte)name.Length, .. name, 0, 0];
    }

    /// <summary>The bad reply to both. It has no address, not even the kind of one.</summary>
    public static byte[] ReplyNotResolved(byte code) => [Version, code, .. new byte[8]];

    /// <summary>The code for a reason in Tor's words.</summary>
    public static byte CodeOf(string reason) => reason switch
    {
        "EXITPOLICY" => 2,
        "NET_UNREACHABLE" => 3,
        "RESOLVEFAILED" or "NOROUTE" => 4,
        "CONNECTREFUSED" or "CONNRESET" or "DONE" => 5,
        "TIMEOUT" => 6,
        _ => GeneralFailure,
    };

    private static bool IsGoodName(string name) =>
        name.Length > 0 && name.TrimEnd('.').Split('.').All(part => part.Length > 0 && part.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'));

    private static async Task<byte> ReadByteAsync(Stream stream, CancellationToken cancel) => (await ReadAsync(stream, 1, cancel))[0];

    private static async Task<byte[]> ReadAsync(Stream stream, int count, CancellationToken cancel)
    {
        byte[] bytes = new byte[count];
        await stream.ReadExactlyAsync(bytes, cancel);
        return bytes;
    }
}
