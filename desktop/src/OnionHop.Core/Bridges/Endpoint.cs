using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace OnionHop.Core.Bridges;

/// <summary>An IP address and a port as a bridge line has them. The host is without brackets.</summary>
internal sealed partial record Endpoint(string Host, int Port)
{
    /// <summary>Null for everything that Tor would refuse, also for host names.</summary>
    public static Endpoint? Parse(string text)
    {
        var parts = Written().Match(text);
        if (!parts.Success) return null;

        var port = int.Parse(parts.Groups["port"].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture);
        var (four, six) = (parts.Groups["four"], parts.Groups["six"]);
        var isAddress = four.Success ? IsIpv4(four.Value) : IsIpv6(six.Value);
        return isAddress && port is >= 1 and <= 65535 ? new Endpoint(four.Success ? four.Value : six.Value, port) : null;
    }

    /// <summary>.NET also reads "192.0.2" and "192.0.2.01", but writes both in another way.</summary>
    private static bool IsIpv4(string text) => IPAddress.TryParse(text, out var address) && address.ToString() == text;

    private static bool IsIpv6(string text)
    {
        var end = text[(text.LastIndexOf(':') + 1)..];
        return IPAddress.TryParse(text, out var address) && address.AddressFamily == AddressFamily.InterNetworkV6
            && (!end.Contains('.', StringComparison.Ordinal) || IsIpv4(end));
    }

    [GeneratedRegex(@"^(?:(?<four>[0-9.]+)|\[(?<six>[0-9A-Fa-f:.]+)\]):(?<port>[0-9]{1,5})\z")]
    private static partial Regex Written();
}
