using System.Buffers;
using System.Globalization;
using System.Net;

namespace OnionHop.Core.Net;

/// <summary>Where a program wants to go. The host is a name or an address, without the brackets of IPv6.</summary>
internal sealed record Destination(string Host, int Port)
{
    /// <summary>The most that fits into a SOCKS request, and that the system looks up.</summary>
    public const int LongestName = 255;

    private static readonly SearchValues<char> NameLetters =
        SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789.-_");

    /// <summary>Null for a name. Other ways to write an address, such as 127.1, are found here as well.</summary>
    public IPAddress? Address => IPAddress.TryParse(Host.TrimEnd('.'), out var address) ? address : null;

    /// <summary>
    /// Tor cannot go there. This also keeps a request from coming back to this proxy, and the names of devices at home from
    /// the exit of Tor, which would be asked for them.
    /// </summary>
    public bool IsAtHome => Address is { } address
        ? HomeNetwork.IsBeyondTor(address)
        : Host.TrimEnd('.').ToUpperInvariant().Split('.') is [_] or [.., "LOCALHOST" or "LOCAL" or "LAN"] or [.., "HOME", "ARPA"];

    /// <summary>Reads example.org, example.org:443 and [2001:db8::1]:443.</summary>
    public static Destination Parse(string text, int usualPort)
    {
        var endOfHost = text.StartsWith('[') ? text.IndexOf(']') + 1 : text.IndexOf(':');
        var host = endOfHost < 0 ? text : text[..endOfHost];
        var port = usualPort;
        if (host.Length < text.Length)
        {
            var digits = text.AsSpan(host.Length + 1);
            if (text[host.Length] != ':' || !int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out port)
                || port is < 1 or > 65535)
            {
                throw new RefusedException(ErrorPage.NotUnderstood);
            }
        }

        if (host.StartsWith('['))
        {
            host = host[1..^1];
            if (!host.Contains(':') || !IPAddress.TryParse(host, out _)) throw new RefusedException(ErrorPage.NotUnderstood);
        }
        else if (host.Length is 0 or > LongestName || host.AsSpan().ContainsAnyExcept(NameLetters))
        {
            throw new RefusedException(ErrorPage.NotUnderstood);
        }

        return new Destination(host, port);
    }
}
