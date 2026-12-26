using System.Globalization;
using System.Net;
using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using OnionHop.Core.Net;

namespace OnionHop.Core.Bridges.Testing;

/// <summary>
/// Whether a server is what a bridge line says, by going there as the bridge program and Tor would. An open port proves
/// nothing (#74). Each check just comes back when the answer is right. Otherwise it throws <see cref="NotAskedException"/>,
/// <see cref="WrongDateException"/> or what connections throw.
/// </summary>
/// <param name="door">Opens the connections.</param>
/// <param name="root">Whom to trust in place of the authorities of the system. Only tests have one.</param>
internal sealed class ServerCheck(TestDoor door, X509Certificate2? root = null)
{
    private const int Https = 443;
    private const int LongestStatus = 1024;

    /// <summary>The website has to switch to the bridge behind it, and it does that only at the secret address in the line.</summary>
    public async Task WebTunnelAsync(BridgeLine bridge, CancellationToken cancel)
    {
        var url = new Uri(bridge.Args.Value("url")!);
        var place = bridge.Args.Value("addr") is { } other ? Destination.Parse(other, Https) : new Destination(url.IdnHost, url.Port);

        // The provider can get to see another name. The certificate still has to belong to the website.
        var owner = FirstOf(bridge.Args.Value("servername")) ?? url.IdnHost;
        var shown = FirstOf(bridge.Args.Value("sni-imitation")) ?? owner;
        if (new[] { owner, shown }.Any(name => Uri.CheckHostName(name) == UriHostNameType.Unknown)) throw new IOException("A name in the line is damaged");

        var connection = await door.OpenAsync(place, cancel).ConfigureAwait(false);
        var site = url.Scheme == Uri.UriSchemeHttps ? await SecureAsync(connection, shown, owner, cancel).ConfigureAwait(false) : connection;
        await using (site.ConfigureAwait(false))
        {
            var key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(16));
            await ExpectAsync(
                site,
                HttpStatusCode.SwitchingProtocols,
                $"GET {url.PathAndQuery} HTTP/1.1\r\nHost: {url.Authority}\r\nUser-Agent: Mozilla/5.0\r\nConnection: Upgrade\r\n"
                + $"Upgrade: websocket\r\nSec-WebSocket-Key: {key}\r\nSec-WebSocket-Version: 13\r\n\r\n",
                cancel).ConfigureAwait(false);
        }
    }

    /// <summary>Whether the network behind the front passes requests on to the real host. That it is there does not tell.</summary>
    public async Task FrontAsync(FrontCheck check, CancellationToken cancel)
    {
        var connection = await door.OpenAsync(new Destination(check.Front, Https), cancel).ConfigureAwait(false);
        var front = await SecureAsync(connection, check.Front, check.Front, cancel).ConfigureAwait(false);
        await using (front.ConfigureAwait(false))
        {
            await ExpectAsync(front, HttpStatusCode.OK, $"GET / HTTP/1.1\r\nHost: {check.Host}\r\nUser-Agent: Mozilla/5.0\r\nConnection: close\r\n\r\n", cancel).ConfigureAwait(false);
        }
    }

    /// <summary>For ways without a front that could be tried, such as an AMP cache: at least the host itself has to be there.</summary>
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
            isDateWrong = chain?.ChainStatus.Any(problem => problem.Status.HasFlag(X509ChainStatusFlags.NotTimeValid)) == true;
            return certificate is X509Certificate2 site && (errors & ~SslPolicyErrors.RemoteCertificateNameMismatch) == SslPolicyErrors.None && site.MatchesHostname(owner);
        }
    }

    /// <summary>The certificate is judged here and nowhere else. Set in two places, every TLS test failed (3.6.1).</summary>
    private async Task<SslStream> ShakeHandsAsync(Stream connection, string shown, RemoteCertificateValidationCallback isRight, CancellationToken cancel)
    {
        var secure = new SslStream(connection);
        var options = new SslClientAuthenticationOptions { TargetHost = shown, RemoteCertificateValidationCallback = isRight, CertificateChainPolicy = Certificates.PolicyFor(root) };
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

    /// <summary>Sends a request and reads the first line of the answer, such as "HTTP/1.1 200 OK".</summary>
    private static async Task ExpectAsync(Stream site, HttpStatusCode status, string request, CancellationToken cancel)
    {
        await site.WriteAsync(Encoding.ASCII.GetBytes(request), cancel).ConfigureAwait(false);
        var buffer = new byte[LongestStatus];
        var count = 0;
        while (count < buffer.Length && !buffer.AsSpan(0, count).Contains((byte)'\n'))
        {
            var more = await site.ReadAsync(buffer.AsMemory(count), cancel).ConfigureAwait(false);
            if (more == 0) break;
            count += more;
        }

        var words = Encoding.Latin1.GetString(buffer, 0, count).Split('\n')[0].Split(' ');
        if (words is not ["HTTP/1.1" or "HTTP/1.0", var code, ..] || code.Trim() != ((int)status).ToString(CultureInfo.InvariantCulture)) throw new IOException("The answer is not the right one");
    }
}

/// <summary>The certificate of a front is good, but not today. If that is so everywhere, the clock of this computer is wrong.</summary>
internal sealed class WrongDateException() : IOException("The certificate is not valid today");
