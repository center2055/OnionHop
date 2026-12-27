using System.Globalization;
using System.Text;

namespace OnionHop.Core.Net;

/// <summary>The client side of an HTTP proxy that passes on whole connections, which is what most companies have.</summary>
internal static class HttpConnect
{
    private const int LongestAnswer = 16 * 1024;

    /// <summary>Asks for the site. Afterwards the connection carries its bytes.</summary>
    /// <exception cref="LoginRefusedException">The proxy wants another login.</exception>
    /// <exception cref="IOException">The proxy says no or hung up.</exception>
    public static async Task ConnectAsync(Stream proxy, Destination site, string? user, string? password, CancellationToken cancel)
    {
        var host = site.Host.Contains(':', StringComparison.Ordinal) ? $"[{site.Host}]" : site.Host;
        var place = string.Create(CultureInfo.InvariantCulture, $"{host}:{site.Port}");
        var login = user is null ? "" : $"Proxy-Authorization: Basic {Convert.ToBase64String(Encoding.UTF8.GetBytes($"{user}:{password}"))}\r\n";
        await proxy.WriteAsync(Encoding.ASCII.GetBytes($"CONNECT {place} HTTP/1.1\r\nHost: {place}\r\n{login}\r\n"), cancel).ConfigureAwait(false);

        // The number stands behind the first blank: HTTP/1.1 200 OK. Some proxies leave the word out, and Tor takes that too.
        var words = (await ReadHeadAsync(proxy, cancel).ConfigureAwait(false)).Split([' ', '\r'], 3);
        if (words is [_, "407", ..]) throw new LoginRefusedException();
        if (words is not [_, "200", ..]) throw new IOException($"The proxy answers {(words is [_, { Length: 3 } code, ..] && code.All(char.IsAsciiDigit) ? code : "something else")}");
    }

    /// <summary>Byte by byte, because the first bytes of the site can come right behind it.</summary>
    private static async Task<string> ReadHeadAsync(Stream proxy, CancellationToken cancel)
    {
        var head = new StringBuilder();
        var next = new byte[1];
        while (head.Length < LongestAnswer)
        {
            await proxy.ReadExactlyAsync(next, cancel).ConfigureAwait(false);
            head.Append((char)next[0]);
            if (next[0] == '\n' && head.Length >= 4 && head.ToString(head.Length - 4, 4) == "\r\n\r\n") return head.ToString();
        }

        throw new IOException("The proxy answers without an end");
    }
}
