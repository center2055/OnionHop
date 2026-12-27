using System.Net;

namespace OnionHop.Core.Connecting;

/// <summary>Opens a page through the SOCKS port of Tor. Throws if it does not come.</summary>
/// <param name="socksPort">The port of Tor on this computer.</param>
/// <param name="user">The first half of the login. Tor never shares relays between two logins.</param>
/// <param name="password">The other half.</param>
/// <param name="page">What is asked for.</param>
/// <param name="cancel">Nobody wants to know any more.</param>
internal delegate Task<string> OpenPage(int socksPort, string user, string password, Uri page, CancellationToken cancel);

internal static class PageThroughTor
{
    private const int LargestPage = 1024 * 1024;

    /// <inheritdoc cref="OpenPage"/>
    public static async Task<string> OpenAsync(int socksPort, string user, string password, Uri page, CancellationToken cancel)
    {
        // Never by the proxy of the system, which can be that of somebody else.
        using var handler = new SocketsHttpHandler
        {
            Proxy = new WebProxy($"socks5://127.0.0.1:{socksPort}") { Credentials = new NetworkCredential(user, password) },
            AllowAutoRedirect = false,
            UseCookies = false,
        };
        using var client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan, MaxResponseContentBufferSize = LargestPage };
        return await client.GetStringAsync(page, cancel).ConfigureAwait(false);
    }
}
