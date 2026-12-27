using System.Net;

namespace OnionHop.App.Start;

/// <summary>
/// The way of our own questions to the internet: through Tor, or plainly without it. Never through the proxy of the system,
/// which can be anybody's, and never on to another address that a server names.
/// </summary>
internal static class TorWeb
{
    /// <param name="torPort">Null: without Tor.</param>
    public static HttpMessageHandler Open(int? torPort) => new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        UseProxy = torPort is not null,
        Proxy = torPort is null ? null : new WebProxy($"socks5://127.0.0.1:{torPort}"),
    };
}
