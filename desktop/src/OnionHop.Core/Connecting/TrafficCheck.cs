using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using OnionHop.Core.TorControl;

namespace OnionHop.Core.Connecting;

/// <summary>A site for the check, and how its answer is recognised. Null: this is not what the site says.</summary>
internal sealed record CheckPage(Uri Address, Func<string, PageAnswer?> Read);

/// <param name="Visitor">The address that the site saw, if it tells.</param>
internal sealed record PageAnswer(IPAddress? Visitor);

/// <summary>
/// Whether websites really load through Tor, which can say 100 percent while next to nothing gets through (#98). More than
/// one site has to answer, and with what it always says, because a single one can be down or refuse Tor.
/// </summary>
internal sealed class TrafficCheck(IReadOnlyList<CheckPage> pages, TimeProvider time)
{
    private const int PagesAtOnce = 3, Enough = 2, LargestPage = 1024 * 1024;

    /// <summary>In this time Tor takes a request that hangs to other relays two or three times, so a slow Snowflake passes.</summary>
    internal static readonly TimeSpan TimeForRound = TimeSpan.FromSeconds(25);

    /// <summary>The first ones are asked first, the others only if that was not enough. The same sites as in 3.13 and the Android app.</summary>
    public static IReadOnlyList<CheckPage> Pages { get; } =
    [
        new(new("https://check.torproject.org/api/ip"), FromTor),
        new(new("https://api.ipify.org"), OnlyAddress),
        new(new("https://checkip.amazonaws.com"), OnlyAddress),
        new(new("https://icanhazip.com"), OnlyAddress),
        new(new("https://www.torproject.org/"), text => text.Contains("Tor Project", StringComparison.Ordinal) ? new PageAnswer(null) : null),
        new(new("https://ifconfig.me/ip"), OnlyAddress),
    ];

    public async Task<CheckResult> RunAsync(int socksPort, CancellationToken cancel)
    {
        using var client = Through(socksPort);
        var good = new List<PageAnswer>();
        foreach (var round in pages.Chunk(PagesAtOnce))
        {
            using var late = new CancellationTokenSource(TimeForRound, time);
            using var over = CancellationTokenSource.CreateLinkedTokenSource(cancel, late.Token);
            var asked = round.Select(page => AskAsync(client, page, over.Token)).ToList();
            while (asked.Count > 0 && good.Count < Enough)
            {
                var answered = await Task.WhenAny(asked).ConfigureAwait(false);
                asked.Remove(answered);
                if (await answered.ConfigureAwait(false) is { } answer) good.Add(answer);
            }

            await over.CancelAsync().ConfigureAwait(false);
            await Task.WhenAll(asked).ConfigureAwait(false);
            cancel.ThrowIfCancellationRequested();
            if (good.Count >= Enough) return new CheckResult(null, good.Select(answer => answer.Visitor).FirstOrDefault(visitor => visitor is not null));
        }

        return new CheckResult(new Reason(ReasonCode.NoTraffic, $"{good.Count} of {pages.Count} pages came"), null);
    }

    /// <summary>
    /// Never by the proxy of the system, which can be that of somebody else. The password is new each time, and with it the
    /// relays, so an old route cannot make a dead connection look alive.
    /// </summary>
    private static HttpClient Through(int socksPort) => new(new SocketsHttpHandler
    {
        Proxy = new WebProxy($"socks5://127.0.0.1:{socksPort}") { Credentials = new NetworkCredential(RouteReader.CheckUser, RandomNumberGenerator.GetHexString(16)) },
        AllowAutoRedirect = false,
        UseCookies = false,
    })
    {
        Timeout = Timeout.InfiniteTimeSpan,
        MaxResponseContentBufferSize = LargestPage,
    };

    /// <summary>Null: no answer, whatever the cause. Whoever has cancelled finds out by himself.</summary>
    private static async Task<PageAnswer?> AskAsync(HttpClient client, CheckPage page, CancellationToken cancel)
    {
        try
        {
            return page.Read(await client.GetStringAsync(page.Address, cancel).ConfigureAwait(false));
        }
        catch (Exception error) when (error is HttpRequestException or IOException or OperationCanceledException)
        {
            return null;
        }
    }

    /// <summary>It also says whether the address belongs to Tor. A new exit is not on its list for a while, so that proves nothing.</summary>
    internal static PageAnswer? FromTor(string text)
    {
        try
        {
            using var answer = JsonDocument.Parse(text);
            return answer.RootElement.TryGetProperty("IsTor", out _) && answer.RootElement.TryGetProperty("IP", out var address) ? OnlyAddress(address.GetString() ?? "") : null;
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException) // The second one: other JSON.
        {
            return null;
        }
    }

    /// <summary>A mere number would count as an address too.</summary>
    internal static PageAnswer? OnlyAddress(string text) =>
        text.AsSpan().ContainsAny('.', ':') && IPAddress.TryParse(text.Trim(), out var address) ? new PageAnswer(address) : null;
}
