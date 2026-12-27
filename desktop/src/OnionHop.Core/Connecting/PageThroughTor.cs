using System.Net;

namespace OnionHop.Core.Connecting;

/// <summary>Opens a page through the SOCKS port of Tor. Throws if it does not come.</summary>
/// <param name="socksPort">The port of Tor on this computer.</param>
/// <param name="page">What is asked for.</param>
/// <param name="cancel">Nobody wants to know any more.</param>
internal delegate Task<string> OpenPage(int socksPort, Uri page, CancellationToken cancel);

internal static class PageThroughTor
{
    private const int LargestPage = 1024 * 1024;

    /// <inheritdoc cref="OpenPage"/>
    public static async Task<string> OpenAsync(int socksPort, Uri page, CancellationToken cancel)
    {
        // Never by the proxy of the system, which can be that of somebody else. And without a login, as a browser does it:
        // with one Tor would take other relays, and the exit that is shown would not be the one that websites see.
        using var handler = new SocketsHttpHandler
        {
            Proxy = new WebProxy($"socks5://127.0.0.1:{socksPort}"),
            AllowAutoRedirect = false,
            UseCookies = false,
        };
        using var client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan, MaxResponseContentBufferSize = LargestPage };
        return await client.GetStringAsync(page, cancel).ConfigureAwait(false);
    }
}
