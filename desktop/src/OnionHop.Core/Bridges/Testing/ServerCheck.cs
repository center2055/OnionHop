using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using OnionHop.Core.Net;

namespace OnionHop.Core.Bridges.Testing;

/// <summary>
/// Whether a server is what a bridge line says, by going there as the bridge program and Tor would. An open port proves
/// nothing (#74). Each check just comes back when the answer is right. Otherwise it throws <see cref="NotAskedException"/>,
/// <see cref="WrongDateException"/> or whatever connections and certificates throw.
/// </summary>
/// <param name="door">Opens the connections.</param>
/// <param name="certificates">Only tests have others than the usual ones.</param>
internal sealed class ServerCheck(TestDoor door, Certificates? certificates = null)
{
    private const int Https = 443;
    private const int LongestHead = 16 * 1024;

    private readonly Certificates _certificates = certificates ?? Certificates.Usual;

    /// <summary>The website has to switch to the bridge behind it, and it does that only at the secret address in the line.</summary>
    public async Task WebTunnelAsync(BridgeLine bridge, CancellationToken cancel)
    {
        if (!Uri.TryCreate(bridge.Args.Value("url"), UriKind.Absolute, out var url)) throw new IOException("The address in the line is damaged");
        var place = bridge.Args.Value("addr") is { } other ? Destination.Parse(other, Https) : new Destination(url.IdnHost, url.Port);

        // The provider can get to see another name. The certificate still has to belong to the website.
        var owner = FirstOf(bridge.Args.Value("servername")) ?? url.IdnHost;
        var shown = FirstOf(bridge.Args.Value("sni-imitation")) ?? owner;
        if (new[] { owner, shown }.Any(name => Uri.CheckHostName(name) == UriHostNameType.Unknown)) throw new IOException("A name in the line is damaged");

        var connection = await door.OpenAsync(place, cancel).ConfigureAwait(false);
        var site = url.Scheme == Uri.UriSchemeHttps ? await SecureAsync(connection, shown, owner, cancel).ConfigureAwait(false) : connection;
        await using (site.ConfigureAwait(false))
        {
            // The request and the conditions are exactly those of the bridge program, so that both say the same.
            var head = await AskAsync(site, $"GET {url.PathAndQuery} HTTP/1.1\r\nHost: {url.Authority}\r\nUser-Agent: Go-http-client/1.1\r\nConnection: upgrade\r\nUpgrade: websocket\r\n\r\n", cancel).ConfigureAwait(false);
            if (StatusOf(head) != "101 Switching Protocols" || !Says("Upgrade", "websocket") || !Says("Connection", "upgrade")) throw new IOException("There is no bridge behind the website");

            bool Says(string name, string value) =>
                head.Skip(1).FirstOrDefault(line => line.StartsWith($"{name}:", StringComparison.OrdinalIgnoreCase)) is { } line && line[(name.Length + 1)..].Trim().Equals(value, StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>Whether the network behind the front passes requests on to the real host. That it is there does not tell.</summary>
    public async Task FrontAsync(FrontCheck check, string path, CancellationToken cancel)
    {
        var connection = await door.OpenAsync(new Destination(check.Front, Https), cancel).ConfigureAwait(false);
        var front = await SecureAsync(connection, check.Front, check.Front, cancel).ConfigureAwait(false);
        await using (front.ConfigureAwait(false))
        {
            var head = await AskAsync(front, $"GET {path} HTTP/1.1\r\nHost: {check.Host}\r\nUser-Agent: Mozilla/5.0\r\nConnection: close\r\n\r\n", cancel).ConfigureAwait(false);
            if (StatusOf(head).Split(' ')[0] != "200") throw new IOException("The front does not pass the request on");
        }
    }

    /// <summary>For ways without a front that could be tried, such as Amazon: at least the host itself has to be there.</summary>
    public async Task HostAsync(string host, CancellationToken cancel)
    {
        var connection = await door.OpenAsync(new Destination(host, Https), cancel).ConfigureAwait(false);
        await (await SecureAsync(connection, host, host, cancel).ConfigureAwait(false)).DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// The first two messages between relays: both name the versions of Tor's protocol that they speak. Who it is does not
    /// matter here, Tor checks that later by the fingerprint.
    /// </summary>
    public async Task RelayAsync(BridgeLine bridge, CancellationToken cancel)
    {
        var connection = await door.OpenAsync(new Destination(bridge.Host, bridge.Port), cancel).ConfigureAwait(false);

#pragma warning disable CA5359 // Relays sign for themselves. Nothing secret goes through this connection, and nothing in it is believed.
        var relay = await ShakeHandsAsync(connection, bridge.Host, (_, _, _, _) => true, cancel).ConfigureAwait(false);
#pragma warning restore CA5359
        await using (relay.ConfigureAwait(false))
        {
            // Circuit 0, message 7 (VERSIONS), 6 bytes: 3, 4 and 5.
            await relay.WriteAsync((byte[])[0, 0, 7, 0, 6, 0, 3, 0, 4, 0, 5], cancel).ConfigureAwait(false);
            var answer = new byte[5];
            await relay.ReadExactlyAsync(answer, cancel).ConfigureAwait(false);
            if (answer is not [0, 0, 7, 0, > 0 and var length] || length % 2 != 0) throw new IOException("It is no relay");
        }
    }

    private static string? FirstOf(string? names) => names?.Split(',')[0];

    /// <param name="connection">Closed together with the result.</param>
    /// <param name="shown">The name that the provider sees.</param>
    /// <param name="owner">Whom the certificate has to belong to.</param>
    /// <param name="cancel">Ends the wait.</param>
    private async Task<SslStream> SecureAsync(Stream connection, string shown, string owner, CancellationToken cancel)
    {
        var isDateWrong = false;
        try
        {
            return await ShakeHandsAsync(connection, shown, IsRight, cancel).ConfigureAwait(false);
        }
        catch (AuthenticationException) when (isDateWrong)
        {
            throw new WrongDateException();
        }

        bool IsRight(object sender, X509Certificate? certificate, X509Chain? chain, SslPolicyErrors errors)
        {
            if (certificate is not X509Certificate2 site || !site.MatchesHostname(owner)) return false;

            // The page of a censor often has an old certificate of its own, which says nothing about the clock.
            isDateWrong = _certificates.IsOnlyDateWrong(chain);
            return _certificates.IsGood(chain, errors);
        }
    }

    /// <summary>The certificate is judged here and nowhere else. Set in two places, every TLS test failed (3.6.1).</summary>
    private async Task<SslStream> ShakeHandsAsync(Stream connection, string shown, RemoteCertificateValidationCallback isRight, CancellationToken cancel)
    {
        var secure = new SslStream(connection);
        var options = new SslClientAuthenticationOptions { TargetHost = shown, RemoteCertificateValidationCallback = isRight, CertificateChainPolicy = _certificates.Policy };
        try
        {
            await secure.AuthenticateAsClientAsync(options, cancel).ConfigureAwait(false);
            return secure;
        }
        catch
        {
            await secure.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>Sends a request and gives the lines of the answer up to the first empty one.</summary>
    private static async Task<string[]> AskAsync(Stream site, string request, CancellationToken cancel)
    {
        await site.WriteAsync(Encoding.ASCII.GetBytes(request), cancel).ConfigureAwait(false);
        var buffer = new byte[LongestHead];
        var count = 0;
        while (count < buffer.Length && buffer.AsSpan(0, count).IndexOf("\r\n\r\n"u8) < 0)
        {
            var more = await site.ReadAsync(buffer.AsMemory(count), cancel).ConfigureAwait(false);
            if (more == 0) throw new IOException("It hung up before the end of its answer");
            count += more;
        }

        return Encoding.Latin1.GetString(buffer, 0, count).Split("\r\n\r\n")[0].Split("\r\n");
    }

    /// <summary>What stands behind the version in the first line, such as "200 OK". Empty: it is no answer of a website.</summary>
    private static string StatusOf(string[] head) => head[0].StartsWith("HTTP/1.", StringComparison.Ordinal) && head[0].Split(' ', 2) is [_, var status] ? status : "";
}

/// <summary>The certificate of a front is good, but not today. If that is so everywhere, the clock of this computer is wrong.</summary>
internal sealed class WrongDateException() : IOException("The certificate is not valid today");
